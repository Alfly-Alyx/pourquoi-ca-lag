using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace DetecteurLags
{
    // ------------------------------------------------------------------------------------------
    // Compteurs matériels du processeur (PMC) via ETW : instructions, cycles, défauts de cache L3.
    // Les valeurs des compteurs sont jointes à chaque changement de contexte (CSwitch) ; la différence
    // entre deux CSwitch sur un même cœur appartient au thread qui tournait entre les deux.
    // Nécessite Windows 10 1903+, les droits administrateur, et un accès aux PMC (bloqué si
    // l'isolation du noyau / Hyper-V empêche leur lecture).
    // ------------------------------------------------------------------------------------------
    sealed class CompteursCpu : IDisposable
    {
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "StartTraceW")] static extern uint StartTrace(out ulong h, string nom, IntPtr props);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "ControlTraceW")] static extern uint ControlTrace(ulong h, string nom, IntPtr props, uint code);
        [DllImport("advapi32.dll")] static extern uint TraceSetInformation(ulong h, int classe, IntPtr info, uint taille);
        [DllImport("advapi32.dll")] static extern uint TraceQueryInformation(ulong h, int classe, IntPtr info, uint taille, out uint retour);
        [DllImport("advapi32.dll", EntryPoint = "OpenTraceW")] static extern ulong OpenTrace(IntPtr logfile);
        [DllImport("advapi32.dll")] static extern uint ProcessTrace(ulong[] h, uint n, IntPtr debut, IntPtr fin);
        [DllImport("advapi32.dll")] static extern uint CloseTrace(ulong h);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void RappelEvenement(IntPtr rec);

        const string NomSession = "DetecteurLagsPMC";
        const int TraceSystemTraceEnableFlagsInfo = 4, TraceProfileSourceListInfo = 7, TracePmcEventListInfo = 8, TracePmcCounterListInfo = 9;
        const uint EVENT_TRACE_REAL_TIME_MODE = 0x100, EVENT_TRACE_SYSTEM_LOGGER_MODE = 0x02000000, WNODE_FLAG_TRACED_GUID = 0x20000;
        const uint PROCESS_TRACE_MODE_REAL_TIME = 0x100, PROCESS_TRACE_MODE_EVENT_RECORD = 0x10000000;
        const uint EVENT_TRACE_FLAG_CSWITCH = 0x10;
        const int TailleProps = 120 + 2048;
        static readonly Guid ThreadGuid = new Guid("3d6fa8d1-fe05-11d0-9dda-00c04fd7ba7c");
        static readonly long G0, G1;

        static CompteursCpu()
        {
            var b = ThreadGuid.ToByteArray();
            G0 = BitConverter.ToInt64(b, 0); G1 = BitConverter.ToInt64(b, 8);
        }

        public string Erreur;
        public bool Actif;
        public string Sources = "";
        ulong _session, _trace = ulong.MaxValue;
        IntPtr _props = IntPtr.Zero, _logfile = IntPtr.Zero, _nomPtr = IntPtr.Zero;
        Thread _thread;
        RappelEvenement _rappel;   // gardé en champ pour ne pas être collecté
        int _nb, iInstr = -1, iCyc = -1, iMiss = -1, iRef = -1;
        readonly ulong[][] _dernier = new ulong[1024][];
        volatile HashSet<int> _threadsJeu = new HashSet<int>();
        readonly object _verrou = new object();
        double jInstr, jCyc, jMiss, jRef, tInstr, tCyc;

        public void DefinirThreadsJeu(IEnumerable<int> ids) { _threadsJeu = new HashSet<int>(ids); }

        static string ErreurWin(uint c)
        {
            switch (c)
            {
                case 5: return "accès refusé";
                case 50: return "non pris en charge par ce Windows ou ce processeur";
                case 87: return "paramètre refusé";
                case 183: return "session déjà existante";
                case 1168: return "compteur introuvable";
                default: return "code " + c;
            }
        }

        // Liste des compteurs matériels proposés par Windows (nom -> identifiant)
        static Dictionary<string, uint> ListerSources()
        {
            var res = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
            IntPtr buf = Marshal.AllocHGlobal(65536);
            try
            {
                if (TraceQueryInformation(0, TraceProfileSourceListInfo, buf, 65536, out uint ret) != 0) return res;
                int off = 0;
                while (true)
                {
                    IntPtr item = IntPtr.Add(buf, off);
                    uint suivant = (uint)Marshal.ReadInt32(item, 0);
                    uint source = (uint)Marshal.ReadInt32(item, 4);
                    string nom = Marshal.PtrToStringUni(IntPtr.Add(item, 24));
                    if (!string.IsNullOrEmpty(nom)) res[nom] = source;
                    if (suivant == 0 || off + suivant >= 65536) break;
                    off += (int)suivant;
                }
            }
            catch { }
            finally { Marshal.FreeHGlobal(buf); }
            return res;
        }

        IntPtr Proprietes()
        {
            IntPtr p = Marshal.AllocHGlobal(TailleProps);
            for (int i = 0; i < TailleProps; i++) Marshal.WriteByte(p, i, 0);
            Marshal.WriteInt32(p, 0, TailleProps);                    // Wnode.BufferSize
            byte[] g = Guid.NewGuid().ToByteArray();
            Marshal.Copy(g, 0, IntPtr.Add(p, 24), 16);               // Wnode.Guid
            Marshal.WriteInt32(p, 40, 1);                             // Wnode.ClientContext = QPC
            Marshal.WriteInt32(p, 44, unchecked((int)WNODE_FLAG_TRACED_GUID));
            Marshal.WriteInt32(p, 48, 64);                            // BufferSize (Ko)
            Marshal.WriteInt32(p, 52, 16);                            // MinimumBuffers
            Marshal.WriteInt32(p, 56, 64);                            // MaximumBuffers
            Marshal.WriteInt32(p, 64, unchecked((int)(EVENT_TRACE_REAL_TIME_MODE | EVENT_TRACE_SYSTEM_LOGGER_MODE)));
            Marshal.WriteInt32(p, 68, 1);                             // FlushTimer (s)
            Marshal.WriteInt32(p, 72, 0);                             // EnableFlags (réglés ensuite)
            Marshal.WriteInt32(p, 116, 120);                          // LoggerNameOffset
            return p;
        }

        static void ArreterSessionExistante()
        {
            IntPtr p = Marshal.AllocHGlobal(TailleProps);
            try
            {
                for (int i = 0; i < TailleProps; i++) Marshal.WriteByte(p, i, 0);
                Marshal.WriteInt32(p, 0, TailleProps);
                Marshal.WriteInt32(p, 116, 120);
                ControlTrace(0, NomSession, p, 1);
            }
            finally { Marshal.FreeHGlobal(p); }
        }

        public bool Demarrer()
        {
            try
            {
                if (IntPtr.Size != 8) { Erreur = "nécessite la version 64 bits"; return false; }
                var src = ListerSources();
                if (src.Count == 0) { Erreur = "Windows ne propose aucun compteur matériel (Windows trop ancien ou compteurs désactivés)"; return false; }
                var choix = new List<uint>();
                Func<string[], int> prendre = noms =>
                {
                    foreach (var n in noms) if (src.TryGetValue(n, out uint id)) { choix.Add(id); return choix.Count - 1; }
                    return -1;
                };
                iInstr = prendre(new[] { "InstructionRetired" });
                iCyc = prendre(new[] { "UnhaltedCoreCycles", "TotalCycles" });
                iMiss = prendre(new[] { "LLCMisses" });
                iRef = prendre(new[] { "LLCReference" });
                Sources = string.Join(", ", src.Keys);
                if (iInstr < 0 || iCyc < 0 || iMiss < 0) { Erreur = "compteurs instructions / cycles / défauts L3 non proposés (disponibles : " + Sources + ")"; return false; }
                _nb = choix.Count;

                ArreterSessionExistante();
                _props = Proprietes();
                uint r = StartTrace(out _session, NomSession, _props);
                if (r != 0) { Erreur = "démarrage de la trace : " + ErreurWin(r); return false; }

                IntPtr b = Marshal.AllocHGlobal(64);
                try
                {
                    for (int i = 0; i < choix.Count; i++) Marshal.WriteInt32(b, i * 4, (int)choix[i]);
                    r = TraceSetInformation(_session, TracePmcCounterListInfo, b, (uint)(4 * choix.Count));
                    if (r != 0) { Erreur = "accès aux compteurs du processeur " + ErreurWin(r) + " (souvent bloqué par l'isolation du noyau / Hyper-V)"; Arreter(); return false; }
                    // CLASSIC_EVENT_ID { GUID ; UCHAR Type ; UCHAR Reserved[7] }
                    for (int i = 0; i < 24; i++) Marshal.WriteByte(b, i, 0);
                    Marshal.Copy(ThreadGuid.ToByteArray(), 0, b, 16);
                    Marshal.WriteByte(b, 16, 36);   // CSwitch
                    r = TraceSetInformation(_session, TracePmcEventListInfo, b, 24);
                    if (r != 0) { Erreur = "association des compteurs aux changements de contexte : " + ErreurWin(r); Arreter(); return false; }
                    for (int i = 0; i < 32; i++) Marshal.WriteByte(b, i, 0);
                    Marshal.WriteInt32(b, 0, (int)EVENT_TRACE_FLAG_CSWITCH);
                    r = TraceSetInformation(_session, TraceSystemTraceEnableFlagsInfo, b, 32);
                    if (r != 0) { Erreur = "activation des changements de contexte : " + ErreurWin(r); Arreter(); return false; }
                }
                finally { Marshal.FreeHGlobal(b); }

                // Lecture en temps réel
                _rappel = Evenement;
                _logfile = Marshal.AllocHGlobal(448);
                for (int i = 0; i < 448; i++) Marshal.WriteByte(_logfile, i, 0);
                _nomPtr = Marshal.StringToHGlobalUni(NomSession);
                Marshal.WriteIntPtr(_logfile, 8, _nomPtr);                                                         // LoggerName
                Marshal.WriteInt32(_logfile, 28, unchecked((int)(PROCESS_TRACE_MODE_REAL_TIME | PROCESS_TRACE_MODE_EVENT_RECORD)));
                Marshal.WriteIntPtr(_logfile, 424, Marshal.GetFunctionPointerForDelegate(_rappel));               // EventRecordCallback
                _trace = OpenTrace(_logfile);
                if (_trace == ulong.MaxValue) { Erreur = "ouverture de la trace : code " + Marshal.GetLastWin32Error(); Arreter(); return false; }
                _thread = new Thread(() => { try { ProcessTrace(new[] { _trace }, 1, IntPtr.Zero, IntPtr.Zero); } catch { } }) { IsBackground = true, Name = "PMC" };
                _thread.Start();
                Actif = true;
                return true;
            }
            catch (Exception ex) { Erreur = ex.Message; Arreter(); return false; }
        }

        void Evenement(IntPtr rec)
        {
            try
            {
                if (Marshal.ReadByte(rec, 45) != 36) return;                                    // EventDescriptor.Opcode (en-tête +40, +5) = CSwitch
                if (Marshal.ReadInt64(rec, 24) != G0 || Marshal.ReadInt64(rec, 32) != G1) return; // ThreadGuid
                int nExt = Marshal.ReadInt16(rec, 84);
                IntPtr ext = Marshal.ReadIntPtr(rec, 88);
                IntPtr donnees = IntPtr.Zero; int n = 0;
                for (int i = 0; i < nExt; i++)
                {
                    IntPtr it = IntPtr.Add(ext, i * 16);
                    if (Marshal.ReadInt16(it, 2) == 8) { n = (ushort)Marshal.ReadInt16(it, 6) / 8; donnees = Marshal.ReadIntPtr(it, 8); break; }
                }
                if (donnees == IntPtr.Zero || n < _nb) return;
                int cpu = Marshal.ReadByte(rec, 80);
                IntPtr ud = Marshal.ReadIntPtr(rec, 96);
                int ancien = Marshal.ReadInt32(ud, 4);
                var v = new ulong[_nb];
                for (int i = 0; i < _nb; i++) v[i] = (ulong)Marshal.ReadInt64(donnees, i * 8);
                var prec = _dernier[cpu];
                _dernier[cpu] = v;
                if (prec == null) return;
                double dI = Delta(v, prec, iInstr), dC = Delta(v, prec, iCyc), dM = Delta(v, prec, iMiss), dR = iRef >= 0 ? Delta(v, prec, iRef) : 0;
                if (dI < 0 || dC < 0 || dM < 0 || dR < 0) return;
                lock (_verrou)
                {
                    tInstr += dI; tCyc += dC;
                    if (_threadsJeu.Contains(ancien)) { jInstr += dI; jCyc += dC; jMiss += dM; jRef += dR; }
                }
            }
            catch { }
        }

        static double Delta(ulong[] v, ulong[] p, int i)
        {
            if (i < 0) return 0;
            ulong d = v[i] - p[i];
            return d > (1UL << 44) ? -1 : d;
        }

        // Valeurs depuis la dernière lecture, pour les threads du jeu
        public void Lire(Echantillon e)
        {
            if (!Actif) return;
            double i, c, m, r, ti, tc;
            lock (_verrou) { i = jInstr; c = jCyc; m = jMiss; r = jRef; ti = tInstr; tc = tCyc; jInstr = jCyc = jMiss = jRef = tInstr = tCyc = 0; }
            if (c > 1e6 && i > 0)
            {
                e["Jeu_IPC"] = i / c;
                e["Jeu_L3_MPKI"] = 1000.0 * m / i;
                if (r > 0) e["Jeu_L3_DefautPct"] = 100.0 * m / r;
            }
            if (tc > 1e6) e["CPU_IPC"] = ti / tc;
        }

        public void Arreter()
        {
            Actif = false;
            try { if (_props != IntPtr.Zero) ControlTrace(_session, NomSession, _props, 1); else ArreterSessionExistante(); } catch { }
            try { if (_trace != ulong.MaxValue) CloseTrace(_trace); } catch { }
            _trace = ulong.MaxValue;
            try { _thread?.Join(3000); } catch { }
            if (_props != IntPtr.Zero) { Marshal.FreeHGlobal(_props); _props = IntPtr.Zero; }
            if (_logfile != IntPtr.Zero && (_thread == null || !_thread.IsAlive)) { Marshal.FreeHGlobal(_logfile); _logfile = IntPtr.Zero; }
            if (_nomPtr != IntPtr.Zero && (_thread == null || !_thread.IsAlive)) { Marshal.FreeHGlobal(_nomPtr); _nomPtr = IntPtr.Zero; }
        }

        public void Dispose() { Arreter(); }
    }
}
