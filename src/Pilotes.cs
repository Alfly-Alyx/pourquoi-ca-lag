using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace DetecteurLags
{
    // ------------------------------------------------------------------------------------------
    // Temps passé dans chaque pilote (DPC et interruptions), mesuré pendant la partie.
    // Même principe que LatencyMon ou xperf : trace ETW du noyau (événements DPC / ISR).
    // Chaque événement donne l'heure de début et l'adresse de la routine ; il est émis à la fin,
    // donc durée = heure de l'événement - heure de début. L'adresse est rattachée au pilote
    // chargé à cet endroit (liste des pilotes du noyau).
    // ------------------------------------------------------------------------------------------
    sealed class PilotesDpc : IDisposable
    {
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "StartTraceW")] static extern uint StartTrace(out ulong h, string nom, IntPtr props);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "ControlTraceW")] static extern uint ControlTrace(ulong h, string nom, IntPtr props, uint code);
        [DllImport("advapi32.dll")] static extern uint TraceSetInformation(ulong h, int classe, IntPtr info, uint taille);
        [DllImport("advapi32.dll", EntryPoint = "OpenTraceW")] static extern ulong OpenTrace(IntPtr logfile);
        [DllImport("advapi32.dll")] static extern uint ProcessTrace(ulong[] h, uint n, IntPtr debut, IntPtr fin);
        [DllImport("advapi32.dll")] static extern uint CloseTrace(ulong h);
        [DllImport("psapi.dll", SetLastError = true)] static extern bool EnumDeviceDrivers([Out] IntPtr[] bases, uint taille, out uint requis);
        [DllImport("psapi.dll", CharSet = CharSet.Unicode)] static extern uint GetDeviceDriverBaseNameW(IntPtr b, StringBuilder nom, uint taille);
        [DllImport("psapi.dll", CharSet = CharSet.Unicode)] static extern uint GetDeviceDriverFileNameW(IntPtr b, StringBuilder nom, uint taille);
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr p, uint acces, out IntPtr jeton);
        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool LookupPrivilegeValueW(string sys, string nom, out long luid);
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool AdjustTokenPrivileges(IntPtr jeton, bool tout, ref PrivilegeJeton nouveau, uint taille, IntPtr ancien, IntPtr ret);
        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

        [StructLayout(LayoutKind.Sequential, Pack = 4)] struct PrivilegeJeton { public uint Nombre; public long Luid; public uint Attributs; }
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void RappelEvenement(IntPtr rec);

        const string NomSession = "DetecteurLagsDPC";
        const int TraceSystemTraceEnableFlagsInfo = 4;
        const uint EVENT_TRACE_REAL_TIME_MODE = 0x100, EVENT_TRACE_SYSTEM_LOGGER_MODE = 0x02000000, WNODE_FLAG_TRACED_GUID = 0x20000;
        const uint PROCESS_TRACE_MODE_REAL_TIME = 0x100, PROCESS_TRACE_MODE_RAW_TIMESTAMP = 0x1000, PROCESS_TRACE_MODE_EVENT_RECORD = 0x10000000;
        const uint EVENT_TRACE_FLAG_DPC = 0x20, EVENT_TRACE_FLAG_INTERRUPT = 0x40;
        const int TailleProps = 120 + 2048;
        // Classe PerfInfo : DPC (66 DPC de thread, 68 DPC, 69 DPC de minuterie), interruptions (67 ISR, 50 ISR MSI)
        static readonly Guid PerfInfoGuid = new Guid("ce1dbfb4-137e-4da6-87b0-3f59aa102cbc");
        static readonly long G0, G1;
        static PilotesDpc() { var b = PerfInfoGuid.ToByteArray(); G0 = BitConverter.ToInt64(b, 0); G1 = BitConverter.ToInt64(b, 8); }

        public const double LongMs = 4;   // exécution d'un pilote jugée longue (voir Seuils.DpcLongUs)

        sealed class Stat { public long Nb, Total, Max, N1, N4; public bool Isr; }
        public sealed class Bilan { public string Nom, Description = ""; public long Nb, N1, N4; public double TotalMs, MaxUs; public bool Isr; }

        public string Erreur;
        public bool Actif;
        public bool AdressesMasquees;
        ulong _session, _trace = ulong.MaxValue;
        IntPtr _props = IntPtr.Zero, _logfile = IntPtr.Zero, _nomPtr = IntPtr.Zero;
        Thread _thread;
        RappelEvenement _rappel;
        readonly object _verrou = new object();
        Dictionary<ulong, Stat> _seconde = new Dictionary<ulong, Stat>();
        long[] _coeur = new long[256];                      // temps passé dans les pilotes, par cœur logique, depuis la dernière lecture
        long _derniereLecture = Stopwatch.GetTimestamp();
        readonly Dictionary<string, Bilan> _total = new Dictionary<string, Bilan>(StringComparer.OrdinalIgnoreCase);
        readonly long _freq = Stopwatch.Frequency, _t1, _t4;
        ulong[] _bases = new ulong[0]; string[] _noms = new string[0], _chemins = new string[0];

        public PilotesDpc() { _t1 = _freq / 1000; _t4 = (long)(_freq * LongMs / 1000); }

        public bool Demarrer()
        {
            try
            {
                if (IntPtr.Size != 8) { Erreur = "nécessite la version 64 bits"; return false; }
                ActiverDebogage();
                ListerPilotes();
                ArreterSessionExistante();
                _props = Proprietes(EVENT_TRACE_FLAG_DPC | EVENT_TRACE_FLAG_INTERRUPT);
                uint r = StartTrace(out _session, NomSession, _props);
                if (r != 0) { Erreur = "démarrage de la trace : " + (r == 5 ? "accès refusé" : "code " + r); Liberer(); return false; }
                IntPtr b = Marshal.AllocHGlobal(32);
                try
                {
                    for (int i = 0; i < 32; i++) Marshal.WriteByte(b, i, 0);
                    Marshal.WriteInt32(b, 0, (int)(EVENT_TRACE_FLAG_DPC | EVENT_TRACE_FLAG_INTERRUPT));
                    TraceSetInformation(_session, TraceSystemTraceEnableFlagsInfo, b, 32);   // déjà demandé au démarrage ; sans effet si refusé
                }
                finally { Marshal.FreeHGlobal(b); }

                _rappel = Evenement;
                _logfile = Marshal.AllocHGlobal(448);
                for (int i = 0; i < 448; i++) Marshal.WriteByte(_logfile, i, 0);
                _nomPtr = Marshal.StringToHGlobalUni(NomSession);
                Marshal.WriteIntPtr(_logfile, 8, _nomPtr);
                Marshal.WriteInt32(_logfile, 28, unchecked((int)(PROCESS_TRACE_MODE_REAL_TIME | PROCESS_TRACE_MODE_RAW_TIMESTAMP | PROCESS_TRACE_MODE_EVENT_RECORD)));
                Marshal.WriteIntPtr(_logfile, 424, Marshal.GetFunctionPointerForDelegate(_rappel));
                _trace = OpenTrace(_logfile);
                if (_trace == ulong.MaxValue) { Erreur = "ouverture de la trace : code " + Marshal.GetLastWin32Error(); Arreter(); return false; }
                _thread = new Thread(() => { try { ProcessTrace(new[] { _trace }, 1, IntPtr.Zero, IntPtr.Zero); } catch { } }) { IsBackground = true, Name = "DPC" };
                _thread.Start();
                Actif = true; _derniereLecture = Stopwatch.GetTimestamp();
                return true;
            }
            catch (Exception ex) { Erreur = ex.Message; Arreter(); return false; }
        }

        public string Etat => Actif ? "actif" + (AdressesMasquees ? " (Windows masque l'adresse des pilotes : durées mesurées, pilotes non nommés)" : "") : "indisponible : " + Erreur;

        // Windows 11 récent ne donne l'adresse des pilotes qu'aux programmes qui ont activé ce droit (administrateur requis).
        static void ActiverDebogage()
        {
            try
            {
                if (!OpenProcessToken(GetCurrentProcess(), 0x20 | 0x8, out IntPtr jeton)) return;   // TOKEN_ADJUST_PRIVILEGES | TOKEN_QUERY
                try
                {
                    if (!LookupPrivilegeValueW(null, "SeDebugPrivilege", out long luid)) return;
                    var p = new PrivilegeJeton { Nombre = 1, Luid = luid, Attributs = 2 };   // SE_PRIVILEGE_ENABLED
                    AdjustTokenPrivileges(jeton, false, ref p, 0, IntPtr.Zero, IntPtr.Zero);
                }
                finally { CloseHandle(jeton); }
            }
            catch { }
        }

        void ListerPilotes()
        {
            var bases = new IntPtr[2048];
            if (!EnumDeviceDrivers(bases, (uint)(bases.Length * IntPtr.Size), out uint requis)) { AdressesMasquees = true; return; }
            int n = Math.Min(bases.Length, (int)(requis / IntPtr.Size));
            var l = new List<Tuple<ulong, string, string>>();
            for (int i = 0; i < n; i++)
            {
                ulong a = (ulong)bases[i].ToInt64();
                if (a == 0) continue;
                var nom = new StringBuilder(260); var fic = new StringBuilder(520);
                GetDeviceDriverBaseNameW(bases[i], nom, 260);
                GetDeviceDriverFileNameW(bases[i], fic, 520);
                if (nom.Length > 0) l.Add(Tuple.Create(a, nom.ToString(), fic.ToString()));
            }
            l.Sort((x, y) => x.Item1.CompareTo(y.Item1));
            _bases = l.Select(x => x.Item1).ToArray(); _noms = l.Select(x => x.Item2).ToArray(); _chemins = l.Select(x => x.Item3).ToArray();
            AdressesMasquees = _bases.Length == 0;
        }

        string Pilote(ulong adresse)
        {
            if (_bases.Length == 0) return "?";
            int i = Array.BinarySearch(_bases, adresse);
            if (i < 0) i = ~i - 1;
            if (i < 0 || adresse - _bases[i] > 512UL << 20) return "?";
            return _noms[i];
        }

        IntPtr Proprietes(uint drapeaux)
        {
            IntPtr p = Marshal.AllocHGlobal(TailleProps);
            for (int i = 0; i < TailleProps; i++) Marshal.WriteByte(p, i, 0);
            Marshal.WriteInt32(p, 0, TailleProps);
            Marshal.Copy(Guid.NewGuid().ToByteArray(), 0, IntPtr.Add(p, 24), 16);
            Marshal.WriteInt32(p, 40, 1);                             // horloge QPC
            Marshal.WriteInt32(p, 44, unchecked((int)WNODE_FLAG_TRACED_GUID));
            Marshal.WriteInt32(p, 48, 128);                           // tampons de 128 Ko
            Marshal.WriteInt32(p, 52, 16);
            Marshal.WriteInt32(p, 56, 64);
            Marshal.WriteInt32(p, 64, unchecked((int)(EVENT_TRACE_REAL_TIME_MODE | EVENT_TRACE_SYSTEM_LOGGER_MODE)));
            Marshal.WriteInt32(p, 68, 1);
            Marshal.WriteInt32(p, 72, unchecked((int)drapeaux));       // EnableFlags
            Marshal.WriteInt32(p, 116, 120);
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

        void Evenement(IntPtr rec)
        {
            try
            {
                byte op = Marshal.ReadByte(rec, 45);                                                 // EventDescriptor.Opcode
                if (op != 66 && op != 68 && op != 69 && op != 67 && op != 50) return;
                if (Marshal.ReadInt64(rec, 24) != G0 || Marshal.ReadInt64(rec, 32) != G1) return;     // classe PerfInfo
                if ((ushort)Marshal.ReadInt16(rec, 86) < 16) return;                                 // UserDataLength
                IntPtr ud = Marshal.ReadIntPtr(rec, 96);
                long debut = Marshal.ReadInt64(ud, 0);                                               // InitialTime
                ulong routine = (ulong)Marshal.ReadInt64(ud, 8);                                     // Routine
                long d = Marshal.ReadInt64(rec, 16) - debut;                                         // TimeStamp (QPC brut) - début
                if (d <= 0 || d > _freq) return;
                int coeur = (Marshal.ReadInt16(rec, 4) & 0x0200) != 0 ? (ushort)Marshal.ReadInt16(rec, 80) : Marshal.ReadByte(rec, 80);   // BufferContext : numéro du cœur
                lock (_verrou)
                {
                    if (coeur >= 0 && coeur < _coeur.Length) _coeur[coeur] += d;
                    if (!_seconde.TryGetValue(routine, out var st)) _seconde[routine] = st = new Stat();
                    st.Nb++; st.Total += d;
                    if (d > st.Max) st.Max = d;
                    if (d >= _t1) st.N1++;
                    if (d >= _t4) st.N4++;
                    if (op == 67 || op == 50) st.Isr = true;
                }
            }
            catch { }
        }

        // Bilan de la dernière seconde : pilote le plus long d'un coup, et pilote qui a pris le plus de temps au total
        public void Lire(Echantillon e)
        {
            if (!Actif) return;
            Dictionary<ulong, Stat> sec; long[] parCoeur; double dt;
            long maintenant = Stopwatch.GetTimestamp();
            lock (_verrou)
            {
                sec = _seconde; _seconde = new Dictionary<ulong, Stat>();
                parCoeur = _coeur; _coeur = new long[256];
                dt = (maintenant - _derniereLecture) / (double)_freq; _derniereLecture = maintenant;
            }
            // Part du cœur le plus occupé par les pilotes pendant cette seconde (%)
            if (dt > 0.2) e["DPC_CoeurPct"] = Math.Min(100, 100.0 * parCoeur.Max() / _freq / dt);
            var parPilote = new Dictionary<string, Stat>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in sec)
            {
                string nom = Pilote(kv.Key);
                if (!parPilote.TryGetValue(nom, out var p)) parPilote[nom] = p = new Stat();
                var s = kv.Value;
                p.Nb += s.Nb; p.Total += s.Total; p.N1 += s.N1; p.N4 += s.N4; p.Isr |= s.Isr;
                if (s.Max > p.Max) p.Max = s.Max;
            }
            double us = 1e6 / _freq;
            if (parPilote.Count == 0) { e["DPC_MaxUs"] = 0; e["DPC_TotalMs"] = 0; return; }
            var plusLong = parPilote.OrderByDescending(x => x.Value.Max).First();
            var plusCharge = parPilote.OrderByDescending(x => x.Value.Total).First();
            e["DPC_MaxUs"] = plusLong.Value.Max * us;
            e.DPC_Pilote = plusLong.Key;
            e["DPC_TotalMs"] = parPilote.Values.Sum(x => x.Total) * us / 1000;
            e.DPC_PiloteCharge = plusCharge.Key;
            e["DPC_PiloteChargeMs"] = plusCharge.Value.Total * us / 1000;
            foreach (var kv in parPilote)
            {
                if (!_total.TryGetValue(kv.Key, out var b)) _total[kv.Key] = b = new Bilan { Nom = kv.Key };
                b.Nb += kv.Value.Nb; b.N1 += kv.Value.N1; b.N4 += kv.Value.N4; b.Isr |= kv.Value.Isr;
                b.TotalMs += kv.Value.Total * us / 1000;
                b.MaxUs = Math.Max(b.MaxUs, kv.Value.Max * us);
            }
        }

        // Pilotes les plus longs et les plus chargés de la partie, enregistrés avec la session (lignes « Pilote_… »)
        public void Resumer(Dictionary<string, string> mat)
        {
            mat["DPC_Etat"] = Etat;
            if (_total.Count == 0) return;
            var garder = _total.Values.OrderByDescending(b => b.MaxUs).Take(8)
                         .Union(_total.Values.OrderByDescending(b => b.TotalMs).Take(8)).ToList();
            var inv = CultureInfo.InvariantCulture;
            foreach (var b in garder)
            {
                b.Description = Description(b.Nom);
                mat["Pilote_" + b.Nom] = string.Join(";", b.Nb.ToString(inv), b.TotalMs.ToString("0.###", inv), b.MaxUs.ToString("0", inv),
                    b.N1.ToString(inv), b.N4.ToString(inv), b.Isr ? "1" : "0", (b.Description ?? "").Replace(";", ",").Replace("\r", " ").Replace("\n", " "));
            }
        }

        // Description et éditeur lus dans le fichier du pilote
        string Description(string nom)
        {
            try
            {
                int i = Array.FindIndex(_noms, x => string.Equals(x, nom, StringComparison.OrdinalIgnoreCase));
                if (i < 0) return "";
                string c = _chemins[i], win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                if (c.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase)) c = Path.Combine(win, c.Substring(12));
                else if (c.StartsWith(@"\??\")) c = c.Substring(4);
                else if (c.StartsWith(@"\Windows\", StringComparison.OrdinalIgnoreCase)) c = Path.Combine(win, c.Substring(9));
                else if (!Path.IsPathRooted(c) || c.StartsWith(@"\")) c = Path.Combine(win, c.TrimStart('\\'));
                if (!File.Exists(c)) return "";
                var v = FileVersionInfo.GetVersionInfo(c);
                string d = (v.FileDescription ?? "").Trim(), s = (v.CompanyName ?? "").Trim();
                return d.Length == 0 ? s : s.Length == 0 || d.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0 ? d : d + " — " + s;
            }
            catch { return ""; }
        }

        // Relecture des lignes « Pilote_… » d'une session
        public static List<Bilan> Relire(Dictionary<string, string> mat)
        {
            var l = new List<Bilan>();
            if (mat == null) return l;
            foreach (var kv in mat)
            {
                if (!kv.Key.StartsWith("Pilote_")) continue;
                var p = (kv.Value ?? "").Split(new[] { ';' }, 7);
                if (p.Length < 6) continue;
                l.Add(new Bilan
                {
                    Nom = kv.Key.Substring(7), Nb = (long)(Outils.Num(p[0]) ?? 0), TotalMs = Outils.Num(p[1]) ?? 0, MaxUs = Outils.Num(p[2]) ?? 0,
                    N1 = (long)(Outils.Num(p[3]) ?? 0), N4 = (long)(Outils.Num(p[4]) ?? 0), Isr = p[5].Trim() == "1", Description = p.Length > 6 ? p[6].Trim() : ""
                });
            }
            return l;
        }

        void Liberer()
        {
            if (_props != IntPtr.Zero) { Marshal.FreeHGlobal(_props); _props = IntPtr.Zero; }
        }

        public void Arreter()
        {
            Actif = false;
            try { if (_props != IntPtr.Zero) ControlTrace(_session, NomSession, _props, 1); else ArreterSessionExistante(); } catch { }
            try { if (_trace != ulong.MaxValue) CloseTrace(_trace); } catch { }
            _trace = ulong.MaxValue;
            try { _thread?.Join(3000); } catch { }
            Liberer();
            if (_logfile != IntPtr.Zero && (_thread == null || !_thread.IsAlive)) { Marshal.FreeHGlobal(_logfile); _logfile = IntPtr.Zero; }
            if (_nomPtr != IntPtr.Zero && (_thread == null || !_thread.IsAlive)) { Marshal.FreeHGlobal(_nomPtr); _nomPtr = IntPtr.Zero; }
        }

        public void Dispose() { Arreter(); }
    }
}
