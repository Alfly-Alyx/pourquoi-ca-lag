using System;
using System.Collections.Generic;
using System.Linq;

namespace DetecteurLags
{
    // Une ligne du tableau « Configuration nécessaire » : valeur de ce PC, besoin pour les FPS de la partie, besoin pour un objectif de FPS
    sealed class LigneSpec
    {
        public string Nom, CePc, Partie, Cible;
        public bool? PartieOk, CibleOk;   // ce PC suffit-il ? (null : non comparable)
        public string Source;             // configuration cumulée : jeu qui exige cette valeur
    }

    sealed class Specs
    {
        public double? Fps;          // FPS moyens de la partie
        public int FpsCible;         // 0 : pas de deuxième colonne
        public List<LigneSpec> Lignes = new List<LigneSpec>();
        public List<string> Precisions = new List<string>();
        // Même besoin exprimé pour d'autres générations (ordre de grandeur) : libellé, valeur, vrai pour la génération de ce PC
        public List<LigneEquiv> EquivCpu = new List<LigneEquiv>(), EquivGpu = new List<LigneEquiv>();
        public bool CpuPortable, GpuPortable;   // type détecté sur ce PC : réglage par défaut du choix Bureau / Portable
        public BesoinPartie Besoin;   // valeurs brutes de la partie, gardées dans besoin.txt pour la configuration cumulée
        public string Etiquette, Titre;   // null : « Configuration nécessaire pour ce jeu » / « Pour jouer comme cette partie »
        public string ColonneBesoin;      // null : « Nécessaire »
    }

    static partial class Analyse
    {
        static readonly double[] PaliersCoeurs = { 2, 4, 6, 8, 10, 12, 14, 16, 20, 24, 32 };
        static readonly double[] PaliersRamGo = { 8, 16, 32, 64, 128 };
        static readonly double[] PaliersVramGo = { 4, 6, 8, 10, 12, 16, 20, 24, 32, 48 };
        const double WindowsGo = 4;          // Windows 10/11 et ses services, ordre de grandeur
        const double OccupationCpuMax = 0.8;  // part des cœurs que le jeu peut occuper en gardant de la marge
        const double ThreadMaxPct = 90;       // le thread le plus chargé du jeu doit rester sous 90 % d'un cœur

        // Vitesse par GHz de chaque génération de processeur : score PassMark mono-thread / fréquence turbo max,
        // médiane de modèles de bureau (cpubenchmark.net, décembre 2026). Ordre de grandeur : le jeu n'est pas le test PassMark.
        static readonly string[] GensCpu = { "Intel 6e à 8e gén.", "Intel 9e gén.", "Intel 10e gén.", "Intel 11e gén.", "Intel 12e gén.", "Intel 13e gén.",
                                             "Intel 14e gén.", "Intel Core Ultra 200", "AMD Ryzen 1000 / 2000", "AMD Ryzen 3000", "AMD Ryzen 5000",
                                             "AMD Ryzen 7000", "AMD Ryzen 9000" };
        static readonly double[] ParGhzCpu = { 577, 583, 586, 673, 797, 801, 795, 896, 549, 606, 727, 762, 845 };
        // Générations antérieures à 2019 (Intel 6e à 8e gén., Ryzen 1000 / 2000) : affichées seulement si c'est celle de ce PC
        static readonly int[] GensCpuAnciennes = { 0, 8 };
        // Travail par TFLOPS de chaque génération de GPU : score 3DMark Time Spy graphique / TFLOPS FP32 de la fiche,
        // médiane des cartes de bureau de la génération (classement ComputerBase, août 2025).
        static readonly string[] GensGpu = { "GeForce GTX 10", "GeForce GTX 16 / RTX 20", "GeForce RTX 30", "GeForce RTX 40", "GeForce RTX 50",
                                             "Radeon RX 5000", "Radeon RX 6000", "Radeon RX 7000", "Radeon RX 9000", "Intel Arc A", "Intel Arc B",
                                             "GeForce GTX 900", "Radeon RX 400 / 500", "Radeon RX Vega" };
        static readonly double[] ParTfGpu = { 844, 1142, 641, 569, 658, 989, 908, 497, 640, 782, 1083, 878, 715, 602 };
        const int GensGpuAffichees = 11;   // les 3 dernières ne s'affichent que si c'est celle de ce PC

        static int GenCpu(string n)
        {
            if (string.IsNullOrEmpty(n)) return -1;
            string u = n.ToUpperInvariant();
            var m = System.Text.RegularExpressions.Regex.Match(u, @"CORE\s*\(?TM\)?\s*ULTRA\s*\d\s+(\d)\d\d");
            if (m.Success) return m.Groups[1].Value == "1" ? 6 : 7;   // Core Ultra 100 (Meteor Lake) ≈ 14e gén. ; 200 et suivants
            m = System.Text.RegularExpressions.Regex.Match(u, @"I[3579]-(\d{4,5})");
            if (m.Success)
            {
                string d = m.Groups[1].Value; int g = d.Length == 5 ? int.Parse(d.Substring(0, 2)) : int.Parse(d.Substring(0, 1));
                return g >= 6 && g <= 8 ? 0 : g >= 9 && g <= 14 ? g - 8 : -1;
            }
            if (System.Text.RegularExpressions.Regex.IsMatch(u, @"INTEL.*CORE\s*\(?TM\)?\s*[3579]\s+\d{3}")) return 6;   // Core 5 / 7 série 1-2 (Raptor Lake)
            if (u.Contains("RYZEN AI")) return 12;
            m = System.Text.RegularExpressions.Regex.Match(u, @"RYZEN\s+\d\s+(?:PRO\s+)?(\d)\d(\d)\d\s*([A-Z0-9]*)");
            if (!m.Success) return -1;
            int serie = m.Groups[1].Value[0] - '0', archi = m.Groups[2].Value[0] - '0';
            string suf = m.Groups[3].Value; bool mobile = suf.StartsWith("U") || suf.StartsWith("H");
            switch (serie)
            {
                case 1: case 2: return 8;
                case 3: return mobile || suf.StartsWith("G") ? 8 : 9;
                case 4: return 9;
                case 5: case 6: return 10;
                case 7: return mobile ? (archi == 2 ? 9 : archi == 3 ? 10 : 11) : 11;
                case 8: return 11;
                case 9: return 12;
                default: return -1;
            }
        }

        static int GenGpu(string n)
        {
            if (string.IsNullOrEmpty(n)) return -1;
            string u = n.ToUpperInvariant();
            if (u.Contains("ARC A")) return 9;
            if (u.Contains("ARC B")) return 10;
            var m = System.Text.RegularExpressions.Regex.Match(u, @"(?:GTX|RTX)\s*(\d{3,4})(?!\d)");
            if (m.Success)
            {
                int v = int.Parse(m.Groups[1].Value);
                return v >= 5000 && v < 6000 ? 4 : v >= 4000 && v < 5000 ? 3 : v >= 3000 && v < 4000 ? 2 : v >= 2000 && v < 3000 ? 1
                     : v >= 1600 && v < 1700 ? 1 : v >= 1000 && v < 1100 ? 0 : v >= 900 && v < 1000 ? 11 : -1;
            }
            if (u.Contains("VEGA") || u.Contains("RADEON VII")) return 13;
            m = System.Text.RegularExpressions.Regex.Match(u, @"RX\s*(\d{3,4})(?!\d)");
            if (m.Success)
            {
                string d = m.Groups[1].Value;
                if (d.Length == 3) return d[0] == '4' || d[0] == '5' ? 12 : -1;
                return d[0] == '5' ? 5 : d[0] == '6' ? 6 : d[0] == '7' ? 7 : d[0] == '9' ? 8 : -1;
            }
            return -1;
        }

        static double P95(IEnumerable<double?> v) { var l = v.Where(x => x.HasValue).Select(x => x.Value).ToList(); return l.Count == 0 ? double.NaN : Quantile(l, 0.95); }

        // Configuration nécessaire pour ce jeu, avec les réglages de la partie : mesurée sur ce PC, valable à génération égale
        public static Specs CalculerSpecs(Session s, List<Echantillon> echs, bool chargementsJeu)
        {
            var sp = new Specs();
            var m = s.Mat;
            var bp = sp.Besoin = new BesoinPartie { Jeu = s.Jeu, Dossier = s.Dossier, Date = s.Debut };
            int nT = (int)(Materiel.GetNb(m, "CPU_Threads") ?? 0), nC = (int)(Materiel.GetNb(m, "CPU_Coeurs") ?? 0);
            string cpuNom = Materiel.Get(m, "CPU_Nom"), gpuNom = Materiel.Get(m, "NV_name") ?? Materiel.Get(m, "GPU_Liste");
            var fr = s.Frames.Where(f => f.Ft > 0).ToList();
            if (fr.Count >= 100) sp.Fps = 1000.0 * fr.Count / fr.Sum(f => f.Ft);
            bp.Fps = sp.Fps; bp.CpuNom = cpuNom; bp.GpuNom = gpuNom; bp.NbCoeurs = nC; bp.NbThreads = nT;
            // Une seule colonne : les FPS de la partie. (Extrapoler à d'autres FPS n'est pas fiable pour le processeur quand le GPU limite.)
            sp.FpsCible = 0;
            double k = sp.FpsCible > 0 ? sp.FpsCible / sp.Fps.Value : 1;
            Func<double, string> ghz = mhz => (mhz / 1000).ToString("0.0", IC) + " GHz";

            // ---- Processeur : nombre de cœurs (travail du jeu en « cœurs pleins » à la fréquence mesurée)
            double fCoeur = Moy(echs.Select(e => e["CPU_MHzMaxCoeur"] ?? e["CPU_MHz"])) ?? 0;
            bp.MhzCoeur = fCoeur;
            double jeu = P95(echs.Select(e => e["Jeu_CPU"]));
            double autres = nT > 0 ? Quantile(echs.Where(e => e["CPU_Total"].HasValue && e["Jeu_CPU"].HasValue).Select(e => Math.Max(0, e["CPU_Total"].Value - e["Jeu_CPU"].Value)).DefaultIfEmpty(0).ToList(), 0.5) : 0;
            double actifs = P95(echs.Select(e => e["Jeu_ThreadsActifs"]));
            bool smt = nT > nC && nC > 0;
            string unite = smt ? "threads" : "cœurs";
            double? cJeuPc = null; double actifsMin = double.IsNaN(actifs) ? 0 : Math.Ceiling(actifs) + 1; bool? coeursOkPc = null;
            if (nT > 0 && !double.IsNaN(jeu))
            {
                double cJeu = jeu * nT / 100, cAutres = 0;
                cJeuPc = cJeu;
                Func<double, double> besoin = f => Math.Max(Palier((cJeu * f + cAutres) / OccupationCpuMax, PaliersCoeurs), double.IsNaN(actifs) ? 0 : Math.Ceiling(actifs) + 1);
                double b1 = besoin(1), b2 = besoin(k);
                coeursOkPc = nT >= b1;
                bp.Coeurs = b1; bp.CJeu = cJeu; bp.ActifsMin = actifsMin;
                sp.Lignes.Add(new LigneSpec
                {
                    Nom = "Processeur : " + unite, CePc = smt ? $"{nC} cœurs / {nT} threads" : $"{nC} cœurs",
                    Partie = $"≥ {b1:0} {unite}", PartieOk = nT >= b1,
                    Cible = sp.FpsCible > 0 ? $"≥ {b2:0} {unite}" : null, CibleOk = sp.FpsCible > 0 ? nT >= b2 : (bool?)null
                });
                sp.Precisions.Add($"{(smt ? "Threads" : "Cœurs")} : 9 secondes sur 10, le jeu occupait au plus l'équivalent de {cJeu.ToString("0.0", IC)} {(smt ? "threads" : "cœurs")} pleins à {ghz(fCoeur)} ; il en faut assez pour qu'ils restent occupés à {OccupationCpuMax * 100:0} % au plus.");
            }

            // ---- Processeur : vitesse d'un cœur (thread le plus chargé du jeu sous 90 % d'un cœur)
            double? besoinMhz = null, besoinTf = null, besoinVramGo = null, tfPc = null; bool? vitesseOkPc = null, tfOkPc = null;
            double fil = P95(echs.Select(e => e["Jeu_ThreadMax"]));
            bool gpuLimite = Pct(echs.Count(e => e.Limite == "GPU"), echs.Count) >= 50;
            if (fCoeur > 0 && !double.IsNaN(fil))
            {
                double f1 = Math.Ceiling(fCoeur * fil / ThreadMaxPct / 100) * 100, f2 = Math.Ceiling(fCoeur * fil * k / ThreadMaxPct / 100) * 100;
                besoinMhz = fCoeur * fil / ThreadMaxPct;
                bp.Mhz = besoinMhz;
                vitesseOkPc = fCoeur >= f1 - 50;
                sp.Lignes.Add(new LigneSpec
                {
                    Nom = "Processeur : vitesse d'un cœur", CePc = ghz(fCoeur),
                    Partie = "≥ " + ghz(f1), PartieOk = fCoeur >= f1 - 50,
                    Cible = sp.FpsCible > 0 ? "≥ " + ghz(f2) : null, CibleOk = sp.FpsCible > 0 ? fCoeur >= f2 - 50 : (bool?)null
                });
                string p = $"Vitesse d'un cœur : 9 secondes sur 10, le thread le plus chargé du jeu prenait au plus {fil:0} % d'un cœur à {ghz(fCoeur)} ; il doit rester sous {ThreadMaxPct:0} %";
                p += gpuLimite ? " (le GPU limitait les FPS : ce thread attendait peut-être le GPU une partie du temps, le besoin réel peut être plus bas)." : ".";
                if (!gpuLimite && fil > ThreadMaxPct && sp.Fps.HasValue)
                    p += $" Ce PC tient ces {sp.Fps.Value.ToString("0", IC)} FPS, mais sans marge : ce thread est presque plein, c'est lui qui limite les FPS.";
                sp.Precisions.Add(p);
            }

            // ---- RAM (le jeu + Windows)
            double ramTot = Materiel.GetNb(m, "RAM_TotalMo") ?? 0;
            if (ramTot > 0) bp.RamPcGo = ramTot / 1024;
            double? ramJeu = Max(echs.Select(e => e["Jeu_RAM_MB"]));
            if (ramJeu.HasValue)
            {
                double b = Palier(ramJeu.Value / 1024 + WindowsGo, PaliersRamGo);
                bp.RamGo = b;
                double? dispoMin = Min(echs.Select(e => e["RAM_DispoMB"]));
                sp.Lignes.Add(new LigneSpec
                {
                    Nom = "Mémoire vive (RAM)", CePc = ramTot > 0 ? Go(ramTot) : "?",
                    Partie = $"≥ {b:0} Go", PartieOk = ramTot > 0 ? ramTot / 1024 >= b - 0.5 : (bool?)null,
                    Cible = sp.FpsCible > 0 ? $"≥ {b:0} Go" : null, CibleOk = sp.FpsCible > 0 && ramTot > 0 ? ramTot / 1024 >= b - 0.5 : (bool?)null
                });
                sp.Precisions.Add($"RAM : le jeu a utilisé jusqu'à {Go(ramJeu.Value)}, plus environ {WindowsGo:0} Go pour Windows"
                    + (dispoMin.HasValue && ramTot > 0 ? $" (tout le PC : {Go(ramTot - dispoMin.Value)} avec les autres programmes ouverts)." : "."));
            }

            // ---- VRAM (dédiée + débordement en RAM au-dessus de l'usage habituel)
            double? vramTot = Materiel.GetNb(m, "NV_memory.total");
            bp.VramPcGo = vramTot / 1024;
            var parts = echs.Where(e => e["Jeu_VRAMPartagee_MB"].HasValue).Select(e => e["Jeu_VRAMPartagee_MB"].Value).ToList();
            double basePart = parts.Count >= 5 ? Quantile(new List<double>(parts), 0.1) : 0;
            double? besoinV = null;
            foreach (var e in echs)
            {
                double? d = e["Jeu_VRAM_MB"] ?? (e["GPU_VRAM_Pct"].HasValue && vramTot.HasValue ? e["GPU_VRAM_Pct"] * vramTot / 100 : null);
                if (!d.HasValue) continue;
                double x = e["Jeu_VRAM_MB"].HasValue ? Math.Max(0, (e["Jeu_VRAMPartagee_MB"] ?? basePart) - basePart) : 0;
                if (besoinV == null || d.Value + x > besoinV) besoinV = d.Value + x;
            }
            if (besoinV.HasValue)
            {
                double b = Palier(besoinV.Value * 1.15 / 1024, PaliersVramGo);
                besoinVramGo = b; bp.VramGo = b;
                sp.Lignes.Add(new LigneSpec
                {
                    Nom = "Mémoire vidéo (VRAM)", CePc = vramTot.HasValue ? Go(vramTot.Value) : "?",
                    Partie = $"≥ {b:0} Go", PartieOk = vramTot.HasValue ? vramTot / 1024 >= b - 0.5 : (bool?)null,
                    Cible = sp.FpsCible > 0 ? $"≥ {b:0} Go" : null, CibleOk = sp.FpsCible > 0 && vramTot.HasValue ? vramTot / 1024 >= b - 0.5 : (bool?)null
                });
                double? vramPc = Max(echs.Select(e => e["GPU_VRAM_Pct"].HasValue && vramTot.HasValue ? e["GPU_VRAM_Pct"] * vramTot / 100 : null));
                string toutPc = vramPc.HasValue && vramPc.Value > besoinV.Value + 512 ? $" (tout le PC : {Go(vramPc.Value)} avec les autres programmes ouverts)" : "";
                sp.Precisions.Add($"VRAM : le jeu en a demandé jusqu'à {Go(besoinV.Value)}, débordement en RAM compris{toutPc} ; plus 15 % de marge (un jeu en occupe parfois plus quand la carte en a beaucoup).");
            }

            // ---- GPU : puissance de calcul réellement tenue en jeu (fréquence mesurée) × part du temps où il travaillait
            string nomGpu = gpuNom ?? "";
            double? mhzMaxGpu = Materiel.GetNb(m, "NV_clocks.max.gr");
            double? tfFiche = TflopsGpu(nomGpu, mhzMaxGpu);
            double? mhzGpu = Moy(echs.Where(e => (e["GPU_Util"] ?? 0) >= 50).Select(e => e["GPU_MHz"]));
            double? util = Moy(echs.Select(e => e["GPU_Util"] ?? e["Jeu_GPU"]));
            if (tfFiche.HasValue && util.HasValue)
            {
                bool portable = nomGpu.ToUpperInvariant().Contains("LAPTOP");
                double tfTenu = portable && mhzGpu.HasValue && mhzMaxGpu > 0 ? tfFiche.Value * mhzGpu.Value / mhzMaxGpu.Value : tfFiche.Value;
                double t1 = tfTenu * Math.Min(100, util.Value) / 100, t2 = t1 * k;
                besoinTf = t1; tfPc = tfTenu; tfOkPc = tfTenu >= t1 * 0.98;
                bp.Tf = t1; bp.TfPc = tfTenu;
                Func<double, string> tf = v => "≥ " + (v < 10 ? v.ToString("0.0", IC) : v.ToString("0", IC)) + " TFLOPS";
                sp.Lignes.Add(new LigneSpec
                {
                    Nom = "GPU : puissance de calcul", CePc = (tfTenu < 10 ? tfTenu.ToString("0.0", IC) : tfTenu.ToString("0", IC)) + " TFLOPS",
                    Partie = tf(t1), PartieOk = tfTenu >= t1 * 0.98,
                    Cible = sp.FpsCible > 0 ? tf(t2) : null, CibleOk = sp.FpsCible > 0 ? tfTenu >= t2 * 0.98 : (bool?)null
                });
                sp.Precisions.Add("GPU : TFLOPS FP32 (1 TFLOPS = 1 000 GFLOPS)"
                    + (portable && mhzGpu.HasValue ? $" à la fréquence tenue en jeu, {Mil(mhzGpu.Value)} MHz (à sa fréquence maximale de {Mil(mhzMaxGpu.Value)} MHz : {tfFiche.Value.ToString("0.0", IC)} TFLOPS)" : " de la fiche")
                    + $", multipliés par la part du temps où il travaillait ({util:0} %).");
            }

            // ---- Stockage : lectures réellement faites sur le disque du jeu (le compteur du jeu compte aussi le cache de Windows)
            double? lect = Max(echs.Select(e => e["Jeu_LectureMBs"]));
            if (lect.HasValue && lect >= 1)
            {
                var avecDisque = echs.Where(e => e["Jeu_LectureMBs"].HasValue && e["DJ_LectMBs"].HasValue).ToList();
                double? physique = avecDisque.Count > 0 ? avecDisque.Max(e => Math.Min(e["Jeu_LectureMBs"].Value, e["DJ_LectMBs"].Value)) : (double?)null;
                double? iops = Max(echs.Where(e => (e["Jeu_LectureMBs"] ?? 0) >= 1).Select(e => e["DJ_LectIOPS"]));
                double mo = Math.Max(10, Math.Ceiling((physique ?? lect.Value) / 10) * 10);
                double io = iops.HasValue ? Math.Ceiling(iops.Value / 100) * 100 : 0;
                bool ssd = (physique ?? lect.Value) > 200 || (iops ?? 0) > 200;
                string type = Materiel.Get(m, "Disque_Type");
                if (type != "HDD" && type != "SSD") type = null;
                bp.LectureMos = mo; bp.Iops = io > 0 ? io : (double?)null; bp.Ssd = ssd; bp.DisqueType = type;
                string besoin = $"≥ {Mil(mo)} Mo/s" + (io > 0 ? $" · {Mil(io)} IOPS" : "");
                sp.Lignes.Add(new LigneSpec
                {
                    Nom = "Stockage : lecture", CePc = type ?? "?", Partie = besoin,
                    PartieOk = type == "HDD" ? !ssd : type == "SSD" ? true : (bool?)null,
                    Cible = sp.FpsCible > 0 ? besoin : null
                });
                string ps = physique.HasValue
                    ? $"Stockage : pour le jeu, son disque a lu jusqu'à {Mil(physique.Value)} Mo/s" + (iops.HasValue ? $" et fait jusqu'à {Mil(iops.Value)} lectures par seconde (IOPS, tout le disque)" : "")
                      + (lect.Value > physique.Value + 20 ? $" ; le jeu a lu jusqu'à {Mil(lect.Value)} Mo/s en tout, le reste ne venait pas de ce disque (cache de Windows en RAM ou autre disque)" : "")
                    : $"Stockage : le jeu a lu jusqu'à {Mil(lect.Value)} Mo/s (lectures depuis le cache de Windows comprises)";
                ps += ssd ? " ; un disque dur fait environ 100 à 200 Mo/s et 100 à 200 IOPS : il faut un SSD." : " ; un disque dur peut suffire.";
                sp.Precisions.Add(ps);
            }

            // ---- Même besoin dans d'autres générations : GHz et TFLOPS convertis avec la vitesse par GHz / par TFLOPS de chaque génération
            int gc = GenCpu(cpuNom), gg = GenGpu(gpuNom);
            sp.CpuPortable = CpuEstPortable(cpuNom); sp.GpuPortable = GpuEstPortable(gpuNom);
            if (gc >= 0 && besoinMhz.HasValue)
                RemplirEquivCpu(sp, cpuNom, gc, fCoeur, nC, nT, besoinMhz.Value * ParGhzCpu[gc], cJeuPc.HasValue ? cJeuPc.Value * ParGhzCpu[gc] * fCoeur : (double?)null, actifsMin, vitesseOkPc, coeursOkPc);
            if (gg >= 0 && besoinTf.HasValue)
                RemplirEquivGpu(sp, gpuNom, gg, besoinTf.Value * ParTfGpu[gg], tfPc, vramTot.HasValue ? vramTot.Value / 1024 : (double?)null, tfOkPc, besoinVramGo);
            sp.Precisions.Insert(0, "Mêmes réglages et même résolution que cette partie. GHz et TFLOPS mesurés sur ce PC"
                + (cpuNom != null || gpuNom != null ? " (" + string.Join(" et ", new[] { NomCourt(cpuNom), NomCourt(gpuNom) }.Where(x => x != null)) + ")" : "")
                + (sp.EquivCpu.Count > 0 || sp.EquivGpu.Count > 0 ? " ; pour une autre génération, voir « Même besoin, autres générations »." : " : d'une génération à l'autre, ils ne se comparent pas directement."));
            if (sp.EquivCpu.Count > 0 || sp.EquivGpu.Count > 0)
            {
                sp.Precisions.Add("Autres générations : ordre de grandeur, à environ 20 % près, calculé avec le score PassMark mono-thread par GHz de fréquence turbo max (processeurs) et le score 3DMark Time Spy graphique par TFLOPS FP32 de la fiche (GPU), médiane des modèles de bureau de chaque génération.");
                if (sp.EquivCpu.Count > 0) sp.Precisions.Add("Cœurs : sur les Intel 12e gén. et plus récents, ne compter que les cœurs performants (P-cores).");
            }
            sp.Precisions.Add("Non comptés : les autres programmes ouverts pendant la partie"
                + (chargementsJeu ? ", et les à-coups de chargement du jeu (aucune configuration raisonnable ne les supprime)." : "."));
            return sp;
        }

        // Processeur : besoin de vitesse d'un cœur en points PassMark mono-thread (par GHz × MHz) ; travail : cœurs pleins × points d'un cœur.
        // gc : génération de ce PC, dont la ligne « ce PC » prend les valeurs mesurées.
        static void RemplirEquivCpu(Specs sp, string cpuNom, int gc, double fCoeur, int nC, int nT, double points, double? travail, double actifsMin, bool? vitesseOkPc, bool? coeursOkPc)
        {
            string clePc = CleCpuPc(cpuNom);
            bool smt = nT > nC && nC > 0;
            Func<double, string> ghz = v => (v / 1000).ToString("0.0", IC) + " GHz";
            for (int i = 0; i < GensCpu.Length; i++)
            {
                if (GensCpuAnciennes.Contains(i) && i != gc) continue;
                double mhz = Math.Ceiling(points / ParGhzCpu[i] / 100) * 100;
                // modèles de bureau ou portables d'une génération ; la ligne « ce PC » prend la place de son modèle, ou se range selon sa fréquence
                Func<ModeleCpu[], List<LigneModele>> liste = modeles =>
                {
                    var l = new List<LigneModele>(); bool pcPlace = false;
                    foreach (var c in modeles)
                    {
                        if (i == gc && clePc != null && ClesModele(c.Nom).Contains(clePc))
                        {
                            var pc = LignePcCpu(cpuNom, ghz(fCoeur), nC, nT, vitesseOkPc, coeursOkPc); pc.Tri = c.Ghz * 1000; l.Add(pc); pcPlace = true; continue;
                        }
                        // cœurs nécessaires pour ce modèle : le travail du jeu (cœurs pleins × points PassMark) ramené à la vitesse d'un de ses cœurs, et au moins un cœur par thread actif du jeu
                        int compte = smt ? c.P * (c.Ht ? 2 : 1) : c.P;
                        bool okC = !travail.HasValue || (compte >= actifsMin && travail.Value / (ParGhzCpu[i] * c.Ghz * 1000) / OccupationCpuMax <= compte);
                        l.Add(new LigneModele { Nom = c.Nom, Val1 = ghz(c.Ghz * 1000), Ok1 = c.Ghz * 1000 >= mhz - 1, Val2 = TexteCoeurs(c), Ok2 = okC, Tri = c.Ghz * 1000 });
                    }
                    if (i == gc && !pcPlace) InsererPc(l, LignePcCpu(cpuNom, ghz(fCoeur), nC, nT, vitesseOkPc, coeursOkPc), fCoeur);
                    return l;
                };
                string cePc = i == gc ? " (ce PC)" : "";
                sp.EquivCpu.Add(new LigneEquiv
                {
                    Gen = GensCpu[i] + cePc, GenPortable = GensCpuPortable[i] + cePc, Besoin = "≥ " + ghz(mhz), CePc = i == gc,
                    Modeles = liste(ModelesCpu[i]), ModelesPortable = ModelesCpuPortable[i].Length > 0 ? liste(ModelesCpuPortable[i]) : new List<LigneModele>()
                });
            }
        }

        // GPU : besoin en points 3DMark Time Spy graphique (par TFLOPS × TFLOPS)
        static void RemplirEquivGpu(Specs sp, string gpuNom, int gg, double points, double? tfPc, double? goPc, bool? tfOkPc, double? besoinVramGo)
        {
            for (int i = 0; i < GensGpu.Length; i++)
            {
                if (i >= GensGpuAffichees && i != gg) continue;
                double v = points / ParTfGpu[i];
                double vAff = v < 10 ? Math.Round(v, 1, MidpointRounding.AwayFromZero) : Math.Round(v, MidpointRounding.AwayFromZero);   // arrondi comme le texte affiché
                Func<double, bool> atteint = tf => Math.Round(tf, 1, MidpointRounding.AwayFromZero) >= vAff - 0.001;
                // cartes de bureau ou portables, rangées par TFLOPS (max) ; la ligne « ce PC » remplace son modèle et se range selon ses TFLOPS mesurés
                Func<ModeleGpu[], List<LigneModele>> liste = modeles =>
                {
                    var l = new List<LigneModele>(); bool pcPlace = false;
                    foreach (var gm in modeles.OrderBy(x => x.Tf).ThenBy(x => x.Go))
                    {
                        if (i == gg && !pcPlace && CleGpuSansType(gm.Nom) == CleGpuSansType(gpuNom) && goPc.HasValue && Math.Abs(goPc.Value - gm.Go) < 0.6) { pcPlace = true; continue; }
                        bool plage = gm.TfMin < gm.Tf - 0.05;
                        l.Add(new LigneModele
                        {
                            Nom = gm.Nom, Val1 = plage ? TexteTfPlage(gm.TfMin, gm.Tf) : TexteTf(gm.Tf), Ok1 = atteint(gm.Tf), Partiel1 = plage && atteint(gm.Tf) && !atteint(gm.TfMin),
                            Val2 = gm.Go + " Go", Ok2 = !besoinVramGo.HasValue || gm.Go >= besoinVramGo.Value - 0.5, Tri = gm.Tf
                        });
                    }
                    if (i == gg) InsererPc(l, LignePcGpu(gpuNom, tfPc, goPc, tfOkPc, besoinVramGo), tfPc ?? 0);
                    return l;
                };
                string cePc = i == gg ? " (ce PC)" : "";
                sp.EquivGpu.Add(new LigneEquiv
                {
                    Gen = GensGpu[i] + cePc, GenPortable = GensGpuPortable[i] + cePc, CePc = i == gg,
                    Besoin = "≥ " + (v < 10 ? v.ToString("0.0", IC) : v.ToString("0", IC)) + " TFLOPS",
                    Modeles = liste(ModelesGpu[i]), ModelesPortable = ModelesGpuPortable[i].Length > 0 ? liste(ModelesGpuPortable[i]) : new List<LigneModele>()
                });
            }
        }

        // « Intel(R) Core(TM) i7-9700 CPU @ 3.00GHz » → « Intel Core i7-9700 » ; « NVIDIA GeForce RTX 3080 Laptop GPU » → « GeForce RTX 3080 Laptop »
        static string NomCourt(string n)
        {
            if (string.IsNullOrEmpty(n)) return null;
            n = n.Replace("(R)", "").Replace("(TM)", "").Replace("(tm)", "");
            int a = n.IndexOf(" CPU @"); if (a < 0) a = n.IndexOf(" @"); if (a > 0) n = n.Substring(0, a);
            n = n.Replace("NVIDIA ", "").Replace(" GPU", "").Replace(" Processor", "");
            return System.Text.RegularExpressions.Regex.Replace(n, @"\s+", " ").Trim();
        }

        // Ligne « ce PC » d'une génération : valeurs mesurées, comme la colonne « Ce PC » du tableau
        static LigneModele LignePcCpu(string nom, string ghzMesure, int nC, int nT, bool? okV, bool? okC) => new LigneModele
        {
            Nom = (NomModelePc(nom) ?? "Ce processeur") + " (ce PC)", CePc = true,
            Val1 = ghzMesure + " en jeu", Ok1 = okV ?? true,
            Val2 = nT > nC && nC > 0 ? $"{nC} cœurs / {nT} t." : $"{nC} cœurs", Ok2 = okC ?? true
        };

        static LigneModele LignePcGpu(string nom, double? tf, double? go, bool? okTf, double? besoinGo) => new LigneModele
        {
            Nom = (NomModelePc(nom) ?? "Ce GPU") + " (ce PC)", CePc = true,
            Val1 = tf.HasValue ? TexteTf(tf.Value) + " en jeu" : "?", Ok1 = okTf ?? true,
            Val2 = go.HasValue ? Math.Round(go.Value).ToString("0", IC) + " Go" : "?", Ok2 = !go.HasValue || !besoinGo.HasValue || go.Value >= besoinGo.Value - 0.5
        };

        public static IEnumerable<string> TexteSpecs(Specs sp)
        {
            if (sp == null || sp.Lignes.Count == 0) yield break;
            string c1 = "Nécessaire" + (sp.Fps.HasValue ? $" ({sp.Fps.Value.ToString("0", IC)} FPS comme cette partie)" : "");
            string c2 = sp.FpsCible > 0 ? $"Pour {sp.FpsCible} FPS" : null;
            int w0 = Math.Max(32, sp.Lignes.Max(l => l.Nom.Length) + 2), w1 = Math.Max(10, sp.Lignes.Max(l => l.CePc.Length) + 2), w2 = Math.Max(c1.Length, sp.Lignes.Max(l => l.Partie.Length)) + 2;
            yield return "".PadRight(w0) + "Ce PC".PadRight(w1) + c1.PadRight(w2) + (c2 ?? "");
            foreach (var l in sp.Lignes)
                yield return l.Nom.PadRight(w0) + l.CePc.PadRight(w1) + l.Partie.PadRight(w2) + (c2 != null ? l.Cible : "");
            if (sp.EquivCpu.Count > 0 || sp.EquivGpu.Count > 0)
            {
                yield return "";
                yield return "Même besoin, autres générations (ordre de grandeur) :";
                int w = 4 + Math.Max(sp.EquivCpu.Select(x => x.Gen.Length).DefaultIfEmpty(0).Max(), sp.EquivGpu.Select(x => x.Gen.Length).DefaultIfEmpty(0).Max()) + 2;
                if (sp.EquivCpu.Count > 0)
                {
                    yield return "  Processeur, vitesse d'un cœur (fréquence turbo max de la fiche) :";
                    foreach (var x in sp.EquivCpu) yield return ("    " + x.Gen).PadRight(w) + x.Besoin;
                }
                if (sp.EquivGpu.Count > 0)
                {
                    yield return "  GPU, puissance de calcul (TFLOPS FP32 de la fiche) :";
                    foreach (var x in sp.EquivGpu) yield return ("    " + x.Gen).PadRight(w) + x.Besoin;
                }
            }
            yield return "";
            foreach (var p in sp.Precisions) yield return "• " + p;
        }
    }
}
