using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace DetecteurLags
{
    // ------------------------------------------------------------------------------------------
    // Compteurs de performance Windows (PDH), noms anglais => indépendants de la langue de Windows
    // ------------------------------------------------------------------------------------------
    sealed class Pdh : IDisposable
    {
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhOpenQuery(string src, IntPtr user, out IntPtr q);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhAddEnglishCounter(IntPtr q, string path, IntPtr user, out IntPtr c);
        [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr q);
        [DllImport("pdh.dll")] static extern uint PdhGetFormattedCounterValue(IntPtr c, uint fmt, out uint type, out Valeur v);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhGetFormattedCounterArray(IntPtr c, uint fmt, ref uint size, out uint count, IntPtr buf);
        [DllImport("pdh.dll")] static extern uint PdhCloseQuery(IntPtr q);

        [StructLayout(LayoutKind.Explicit)]
        struct Valeur { [FieldOffset(0)] public uint CStatus; [FieldOffset(8)] public double Double; }

        const uint FMT = 0x200 | 0x8000; // PDH_FMT_DOUBLE | PDH_FMT_NOCAP100
        const uint PDH_MORE_DATA = 0x800007D2;

        IntPtr _q;
        readonly Dictionary<string, IntPtr> _c = new Dictionary<string, IntPtr>();
        public readonly List<string> Echecs = new List<string>();

        public Pdh() { PdhOpenQuery(null, IntPtr.Zero, out _q); }

        public bool Ajouter(string cle, string chemin)
        {
            if (PdhAddEnglishCounter(_q, chemin, IntPtr.Zero, out IntPtr h) == 0) { _c[cle] = h; return true; }
            Echecs.Add(chemin);
            return false;
        }

        public void Collecter() { if (_q != IntPtr.Zero) PdhCollectQueryData(_q); }

        public double? Lire(string cle)
        {
            if (!_c.TryGetValue(cle, out IntPtr h)) return null;
            if (PdhGetFormattedCounterValue(h, FMT, out _, out Valeur v) != 0) return null;
            if (v.CStatus > 1) return null;
            if (double.IsNaN(v.Double) || double.IsInfinity(v.Double)) return null;
            return v.Double;
        }

        public Dictionary<string, double> LireTableau(string cle)
        {
            var res = new Dictionary<string, double>();
            if (!_c.TryGetValue(cle, out IntPtr h)) return res;
            uint taille = 0;
            uint r = PdhGetFormattedCounterArray(h, FMT, ref taille, out uint n, IntPtr.Zero);
            if (r != PDH_MORE_DATA || taille == 0) return res;
            IntPtr buf = Marshal.AllocHGlobal((int)taille);
            try
            {
                if (PdhGetFormattedCounterArray(h, FMT, ref taille, out n, buf) != 0) return res;
                int tailleItem = 8 + 16; // pointeur (aligné à 8) + PDH_FMT_COUNTERVALUE
                if (IntPtr.Size == 4) tailleItem = 24;
                for (int i = 0; i < n; i++)
                {
                    IntPtr item = IntPtr.Add(buf, i * tailleItem);
                    string nom = Marshal.PtrToStringUni(Marshal.ReadIntPtr(item));
                    uint statut = (uint)Marshal.ReadInt32(item, 8);
                    double val = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item, 16));
                    if (statut > 1 || nom == null || double.IsNaN(val)) continue;
                    if (res.ContainsKey(nom)) res[nom] += val; else res[nom] = val;
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
            return res;
        }

        public void Dispose() { if (_q != IntPtr.Zero) { PdhCloseQuery(_q); _q = IntPtr.Zero; } }
    }

    // ------------------------------------------------------------------------------------------
    // Charge GPU par processus (compteurs "GPU Engine")
    // ------------------------------------------------------------------------------------------
    static class GpuMoteurs
    {
        static readonly Regex Nom = new Regex(@"^pid_(\d+)_(luid_0x[0-9A-Fa-f]+_0x[0-9A-Fa-f]+_phys_\d+_eng_\d+)_engtype_(.*)$", RegexOptions.Compiled);

        // parPid : charge du moteur le plus utilisé par chaque processus ; max : moteur le plus occupé
        public static void Calculer(Dictionary<string, double> brut, out Dictionary<int, double> parPid, out double? max)
        {
            var parMoteur = new Dictionary<string, double>();
            var parPidMoteur = new Dictionary<string, double>();
            foreach (var kv in brut)
            {
                if (kv.Value <= 0) continue;
                var m = Nom.Match(kv.Key);
                if (!m.Success) continue;
                string moteur = m.Groups[2].Value;
                parMoteur.TryGetValue(moteur, out double a); parMoteur[moteur] = a + kv.Value;
                string k = m.Groups[1].Value + "|" + moteur;
                parPidMoteur.TryGetValue(k, out double b); parPidMoteur[k] = b + kv.Value;
            }
            parPid = new Dictionary<int, double>();
            foreach (var kv in parPidMoteur)
            {
                int pid = int.Parse(kv.Key.Split('|')[0], CultureInfo.InvariantCulture);
                if (!parPid.TryGetValue(pid, out double v) || kv.Value > v) parPid[pid] = Math.Min(100, kv.Value);
            }
            max = parMoteur.Count > 0 ? Math.Min(100, parMoteur.Values.Max()) : (double?)null;
        }

        public static Dictionary<int, double> MesurerUneFois()
        {
            using (var p = new Pdh())
            {
                p.Ajouter("gpu", @"\GPU Engine(*)\Utilization Percentage");
                p.Collecter(); Thread.Sleep(1000); p.Collecter();
                Calculer(p.LireTableau("gpu"), out var parPid, out _);
                return parPid;
            }
        }
    }

    // ------------------------------------------------------------------------------------------
    // nvidia-smi en continu
    // ------------------------------------------------------------------------------------------
    sealed class NvidiaSmi : IDisposable
    {
        public string Chemin;
        public string Champs;
        Process _p;
        volatile string _derniere;

        public static string Trouver()
        {
            string sys = Environment.GetFolderPath(Environment.SpecialFolder.System);
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            foreach (var c in new[] { Path.Combine(sys, "nvidia-smi.exe"), Path.Combine(pf, @"NVIDIA Corporation\NVSMI\nvidia-smi.exe") })
                if (File.Exists(c)) return c;
            try
            {
                string repo = Path.Combine(sys, @"DriverStore\FileRepository");
                foreach (var d in Directory.GetDirectories(repo, "nv*"))
                {
                    string f = Path.Combine(d, "nvidia-smi.exe");
                    if (File.Exists(f)) return f;
                }
            }
            catch { }
            return null;
        }

        static string Executer(string exe, string args, int delaiMs, out int code)
        {
            code = -1;
            try
            {
                var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                using (var p = Process.Start(psi))
                {
                    Outils.Rattacher(p);
                    string o = p.StandardOutput.ReadToEnd();
                    if (!p.WaitForExit(delaiMs)) { try { p.Kill(); } catch { } return null; }
                    code = p.ExitCode;
                    return o;
                }
            }
            catch { return null; }
        }

        public bool Demarrer()
        {
            Chemin = Trouver();
            if (Chemin == null) return false;
            const string b = "utilization.gpu,clocks.gr,clocks.mem,temperature.gpu,power.draw,memory.used,memory.total,pstate,utilization.memory";
            foreach (var r in new[] { "clocks_event_reasons.active", "clocks_throttle_reasons.active", "" })
            {
                string q = r == "" ? b : b + "," + r;
                string o = Executer(Chemin, "--query-gpu=" + q + " --format=csv,noheader,nounits", 10000, out int code);
                if (code == 0 && !string.IsNullOrWhiteSpace(o) && !o.Contains("not a valid field") && !o.Contains("Invalid")) { Champs = q; break; }
            }
            if (Champs == null) return false;
            try
            {
                var psi = new ProcessStartInfo(Chemin, "--query-gpu=" + Champs + " --format=csv,noheader,nounits -lms 1000")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                _p = new Process { StartInfo = psi };
                _p.OutputDataReceived += (s, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) _derniere = e.Data; };
                _p.ErrorDataReceived += (s, e) => { };
                _p.Start();
                Outils.Rattacher(_p);
                _p.BeginOutputReadLine(); _p.BeginErrorReadLine();
                return true;
            }
            catch { return false; }
        }

        public void Remplir(Echantillon e)
        {
            string l = _derniere;
            if (l == null) return;
            var p = l.Split(',');
            if (p.Length < 8) return;
            e["GPU_Util"] = Outils.Num(p[0]); e["GPU_MHz"] = Outils.Num(p[1]); e["GPU_MemMHz"] = Outils.Num(p[2]);
            e["GPU_TempC"] = Outils.Num(p[3]); e["GPU_W"] = Outils.Num(p[4]);
            double? vu = Outils.Num(p[5]), vt = Outils.Num(p[6]);
            if (vu.HasValue && vt > 0) e["GPU_VRAM_Pct"] = 100.0 * vu / vt;
            e.GPU_PState = p[7].Trim();
            if (p.Length >= 9) e["GPU_MemUtil"] = Outils.Num(p[8]);
            if (p.Length >= 10)
            {
                string h = p[9].Trim();
                if (h.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
                    ulong.TryParse(h.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong r)) e["GPU_Raisons"] = r;
            }
        }

        public void Dispose() { try { if (_p != null && !_p.HasExited) _p.Kill(); } catch { } }
    }

    // ------------------------------------------------------------------------------------------
    // Collecte d'un échantillon par seconde
    // ------------------------------------------------------------------------------------------
    sealed class Collecteur : IDisposable
    {
        readonly Pdh _pdh = new Pdh();
        readonly NvidiaSmi _nv = new NvidiaSmi();
        public bool NvidiaOk;
        readonly Stopwatch _sw;
        readonly int _nbCoeurs = Environment.ProcessorCount;
        Dictionary<int, double> _precProc = new Dictionary<int, double>();
        long _precProcT;
        Dictionary<int, double> _precThreads = new Dictionary<int, double>();
        long _precThreadsT;
        static readonly HashSet<string> Ignorer = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Idle", "nvidia-smi", "DetecteurLags", "PourquoiCaLag" };

        static readonly int MonPid = Process.GetCurrentProcess().Id;

        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref EtatMemoire m);
        [StructLayout(LayoutKind.Sequential)] struct EtatMemoire { public uint Taille, Charge; public ulong Physique, PhysiqueDispo, Page, PageDispo, Virtuelle, VirtuelleDispo, Etendue; }
        readonly double _ramTotMo = RamTotaleMo();
        static double RamTotaleMo() { try { var m = new EtatMemoire { Taille = 64 }; return GlobalMemoryStatusEx(ref m) ? m.Physique / 1048576.0 : 0; } catch { return 0; } }

        [DllImport("kernel32.dll")] static extern bool GetProcessIoCounters(IntPtr h, out IoCounters c);
        [StructLayout(LayoutKind.Sequential)] struct IoCounters { public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes; }
        ulong _precLecture, _precEcriture; long _precLectureT;
        readonly bool _disqueJeu;

        public Collecteur(Stopwatch sw, string lecteurJeu = null)
        {
            _sw = sw;
            if (!string.IsNullOrEmpty(lecteurJeu))
            {
                _disqueJeu = _pdh.Ajouter("djIdle", @"\LogicalDisk(" + lecteurJeu + @")\% Idle Time");
                _pdh.Ajouter("djLat", @"\LogicalDisk(" + lecteurJeu + @")\Avg. Disk sec/Transfer");
                foreach (var c in new[] { Tuple.Create("djRIops", "Disk Reads/sec"), Tuple.Create("djWIops", "Disk Writes/sec"), Tuple.Create("djRB", "Disk Read Bytes/sec"),
                                          Tuple.Create("djWB", "Disk Write Bytes/sec"), Tuple.Create("djRLat", "Avg. Disk sec/Read"), Tuple.Create("djWLat", "Avg. Disk sec/Write"),
                                          Tuple.Create("djFile", "Current Disk Queue Length") })
                    _pdh.Ajouter(c.Item1, @"\LogicalDisk(" + lecteurJeu + @")\" + c.Item2);
            }
            _pdh.Ajouter("perfCoeurs", @"\Processor Information(*)\% Processor Performance");
            _pdh.Ajouter("vramDed", @"\GPU Adapter Memory(*)\Dedicated Usage");
            _pdh.Ajouter("vramPart", @"\GPU Adapter Memory(*)\Shared Usage");
            _pdh.Ajouter("vramProcDed", @"\GPU Process Memory(*)\Dedicated Usage");
            _pdh.Ajouter("vramProcPart", @"\GPU Process Memory(*)\Shared Usage");
            _pdh.Ajouter("cpu", @"\Processor(*)\% Processor Time");
            _pdh.Ajouter("dpc", @"\Processor(*)\% DPC Time");
            _pdh.Ajouter("int", @"\Processor(*)\% Interrupt Time");
            _pdh.Ajouter("perf", @"\Processor Information(_Total)\% Processor Performance");
            _pdh.Ajouter("limite", @"\Processor Information(_Total)\% Performance Limit");
            _pdh.Ajouter("freq", @"\Processor Information(_Total)\Processor Frequency");
            _pdh.Ajouter("tz", @"\Thermal Zone Information(*)\Temperature");
            _pdh.Ajouter("tzp", @"\Thermal Zone Information(*)\% Passive Limit");
            _pdh.Ajouter("ramdispo", @"\Memory\Available MBytes");
            _pdh.Ajouter("pages", @"\Memory\Pages Input/sec");
            _pdh.Ajouter("commit", @"\Memory\% Committed Bytes In Use");
            _pdh.Ajouter("engagee", @"\Memory\Committed Bytes");
            _pdh.Ajouter("dIdle", @"\PhysicalDisk(_Total)\% Idle Time");
            _pdh.Ajouter("dLat", @"\PhysicalDisk(_Total)\Avg. Disk sec/Transfer");
            _pdh.Ajouter("dFile", @"\PhysicalDisk(_Total)\Current Disk Queue Length");
            _pdh.Ajouter("gpu", @"\GPU Engine(*)\Utilization Percentage");
            _pdh.Collecter();
            NvidiaOk = _nv.Demarrer();
            MesurerProcessus(0);
        }

        public List<string> CompteursAbsents => _pdh.Echecs;
        public string NvidiaChemin => _nv.Chemin;
        public double VramTotaleMo;
        public List<int> DerniersThreads = new List<int>();

        public Echantillon Mesurer(int jeuPid)
        {
            var chrono = Stopwatch.StartNew();
            _pdh.Collecter();
            var e = new Echantillon { Horodatage = DateTime.Now, T = _sw.Elapsed.TotalSeconds };

            var cpu = _pdh.LireTableau("cpu"); var dpc = _pdh.LireTableau("dpc"); var itr = _pdh.LireTableau("int");
            if (cpu.TryGetValue("_Total", out double ct)) e["CPU_Total"] = ct;
            var coeurs = cpu.Where(k => k.Key != "_Total").Select(k => k.Value).ToList();
            if (coeurs.Count > 0) e["CPU_CoeurMax"] = coeurs.Max();
            if (dpc.TryGetValue("_Total", out double dt)) e["CPU_DPC"] = dt;
            if (itr.TryGetValue("_Total", out double it)) e["CPU_Interruptions"] = it;
            double? dpcMax = null;
            foreach (var kv in dpc)
            {
                if (kv.Key == "_Total") continue;
                itr.TryGetValue(kv.Key, out double i2);
                double v = kv.Value + i2;
                if (dpcMax == null || v > dpcMax) dpcMax = v;
            }
            e["CPU_DPC_CoeurMax"] = dpcMax;

            double? perf = _pdh.Lire("perf"), freq = _pdh.Lire("freq");
            e["CPU_PerfPct"] = perf; e["CPU_LimitePct"] = _pdh.Lire("limite");
            if (perf > 0 && freq > 0) e["CPU_MHz"] = freq * perf / 100.0;

            var tz = _pdh.LireTableau("tz");
            var temps = tz.Values.Where(v => v > 0).Select(v => v - 273.15).ToList();
            if (temps.Count > 0) e["Therm_TempC"] = temps.Max();
            var tzp = _pdh.LireTableau("tzp");
            if (tzp.Count > 0) e["Therm_LimitePassivePct"] = tzp.Values.Min();

            e["RAM_DispoMB"] = _pdh.Lire("ramdispo"); e["RAM_PagesEntree"] = _pdh.Lire("pages"); e["RAM_CommitPct"] = _pdh.Lire("commit");
            { var eg = _pdh.Lire("engagee"); if (eg.HasValue) e["RAM_EngageeMB"] = eg / 1048576.0; }
            double? idle = _pdh.Lire("dIdle");
            if (idle.HasValue) e["Disque_ActifPct"] = Math.Max(0, Math.Min(100, 100 - idle.Value));
            double? lat = _pdh.Lire("dLat");
            if (lat.HasValue) e["Disque_LatenceMs"] = lat * 1000.0;
            e["Disque_File"] = _pdh.Lire("dFile");

            GpuMoteurs.Calculer(_pdh.LireTableau("gpu"), out var parPid, out var gmax);
            e["GPU_UtilWin"] = gmax;
            if (jeuPid > 0) e["Jeu_GPU"] = parPid.TryGetValue(jeuPid, out double jg) ? jg : 0;
            if (NvidiaOk) _nv.Remplir(e);
            var vp = _pdh.LireTableau("vramPart");
            if (vp.Count > 0) e["GPU_VRAMPartagee_MB"] = vp.Values.Max() / 1048576.0;
            if (jeuPid > 0)
            {
                string prefixe = "pid_" + jeuPid + "_";
                double ded = 0, part = 0; bool trouve = false;
                foreach (var kv in _pdh.LireTableau("vramProcDed")) if (kv.Key.StartsWith(prefixe)) { ded += kv.Value; trouve = true; }
                foreach (var kv in _pdh.LireTableau("vramProcPart")) if (kv.Key.StartsWith(prefixe)) part += kv.Value;
                if (trouve) { e["Jeu_VRAM_MB"] = ded / 1048576.0; e["Jeu_VRAMPartagee_MB"] = part / 1048576.0; }
            }
            if (!e["GPU_VRAM_Pct"].HasValue)
            {
                var vd = _pdh.LireTableau("vramDed");
                if (vd.Count > 0 && VramTotaleMo > 0) e["GPU_VRAM_Pct"] = 100.0 * vd.Values.Max() / 1048576.0 / VramTotaleMo;
            }
            // Fréquence du cœur le plus rapide
            var pc = _pdh.LireTableau("perfCoeurs").Where(k => !k.Key.Contains("_Total")).Select(k => k.Value).ToList();
            if (pc.Count > 0 && freq > 0) e["CPU_MHzMaxCoeur"] = freq * pc.Max() / 100.0;
            // Disque du jeu
            if (_disqueJeu)
            {
                double? ji = _pdh.Lire("djIdle");
                if (ji.HasValue) e["DisqueJeu_ActifPct"] = Math.Max(0, Math.Min(100, 100 - ji.Value));
                double? jl = _pdh.Lire("djLat");
                if (jl.HasValue) e["DisqueJeu_LatenceMs"] = jl * 1000.0;
                e["DJ_LectIOPS"] = _pdh.Lire("djRIops"); e["DJ_EcrIOPS"] = _pdh.Lire("djWIops");
                var rb = _pdh.Lire("djRB"); var wb = _pdh.Lire("djWB");
                if (rb.HasValue) e["DJ_LectMBs"] = rb / 1048576.0;
                if (wb.HasValue) e["DJ_EcrMBs"] = wb / 1048576.0;
                var rl = _pdh.Lire("djRLat"); var wl = _pdh.Lire("djWLat");
                if (rl.HasValue) e["DJ_LatLectMs"] = rl * 1000.0;
                if (wl.HasValue) e["DJ_LatEcrMs"] = wl * 1000.0;
                e["DJ_File"] = _pdh.Lire("djFile");
            }
            // Secteur / batterie
            try
            {
                var pl = System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus;
                if (pl == System.Windows.Forms.PowerLineStatus.Online) e["Secteur"] = 1; else if (pl == System.Windows.Forms.PowerLineStatus.Offline) e["Secteur"] = 0;
            }
            catch { }

            var proc = MesurerProcessus(jeuPid);
            if (jeuPid > 0)
            {
                if (proc.TryGetValue(jeuPid, out var jp)) e["Jeu_CPU"] = jp.Item2;
                try
                {
                    using (var p = Process.GetProcessById(jeuPid))
                    {
                        e["Jeu_RAM_MB"] = p.WorkingSet64 / 1048576.0; e["Jeu_ThreadMax"] = ThreadMax(p); e["Jeu_ThreadsActifs"] = _nbActifs;
                        DerniersThreads = new List<int>(_precThreads.Keys);
                        if (GetProcessIoCounters(p.Handle, out IoCounters io))
                        {
                            long now = Stopwatch.GetTimestamp();
                            if (_precLectureT != 0 && io.ReadBytes >= _precLecture && io.WriteBytes >= _precEcriture)
                            {
                                double dts = (now - _precLectureT) / (double)Stopwatch.Frequency;
                                e["Jeu_LectureMBs"] = (io.ReadBytes - _precLecture) / 1048576.0 / dts;
                                e["Jeu_EcritureMBs"] = (io.WriteBytes - _precEcriture) / 1048576.0 / dts;
                            }
                            _precLecture = io.ReadBytes; _precEcriture = io.WriteBytes; _precLectureT = now;
                        }
                    }
                }
                catch { }
            }
            // Autres programmes, regroupés par nom (une compilation lance plusieurs « dotnet », un navigateur plusieurs « chrome »)
            var parNom = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in proc)
            {
                if (kv.Key == jeuPid || kv.Key == 0 || kv.Key == MonPid) continue;
                if (Ignorer.Contains(kv.Value.Item1) || kv.Value.Item1.StartsWith("PresentMon", StringComparison.OrdinalIgnoreCase)) continue;
                parNom.TryGetValue(kv.Value.Item1, out double v); parNom[kv.Value.Item1] = v + kv.Value.Item2;
            }
            var tri = parNom.OrderByDescending(x => x.Value).ToList();
            if (tri.Count > 0) { e.AutreProc = tri[0].Key; e["AutreProc_CPU"] = tri[0].Value; }
            e.AutresProc = string.Join("|", tri.Where(x => x.Value >= 1).Take(6).Select(x => x.Key.Replace("|", " ").Replace(":", " ") + ":" + x.Value.ToString("0.#", CultureInfo.InvariantCulture)));

            e.Facteurs = Analyse.Facteurs(e, 0, _ramTotMo);
            e.Limite = Analyse.Limite(e.Facteurs);
            e["Cout_ms"] = chrono.Elapsed.TotalMilliseconds;
            return e;
        }

        Dictionary<int, Tuple<string, double>> MesurerProcessus(int jeuPid)
        {
            long now = Stopwatch.GetTimestamp();
            double dt = _precProcT == 0 ? 0 : (now - _precProcT) / (double)Stopwatch.Frequency;
            var nouv = new Dictionary<int, double>();
            var res = new Dictionary<int, Tuple<string, double>>();
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    double t = p.TotalProcessorTime.TotalSeconds;
                    nouv[p.Id] = t;
                    if (dt > 0 && _precProc.TryGetValue(p.Id, out double t0))
                        res[p.Id] = Tuple.Create(p.ProcessName, Math.Max(0, 100.0 * (t - t0) / dt / _nbCoeurs));
                }
                catch { }
                finally { p.Dispose(); }
            }
            _precProc = nouv; _precProcT = now;
            return res;
        }

        int _nbActifs;
        double? ThreadMax(Process p)
        {
            long now = Stopwatch.GetTimestamp();
            double dt = _precThreadsT == 0 ? 0 : (now - _precThreadsT) / (double)Stopwatch.Frequency;
            var nouv = new Dictionary<int, double>();
            double? max = null; int actifs = 0;
            try
            {
                foreach (ProcessThread th in p.Threads)
                {
                    try
                    {
                        double t = th.TotalProcessorTime.TotalSeconds;
                        nouv[th.Id] = t;
                        if (dt > 0 && _precThreads.TryGetValue(th.Id, out double t0))
                        {
                            double v = 100.0 * (t - t0) / dt;
                            if (max == null || v > max) max = v;
                            if (v >= 50) actifs++;
                        }
                    }
                    catch { }
                }
            }
            catch { }
            _precThreads = nouv; _precThreadsT = now; _nbActifs = actifs;
            if (max > 100) max = 100;
            return max;
        }

        public void Dispose() { _pdh.Dispose(); _nv.Dispose(); }
    }

    // ------------------------------------------------------------------------------------------
    // PresentMon : temps de chaque image, lu en direct sur sa sortie standard
    // ------------------------------------------------------------------------------------------
    sealed class PresentMonCapture : IDisposable
    {
        public string Exe;
        Process _p;
        StreamWriter _csv;
        readonly FormatFrames _format = new FormatFrames();
        readonly object _verrou = new object();
        public readonly List<Frame> Frames = new List<Frame>();
        DateTime _debut;
        Stopwatch _sw;
        readonly DetecteurSaccades _detecteur = new DetecteurSaccades();
        public event Action<Evenement> Saccade;   // saccade confirmée (5 s après sa fin)
        public PresentMonCapture() { _detecteur.Confirme += ev => Saccade?.Invoke(ev); }
        public string Erreur;

        public static bool Integre;
        public double Decalage = double.NaN;   // secondes ajoutées à l'heure PresentMon des images (0 si elle est juste)

        // Un PresentMon posé à côté de l'exe est prioritaire ; sinon la copie intégrée à l'exe est extraite.
        public static string Trouver(string dossier)
        {
            Integre = false;
            try
            {
                var f = Directory.GetFiles(dossier, "PresentMon*.exe", SearchOption.TopDirectoryOnly)
                    .OrderByDescending(File.GetLastWriteTime).FirstOrDefault();
                if (f != null) return f;
            }
            catch { }
            string x = Extraire();
            Integre = x != null;
            return x;
        }

        static string Extraire()
        {
            try
            {
                byte[] data;
                using (var s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("PresentMon.exe"))
                {
                    if (s == null) return null;
                    data = new byte[s.Length];
                    int lu = 0; while (lu < data.Length) { int n = s.Read(data, lu, data.Length - lu); if (n <= 0) break; lu += n; }
                }
                string empreinte;
                using (var sha = System.Security.Cryptography.SHA256.Create()) empreinte = BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "");
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DetecteurLags");
                Directory.CreateDirectory(dir);
                string chemin = Path.Combine(dir, "PresentMon-" + empreinte.Substring(0, 12) + ".exe");
                if (File.Exists(chemin))
                {
                    using (var sha = System.Security.Cryptography.SHA256.Create())
                        if (BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(chemin))).Replace("-", "") == empreinte) return chemin;
                }
                File.WriteAllBytes(chemin, data);
                return chemin;
            }
            catch { return null; }
        }

        public bool Demarrer(string exe, int pid, DateTime debut, Stopwatch sw, string csv)
        {
            Exe = exe; _debut = debut; _sw = sw;
            _csv = new StreamWriter(csv, false, new UTF8Encoding(false)) { AutoFlush = false };
            string b = "--process_id " + pid + " --output_stdout --no_console_stats --session_name DetecteurLags --stop_existing_session --terminate_on_proc_exit";
            foreach (var extra in new[] { " --date_time", "" })
            {
                try
                {
                    var psi = new ProcessStartInfo(exe, b + extra) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                    var p = new Process { StartInfo = psi };
                    var err = new StringBuilder();
                    p.OutputDataReceived += (s, e) => { if (e.Data != null) Ligne(e.Data); };
                    p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (err) err.AppendLine(e.Data); };
                    p.Start(); Outils.Rattacher(p); p.BeginOutputReadLine(); p.BeginErrorReadLine();
                    if (p.WaitForExit(2500)) { Erreur = err.ToString().Trim(); continue; }
                    _p = p; return true;
                }
                catch (Exception ex) { Erreur = ex.Message; return false; }
            }
            return false;
        }

        void Ligne(string l)
        {
            lock (_verrou)
            {
                if (!_format.EnteteLue)
                {
                    if (!l.Contains(",")) return; // message éventuel
                    _format.LireEntete(l);
                    _csv.WriteLine(l);
                    return;
                }
                _csv.WriteLine(l);
                var f = _format.LireLigne(l, _debut);
                if (f == null) return;
                double arrivee = _sw.Elapsed.TotalSeconds;
                if (double.IsNaN(f.T)) f.T = arrivee;
                else
                {
                    // Heure PresentMon (--date_time) : si elle est décalée de l'horloge du logiciel (fuseau horaire, UTC),
                    // le décalage mesuré sur la première image est appliqué à toutes les images.
                    if (double.IsNaN(Decalage)) Decalage = Math.Abs(arrivee - f.T) > 60 ? Math.Round(arrivee - f.T) : 0;
                    f.T += Decalage;
                }
                Frames.Add(f);
                // détection en direct
                _detecteur.Ajouter(f);
            }
        }

        public bool AvecCpuGpu => _format.AvecCpuGpu;

        // FPS et frametime sur la dernière seconde
        public void Stats(out double fps, out double ftMax, out int n)
        {
            fps = 0; ftMax = 0; n = 0;
            lock (_verrou)
            {
                if (Frames.Count == 0) return;
                double tFin = Frames[Frames.Count - 1].T, somme = 0;
                for (int i = Frames.Count - 1; i >= 0 && Frames[i].T >= tFin - 1.0; i--) { somme += Frames[i].Ft; n++; if (Frames[i].Ft > ftMax) ftMax = Frames[i].Ft; }
                if (somme > 0) fps = 1000.0 * n / somme;
            }
        }

        public List<Frame> Copie(double depuis)
        {
            lock (_verrou) { return Frames.Where(f => f.T >= depuis).ToList(); }
        }

        public void Arreter()
        {
            if (_p != null)
            {
                try
                {
                    var psi = new ProcessStartInfo(Exe, "--session_name DetecteurLags --terminate_existing_session") { UseShellExecute = false, CreateNoWindow = true };
                    using (var t = Process.Start(psi)) { Outils.Rattacher(t); t.WaitForExit(5000); }
                }
                catch { }
                try { if (!_p.WaitForExit(5000)) _p.Kill(); } catch { }
                try { _p.WaitForExit(2000); } catch { }
            }
            lock (_verrou) { try { _csv?.Flush(); _csv?.Dispose(); } catch { } _csv = null; }
        }

        public void Dispose() { Arreter(); }
    }

    // Lecture des colonnes PresentMon (1.x, 2.x et versions récentes)
    sealed class FormatFrames
    {
        public bool EnteteLue;
        int iFt = -1, iCpu = -1, iGpu = -1, iT = -1;
        public string ModeT = "";
        public bool AvecCpuGpu => iCpu >= 0 && iGpu >= 0;
        public bool Valide => iFt >= 0;

        public void LireEntete(string l)
        {
            var c = l.Split(',').Select(x => x.Trim()).ToList();
            Func<string[], int> idx = noms => { foreach (var n in noms) { int i = c.IndexOf(n); if (i >= 0) return i; } return -1; };
            iFt = idx(new[] { "FrameTime", "MsBetweenAppStart", "MsBetweenPresents" });
            iCpu = idx(new[] { "CPUBusy", "MsCPUBusy" });
            iGpu = idx(new[] { "GPUBusy", "MsGPUBusy" });
            iT = idx(new[] { "CPUStartDateTime", "TimeInDateTime" });
            if (iT >= 0) ModeT = "date";
            else
            {
                iT = idx(new[] { "CPUStartTimeInMs", "TimeInMs" });
                if (iT >= 0) ModeT = "ms";
                else { iT = idx(new[] { "CPUStartTimeInSeconds", "TimeInSeconds", "CPUStartTime" }); if (iT >= 0) ModeT = "auto"; }
            }
            EnteteLue = true;
        }

        public Frame LireLigne(string l, DateTime debut)
        {
            if (iFt < 0) return null;
            var c = l.Split(',');
            if (c.Length <= iFt) return null;
            double? ft = Outils.Num(c[iFt]);
            if (ft == null || ft <= 0) return null;
            var f = new Frame { Ft = ft.Value, T = double.NaN, Cpu = double.NaN, Gpu = double.NaN };
            if (iCpu >= 0 && c.Length > iCpu) f.Cpu = Outils.Num(c[iCpu]) ?? double.NaN;
            if (iGpu >= 0 && c.Length > iGpu) f.Gpu = Outils.Num(c[iGpu]) ?? double.NaN;
            if (iT >= 0 && c.Length > iT)
            {
                if (ModeT == "date") { var d = Outils.DatePresentMon(c[iT]); if (d.HasValue) f.T = (d.Value - debut).TotalSeconds; }
                else { var v = Outils.Num(c[iT]); if (v.HasValue) f.Brut = v.Value; }
            }
            return f;
        }
    }

    sealed class Frame
    {
        public double T, Ft, Cpu, Gpu, Brut = double.NaN;
        public bool Saccade;
        public string Cause => Analyse.CauseFrame(this);
    }

    // ------------------------------------------------------------------------------------------
    // Échantillon
    // ------------------------------------------------------------------------------------------
    sealed class Echantillon
    {
        public static readonly string[] Colonnes = {
            "Horodatage", "T",
            "CPU_Total", "CPU_CoeurMax", "CPU_DPC", "CPU_Interruptions", "CPU_DPC_CoeurMax",
            "CPU_PerfPct", "CPU_LimitePct", "CPU_MHz", "Therm_TempC", "Therm_LimitePassivePct",
            "Jeu_CPU", "Jeu_ThreadMax", "Jeu_GPU", "Jeu_RAM_MB",
            "AutreProc", "AutreProc_CPU", "AutresProc",
            "GPU_Util", "GPU_UtilWin", "GPU_MHz", "GPU_MemMHz", "GPU_TempC", "GPU_W", "GPU_VRAM_Pct",
            "GPU_PState", "GPU_Raisons",
            "RAM_DispoMB", "RAM_PagesEntree", "RAM_CommitPct",
            "Disque_ActifPct", "Disque_LatenceMs", "Disque_File",
            "CPU_MHzMaxCoeur", "GPU_MemUtil", "Jeu_IPC", "Jeu_L3_MPKI", "Jeu_L3_DefautPct", "CPU_IPC",
            "DJ_LectIOPS", "DJ_EcrIOPS", "DJ_LectMBs", "DJ_EcrMBs", "DJ_LatLectMs", "DJ_LatEcrMs", "DJ_File", "Jeu_EcritureMBs", "Jeu_LectureMBs", "DisqueJeu_ActifPct", "DisqueJeu_LatenceMs", "Jeu_VRAM_MB", "Jeu_VRAMPartagee_MB", "GPU_VRAMPartagee_MB", "Secteur", "RAM_EngageeMB", "Jeu_ThreadsActifs",
            "DPC_MaxUs", "DPC_Pilote", "DPC_TotalMs", "DPC_PiloteCharge", "DPC_PiloteChargeMs", "DPC_CoeurPct",
            "Marqueur", "Facteurs", "Limite", "Cout_ms" };

        public DateTime Horodatage;
        public double T;
        public string AutreProc = "", AutresProc = "", GPU_PState = "", Limite = "", DPC_Pilote = "", DPC_PiloteCharge = "";
        public List<string> Facteurs = new List<string>();
        public bool Marqueur;
        readonly Dictionary<string, double?> _v = new Dictionary<string, double?>();

        public double? this[string k]
        {
            get { return _v.TryGetValue(k, out var v) ? v : null; }
            set { _v[k] = value; }
        }

        public double? GpuUtil => this["GPU_Util"] ?? this["GPU_UtilWin"];

        public string LigneCsv()
        {
            var inv = CultureInfo.InvariantCulture;
            var p = new List<string>();
            foreach (var c in Colonnes)
            {
                switch (c)
                {
                    case "Horodatage": p.Add(Horodatage.ToString("yyyy-MM-dd HH:mm:ss.fff", inv)); break;
                    case "T": p.Add(T.ToString("0.###", inv)); break;
                    case "AutreProc": p.Add(Nettoyer(AutreProc)); break;
                    case "AutresProc": p.Add(Nettoyer(AutresProc)); break;
                    case "GPU_PState": p.Add(Nettoyer(GPU_PState)); break;
                    case "DPC_Pilote": p.Add(Nettoyer(DPC_Pilote)); break;
                    case "DPC_PiloteCharge": p.Add(Nettoyer(DPC_PiloteCharge)); break;
                    case "Facteurs": p.Add(string.Join("|", Facteurs)); break;
                    case "Limite": p.Add(Limite); break;
                    case "Marqueur": p.Add(Marqueur ? "1" : "0"); break;
                    default: var v = this[c]; p.Add(v.HasValue ? v.Value.ToString("0.##", inv) : ""); break;
                }
            }
            return string.Join(";", p);
        }

        static string Nettoyer(string s) => (s ?? "").Replace(";", " ").Replace("\r", " ").Replace("\n", " ");

        public static Echantillon DepuisCsv(string[] entete, string[] v)
        {
            var e = new Echantillon();
            for (int i = 0; i < entete.Length && i < v.Length; i++)
            {
                string c = entete[i];
                switch (c)
                {
                    case "Horodatage": DateTime.TryParseExact(v[i], "yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture, DateTimeStyles.None, out e.Horodatage); break;
                    case "T": e.T = Outils.Num(v[i]) ?? 0; break;
                    case "AutreProc": e.AutreProc = v[i]; break;
                    case "AutresProc": e.AutresProc = v[i]; break;
                    case "GPU_PState": e.GPU_PState = v[i]; break;
                    case "DPC_Pilote": e.DPC_Pilote = v[i]; break;
                    case "DPC_PiloteCharge": e.DPC_PiloteCharge = v[i]; break;
                    case "Facteurs": break;
                    case "Limite": break;
                    case "Marqueur": e.Marqueur = v[i].Trim() == "1"; break;
                    default: e[c] = Outils.Num(v[i]); break;
                }
            }
            return e;
        }
    }

    static class Outils
    {
        public static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // Programmes lancés par le logiciel (PresentMon, nvidia-smi…) : placés dans un groupe Windows (job) que Windows ferme
        // avec le logiciel, même s'il plante ou est arrêté de force. Aucun ne reste ouvert après lui.
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObjectW(IntPtr attributs, string nom);
        [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job, int classe, IntPtr info, uint taille);
        [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr processus);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "ControlTraceW")] static extern uint ControlTrace(ulong h, string nom, IntPtr props, uint code);
        static IntPtr _groupe = IntPtr.Zero;
        static readonly object _verrouGroupe = new object();

        public static void Rattacher(Process p)
        {
            try
            {
                lock (_verrouGroupe)
                {
                    if (_groupe == IntPtr.Zero)
                    {
                        var g = CreateJobObjectW(IntPtr.Zero, null);
                        if (g == IntPtr.Zero) return;
                        IntPtr info = Marshal.AllocHGlobal(144);   // JOBOBJECT_EXTENDED_LIMIT_INFORMATION (64 bits)
                        try
                        {
                            for (int i = 0; i < 144; i++) Marshal.WriteByte(info, i, 0);
                            Marshal.WriteInt32(info, 16, 0x2000);   // LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
                            if (!SetInformationJobObject(g, 9, info, 144)) return;
                        }
                        finally { Marshal.FreeHGlobal(info); }
                        _groupe = g;   // gardé ouvert jusqu'à la fin du logiciel
                    }
                }
                AssignProcessToJobObject(_groupe, p.Handle);
            }
            catch { }
        }

        // Traces ETW du logiciel restées ouvertes (logiciel arrêté de force) : fermées au démarrage et à la sortie
        public static void ArreterTraces()
        {
            foreach (var nom in new[] { "DetecteurLagsPMC", "DetecteurLagsDPC", "DetecteurLags" })
            {
                IntPtr p = Marshal.AllocHGlobal(120 + 2048);
                try
                {
                    for (int i = 0; i < 120 + 2048; i++) Marshal.WriteByte(p, i, 0);
                    Marshal.WriteInt32(p, 0, 120 + 2048);
                    Marshal.WriteInt32(p, 116, 120);
                    ControlTrace(0, nom, p, 1);   // EVENT_TRACE_CONTROL_STOP ; sans effet si la trace n'existe pas
                }
                catch { }
                finally { Marshal.FreeHGlobal(p); }
            }
        }

        // Affichage : chiffres à la française quel que soit le Windows (11,5 TFLOPS ; 9 000 MHz). Les fichiers de données restent en Inv.
        public static readonly CultureInfo Fr = CreerFr();
        static CultureInfo CreerFr()
        {
            var c = (CultureInfo)CultureInfo.InvariantCulture.Clone();
            c.NumberFormat.NumberDecimalSeparator = ","; c.NumberFormat.NumberGroupSeparator = "\u00A0";
            c.NumberFormat.PercentDecimalSeparator = ","; c.NumberFormat.PercentGroupSeparator = "\u00A0";
            return c;
        }
        static readonly Regex DateRe = new Regex(@"^(\d+)-(\d+)-(\d+) (\d+):(\d+):(\d+)\.(\d+)", RegexOptions.Compiled);

        public static double? Num(string s)
        {
            if (s == null) return null;
            s = s.Trim();
            if (s.Length == 0 || s.Contains("N/A") || s == "NA" || s.StartsWith("Not") || s.StartsWith("Unknown")) return null;
            return double.TryParse(s, NumberStyles.Float, Inv, out double r) ? r : (double?)null;
        }

        public static DateTime? DatePresentMon(string s)
        {
            var m = DateRe.Match(s.Trim());
            if (!m.Success) return null;
            try
            {
                var d = new DateTime(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value),
                                     int.Parse(m.Groups[4].Value), int.Parse(m.Groups[5].Value), int.Parse(m.Groups[6].Value));
                double frac = double.Parse("0." + m.Groups[7].Value, Inv);
                return d.AddTicks((long)(frac * TimeSpan.TicksPerSecond));
            }
            catch { return null; }
        }

        public static string F(double? v, int d = 0) => v.HasValue ? v.Value.ToString("F" + d, Fr) : "?";

        static string _donnees;
        // Dossier des sessions et du journal d'erreurs : à côté de l'exe s'il est inscriptible, sinon Documents\DetecteurLags
        public static string DossierDonnees
        {
            get
            {
                if (_donnees != null) return _donnees;
                string exe = AppDomain.CurrentDomain.BaseDirectory;
                try
                {
                    string test = Path.Combine(exe, ".test_ecriture_" + Guid.NewGuid().ToString("N"));
                    File.WriteAllText(test, "");
                    File.Delete(test);
                    _donnees = exe;
                }
                catch
                {
                    _donnees = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "DetecteurLags");
                    try { Directory.CreateDirectory(_donnees); } catch { }
                }
                return _donnees;
            }
        }

        public static bool EstAdmin()
        {
            try { return new System.Security.Principal.WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent()).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator); }
            catch { return false; }
        }
    }
}
