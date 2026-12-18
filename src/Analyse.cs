using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace DetecteurLags
{
    static class Seuils
    {
        public static double GpuSature = 95, ThreadJeuSature = 90, CpuSature = 90, CpuLimitePerf = 90, CpuChuteMHz = 0.75;
        public static double VramPleine = 95, GpuTempMax = 87, DisqueActif = 90, DisqueLatenceMs = 50;
        public static double RamDispoMB = 700, RamDispoPct = 10, PagesEntreeSec = 1500, DpcCoeur = 15, DpcLongUs = 4000, ArrierePlan = 10;
        public static double LectureJeuMBs = 15, VramPartageeJeuMB = 700, GpuMemUtil = 85;
        public static double SaccadeRatio = 2.5, SaccadeMarge = 12, SaccadeMinMs = 20;
    }

    sealed class Session
    {
        public string Dossier, Jeu = "?";
        public int Pid;
        public DateTime Debut;
        public double PresentMonDebutT, DecalageFrames;
        public List<Echantillon> Echantillons = new List<Echantillon>();
        public List<Frame> Frames;
        public bool AvecCpuGpu;
        public Dictionary<string, string> Mat = new Dictionary<string, string>();

        public void EcrireInfo()
        {
            var inv = CultureInfo.InvariantCulture;
            File.WriteAllLines(Path.Combine(Dossier, "session.txt"), new[] {
                "Jeu=" + Jeu, "Pid=" + Pid, "Debut=" + Debut.ToString("yyyy-MM-dd HH:mm:ss.fff", inv),
                "PresentMonDebutT=" + PresentMonDebutT.ToString(inv), "DecalageFrames=" + DecalageFrames.ToString(inv) }.Concat(Mat.Select(kv => "Mat_" + kv.Key + "=" + (kv.Value ?? "").Replace("\r", " ").Replace("\n", " "))), new UTF8Encoding(false));
        }

        public static Session Charger(string dossier)
        {
            var s = new Session { Dossier = dossier };
            string info = Path.Combine(dossier, "session.txt");
            if (File.Exists(info))
                foreach (var l in File.ReadAllLines(info))
                {
                    int i = l.IndexOf('='); if (i < 0) continue;
                    string k = l.Substring(0, i), v = l.Substring(i + 1);
                    if (k == "Jeu") s.Jeu = v;
                    else if (k == "Pid") int.TryParse(v, out s.Pid);
                    else if (k == "Debut") DateTime.TryParseExact(v, "yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture, DateTimeStyles.None, out s.Debut);
                    else if (k == "PresentMonDebutT") s.PresentMonDebutT = Outils.Num(v) ?? 0;
                    else if (k == "DecalageFrames") s.DecalageFrames = Outils.Num(v) ?? 0;
                    else if (k.StartsWith("Mat_")) s.Mat[k.Substring(4)] = v;
                }
            string csv = Path.Combine(dossier, "echantillons.csv");
            if (!File.Exists(csv)) throw new FileNotFoundException("echantillons.csv introuvable dans " + dossier);
            string[] entete = null;
            foreach (var l in File.ReadLines(csv))
            {
                var v = l.TrimStart('﻿').Split(';');
                if (entete == null) { entete = v; continue; }
                if (v.Length < 3) continue;
                var e = Echantillon.DepuisCsv(entete, v);
                s.Echantillons.Add(e);
            }
            if (s.Debut == default(DateTime) && s.Echantillons.Count > 0) s.Debut = s.Echantillons[0].Horodatage.AddSeconds(-s.Echantillons[0].T);
            string fcsv = Path.Combine(dossier, "frames.csv");
            if (File.Exists(fcsv))
            {
                var fmt = new FormatFrames();
                var frames = new List<Frame>();
                foreach (var l in File.ReadLines(fcsv))
                {
                    if (!fmt.EnteteLue) { if (l.Contains(",")) fmt.LireEntete(l); continue; }
                    var f = fmt.LireLigne(l, s.Debut);
                    if (f != null) frames.Add(f);
                }
                // Temps relatif quand la colonne date n'existe pas
                double duree = s.Echantillons.Count > 0 ? s.Echantillons[s.Echantillons.Count - 1].T : 0;
                double echelle = fmt.ModeT == "ms" ? 0.001 : 1.0;
                if (fmt.ModeT == "auto" && frames.Count > 0 && frames[frames.Count - 1].Brut > Math.Max(10, duree * 1.5)) echelle = 0.001;
                double cumul = 0;
                if (fmt.ModeT == "date")
                {
                    // Heure PresentMon décalée (fuseau) : décalage enregistré pendant la partie, sinon recalage sur le démarrage de PresentMon
                    double dec = s.DecalageFrames;
                    if (dec == 0 && frames.Count > 0 && !double.IsNaN(frames[0].T) && Math.Abs(frames[0].T - s.PresentMonDebutT) > 60) dec = s.PresentMonDebutT + 1 - frames[0].T;
                    foreach (var f in frames) if (!double.IsNaN(f.T)) f.T += dec;
                }
                foreach (var f in frames)
                {
                    cumul += f.Ft / 1000.0;
                    if (double.IsNaN(f.T)) f.T = double.IsNaN(f.Brut) ? s.PresentMonDebutT + cumul : s.PresentMonDebutT + f.Brut * echelle;
                }
                s.Frames = frames;
                s.AvecCpuGpu = fmt.AvecCpuGpu;
            }
            return s;
        }
    }

    sealed class Evenement
    {
        public double Debut, Fin, PireMs;
        public int Nb;
        public string Cause = "Inconnu";
        public HashSet<string> Facteurs = new HashSet<string>();
    }

    // Détection des saccades, la même en direct (compteur) et à l'analyse.
    // Saccade : image nettement plus longue que la moyenne glissante (Analyse.EstSaccade). Images à moins de 0,5 s d'écart = un seul événement.
    // Un événement n'est confirmé que 5 s après sa dernière image : si les images de ces 5 s sont aussi lentes que lui,
    // c'est un changement durable de FPS (menu → jeu, nouvelle scène), pas une saccade, et il est écarté.
    sealed class DetecteurSaccades
    {
        public const int ImagesInit = 120;
        public const double Regroupement = 0.5, FenetrePalier = 5.0, RatioPalier = 0.7;
        public readonly List<Evenement> Evenements = new List<Evenement>();
        public event Action<Evenement> Confirme;

        sealed class EnAttente { public Evenement Ev; public readonly List<Frame> Images = new List<Frame>(); public readonly List<double> Apres = new List<double>(); }
        readonly List<EnAttente> _attente = new List<EnAttente>();
        readonly List<Frame> _debut = new List<Frame>();
        double _ema = -1;

        public void Ajouter(Frame f)
        {
            if (_ema < 0)
            {
                _debut.Add(f);
                if (_debut.Count >= ImagesInit) Demarrer();
                return;
            }
            Traiter(f);
        }

        // Fin des images : les événements encore en attente sont conclus avec les images disponibles.
        public void Finir()
        {
            if (_ema < 0 && _debut.Count >= 100) Demarrer();
            foreach (var p in _attente) Conclure(p);
            _attente.Clear();
        }

        void Demarrer()
        {
            var t = _debut.Select(x => x.Ft).OrderBy(x => x).ToList();
            _ema = t[(t.Count - 1) / 2];
            foreach (var x in _debut) Traiter(x);
            _debut.Clear();
        }

        void Traiter(Frame f)
        {
            while (_attente.Count > 0 && f.T - _attente[0].Ev.Fin > FenetrePalier) { Conclure(_attente[0]); _attente.RemoveAt(0); }
            bool sac = Analyse.EstSaccade(f.Ft, _ema);
            f.Saccade = sac;
            var der = _attente.Count > 0 ? _attente[_attente.Count - 1] : null;
            bool prolonge = sac && der != null && f.T - der.Ev.Fin <= Regroupement;
            foreach (var p in _attente) if (!(prolonge && p == der)) p.Apres.Add(f.Ft);
            if (prolonge)
            {
                der.Ev.Fin = f.T; der.Ev.Nb++; der.Images.Add(f); der.Apres.Clear();
                if (f.Ft > der.Ev.PireMs) { der.Ev.PireMs = f.Ft; der.Ev.Cause = Analyse.CauseFrame(f); }
            }
            else if (sac)
            {
                var p = new EnAttente { Ev = new Evenement { Debut = f.T, Fin = f.T, Nb = 1, PireMs = f.Ft, Cause = Analyse.CauseFrame(f) } };
                p.Images.Add(f);
                _attente.Add(p);
            }
            _ema = Analyse.MajMoyenne(_ema, f.Ft, sac);
        }

        void Conclure(EnAttente p)
        {
            if (p.Apres.Count >= 10 && Mediane(p.Apres) >= RatioPalier * Mediane(p.Images.Select(i => i.Ft)))
            {
                foreach (var i in p.Images) i.Saccade = false;   // changement de palier : pas une saccade
                return;
            }
            Evenements.Add(p.Ev);
            Confirme?.Invoke(p.Ev);
        }

        static double Mediane(IEnumerable<double> v) { var l = v.OrderBy(x => x).ToList(); return l[(l.Count - 1) / 2]; }
    }

    sealed class Resultat
    {
        public string Texte;
        public List<string> Conclusion = new List<string>();
        public List<Evenement> Evenements = new List<Evenement>();
        public List<Composant> Composants = new List<Composant>();
        public string Principal = "", QueChanger = "", LimiteFps = "";
        public Dictionary<string, string> Mat = new Dictionary<string, string>();
        public string Jeu = "";
        public double DureeMin;
        public int NbSaccades, NbSignales;
        public Specs Specs;
    }

    static partial class Analyse
    {
        public static readonly string[] Ordre = { "GPU_SATURE", "THREAD_JEU_SATURE", "CPU_SATURE", "CPU_SATURE_AUTRES", "CPU_BRIDE", "GPU_BRIDE", "GPU_LIMITE_PUISSANCE",
            "GPU_CHAUD", "VRAM_PLEINE", "VRAM_DEBORDE", "GPU_BANDE_PASSANTE", "DISQUE", "LECTURE_JEU", "RAM", "DPC", "ARRIERE_PLAN", "BATTERIE" };

        public static readonly Dictionary<string, string> Libelles = new Dictionary<string, string> {
            { "GPU_SATURE", "GPU à 100 %" },
            { "THREAD_JEU_SATURE", "Un thread du jeu sature un cœur CPU" },
            { "CPU_SATURE", "CPU saturé par le jeu (tous cœurs)" },
            { "CPU_SATURE_AUTRES", "CPU saturé par d'autres programmes" },
            { "CPU_BRIDE", "CPU bridé (fréquence réduite)" },
            { "GPU_BRIDE", "GPU bridé (thermique / matériel)" },
            { "GPU_LIMITE_PUISSANCE", "GPU au plafond de puissance" },
            { "GPU_CHAUD", "GPU très chaud" },
            { "VRAM_PLEINE", "VRAM pleine" },
            { "DISQUE", "Disque saturé ou lent" },
            { "RAM", "RAM insuffisante / pagination" },
            { "DPC", "Un pilote bloque un cœur (DPC / interruptions)" },
            { "ARRIERE_PLAN", "Processus en arrière-plan gourmand" },
            { "LECTURE_JEU", "Le jeu lit beaucoup le disque" },
            { "VRAM_DEBORDE", "VRAM débordant en mémoire partagée" },
            { "GPU_BANDE_PASSANTE", "VRAM active plus de 85 % du temps (nvidia-smi)" },
            { "BATTERIE", "PC sur batterie" } };

        public static readonly Dictionary<string, string> Explications = new Dictionary<string, string> {
            { "GPU_SATURE", "Le GPU est le facteur limitant. Il fixe le nombre d'images par seconde." },
            { "THREAD_JEU_SATURE", "Le jeu est limité par la vitesse d'un seul cœur CPU (thread principal ou de rendu)." },
            { "CPU_SATURE", "Le jeu occupe tous les cœurs." },
            { "CPU_SATURE_AUTRES", "D'autres programmes remplissent le processeur : le jeu manque de temps de calcul. Les fermer pendant le jeu." },
            { "CPU_BRIDE", "Le CPU baisse sa fréquence (chaleur ou limite de puissance). Vérifier ventilation/pâte thermique, profil d'alimentation, limites de puissance (PL1/PL2) du BIOS." },
            { "GPU_BRIDE", "Le GPU baisse sa fréquence pour raison thermique ou matérielle. Vérifier le refroidissement et la température GPU." },
            { "GPU_LIMITE_PUISSANCE", "Le GPU atteint sa limite de puissance. Fréquent et normal sur portable sous forte charge ; gênant seulement si la fréquence chute fortement." },
            { "GPU_CHAUD", "Température GPU élevée : risque de bridage thermique." },
            { "VRAM_PLEINE", "La mémoire vidéo est pleine : des textures passent par la RAM, ce qui provoque des saccades." },
            { "DISQUE", "Des données sont chargées et le disque ne suit pas. Installer le jeu sur SSD, vérifier antivirus, indexation, mises à jour en arrière-plan." },
            { "RAM", "La RAM manque : moins de 700 Mo libres, ou Windows relit des pages sur le disque alors que la RAM libre est sous 10 %. Fermer navigateur et applications lourdes." },
            { "DPC", "Un pilote occupe un cœur du processeur (réseau, Wi-Fi, audio, ACPI, stockage...). Voir la carte « Pilotes » du diagnostic : elle nomme le pilote quand il a été mesuré un par un." },
            { "ARRIERE_PLAN", "Un autre programme consomme beaucoup de CPU pendant les lags." },
            { "LECTURE_JEU", "Le jeu charge des données depuis le disque à ces moments (streaming, chargement de zone)." },
            { "VRAM_DEBORDE", "La VRAM est pleine et le jeu place des données en RAM système, beaucoup plus lente via le PCIe." },
            { "GPU_BANDE_PASSANTE", "La mémoire du GPU est lue ou écrite plus de 85 % du temps (mesure nvidia-smi : durée d'activité, pas bande passante consommée)." },
            { "BATTERIE", "Sur batterie, Windows et le BIOS brident CPU et GPU. Brancher le chargeur." } };

        public static List<string> Facteurs(Echantillon s, double mhzMax, double ramTotMo)
        {
            var f = new List<string>();
            double? gpu = s.GpuUtil;
            if (gpu >= Seuils.GpuSature) f.Add("GPU_SATURE");
            if (s["Jeu_ThreadMax"] >= Seuils.ThreadJeuSature) f.Add("THREAD_JEU_SATURE");
            // Processeur plein : par le jeu, ou par d'autres programmes s'ils en prennent plus que le jeu
            bool autresPlein = false;
            if (s["CPU_Total"] >= Seuils.CpuSature)
            {
                var jeu = s["Jeu_CPU"];
                autresPlein = jeu.HasValue && jeu.Value < s["CPU_Total"].Value - jeu.Value;
                f.Add(autresPlein ? "CPU_SATURE_AUTRES" : "CPU_SATURE");
            }
            bool bride = false;
            var lim = s["CPU_LimitePct"]; if (lim > 0 && lim < Seuils.CpuLimitePerf) bride = true;
            var pas = s["Therm_LimitePassivePct"]; if (pas > 0 && pas < 100) bride = true;
            // Fréquence du cœur le plus rapide (la moyenne de tous les cœurs baisse aussi quand des cœurs sont au repos)
            var mhzCoeur = s["CPU_MHzMaxCoeur"] ?? s["CPU_MHz"];
            if (mhzMax > 0 && mhzCoeur.HasValue && s["CPU_CoeurMax"] >= 50 && mhzCoeur < mhzMax * Seuils.CpuChuteMHz) bride = true;
            if (bride) f.Add("CPU_BRIDE");
            var rs = s["GPU_Raisons"];
            if (rs.HasValue)
            {
                ulong r = (ulong)rs.Value;
                if ((r & 0xE8) != 0) f.Add("GPU_BRIDE");          // HW slowdown, thermique SW/HW, power brake
                else if ((r & 0x4) != 0) f.Add("GPU_LIMITE_PUISSANCE");
            }
            if (s["GPU_TempC"] >= Seuils.GpuTempMax) f.Add("GPU_CHAUD");
            if (s["GPU_VRAM_Pct"] >= Seuils.VramPleine) f.Add("VRAM_PLEINE");
            if (s["GPU_VRAM_Pct"] >= 90 && s["Jeu_VRAMPartagee_MB"] >= Seuils.VramPartageeJeuMB) f.Add("VRAM_DEBORDE");
            if (s["GPU_MemUtil"] >= Seuils.GpuMemUtil) f.Add("GPU_BANDE_PASSANTE");
            if (s["Disque_ActifPct"] >= Seuils.DisqueActif || s["Disque_LatenceMs"] >= Seuils.DisqueLatenceMs ||
                s["DisqueJeu_ActifPct"] >= Seuils.DisqueActif || s["DisqueJeu_LatenceMs"] >= Seuils.DisqueLatenceMs) f.Add("DISQUE");
            if (s["Jeu_LectureMBs"] >= Seuils.LectureJeuMBs) f.Add("LECTURE_JEU");
            if (s["Secteur"] == 0) f.Add("BATTERIE");
            // RAM : les pages relues sur le disque ne comptent que si la RAM libre est basse (sinon ce sont des fichiers lus par le jeu, pas de la pagination)
            double bas = Math.Max(Seuils.RamDispoMB, ramTotMo > 0 ? ramTotMo * Seuils.RamDispoPct / 100 : 2000);
            if (s["RAM_DispoMB"] < Seuils.RamDispoMB || (s["RAM_PagesEntree"] >= Seuils.PagesEntreeSec && s["RAM_DispoMB"] < bas)) f.Add("RAM");
            // Pilotes : mesure pilote par pilote (trace du noyau) si elle existe ; sinon compteur Windows, approximatif
            if (s["DPC_CoeurPct"].HasValue) { if (s["DPC_CoeurPct"] >= Seuils.DpcCoeur || s["DPC_MaxUs"] >= Seuils.DpcLongUs) f.Add("DPC"); }
            else if (s["DPC_TotalMs"].HasValue) { if (s["DPC_TotalMs"] >= Seuils.DpcCoeur * 10 || s["DPC_MaxUs"] >= Seuils.DpcLongUs) f.Add("DPC"); }
            else if (s["CPU_DPC_CoeurMax"] >= Seuils.DpcCoeur) f.Add("DPC");
            if (s["AutreProc_CPU"] >= Seuils.ArrierePlan || autresPlein) f.Add("ARRIERE_PLAN");
            return f;
        }

        public static string Limite(List<string> f)
        {
            if (f.Contains("GPU_SATURE")) return "GPU";
            if (f.Contains("THREAD_JEU_SATURE") || f.Contains("CPU_SATURE") || f.Contains("CPU_SATURE_AUTRES")) return "CPU";
            return "Aucun";
        }

        // Moyenne glissante des temps d'image. Pendant une saccade, elle suit lentement (images plafonnées à 3 × la moyenne) :
        // une vraie saccade la déplace à peine, mais un changement durable de FPS (menu → jeu) n'est pas compté en saccades sans fin.
        public static double MajMoyenne(double ema, double ft, bool saccade) =>
            saccade ? ema * 0.98 + Math.Min(ft, 3 * ema) * 0.02 : ema * 0.95 + ft * 0.05;

        public static bool EstSaccade(double ft, double ema) =>
            ft >= Seuils.SaccadeMinMs && ft >= ema * Seuils.SaccadeRatio && ft >= ema + Seuils.SaccadeMarge;

        public static string CauseFrame(Frame f)
        {
            if (double.IsNaN(f.Cpu) || double.IsNaN(f.Gpu) || f.Ft <= 0) return "Inconnu";
            double rg = f.Gpu / f.Ft, rc = f.Cpu / f.Ft;
            if (rg >= 0.7 && rg >= rc) return "GPU";
            if (rc >= 0.7) return "CPU";
            return "Attente";
        }

        public static string LibelleCause(string c)
        {
            switch (c)
            {
                case "GPU": return "GPU";
                case "CPU": return "CPU du jeu";
                case "Attente": return "Attente";
                default: return "?";
            }
        }

        static double Pct(double n, double total) => total <= 0 ? 0 : 100.0 * n / total;

        static double? Moy(IEnumerable<double?> v) { var l = v.Where(x => x.HasValue).Select(x => x.Value).ToList(); return l.Count > 0 ? l.Average() : (double?)null; }
        static double? Max(IEnumerable<double?> v) { var l = v.Where(x => x.HasValue).Select(x => x.Value).ToList(); return l.Count > 0 ? l.Max() : (double?)null; }
        static double? Min(IEnumerable<double?> v) { var l = v.Where(x => x.HasValue).Select(x => x.Value).ToList(); return l.Count > 0 ? l.Min() : (double?)null; }

        static void Fenetre(List<Echantillon> echs, double[] temps, double t, double avant, double apres, HashSet<string> facteurs, Dictionary<string, int> autres)
        {
            int i = Array.BinarySearch(temps, t - avant);
            if (i < 0) i = ~i;
            for (; i < temps.Length && temps[i] <= t + apres; i++)
            {
                foreach (var f in echs[i].Facteurs) facteurs.Add(f);
                if (autres != null && echs[i].Facteurs.Contains("ARRIERE_PLAN") && !string.IsNullOrEmpty(echs[i].AutreProc))
                { autres.TryGetValue(echs[i].AutreProc, out int n); autres[echs[i].AutreProc] = n + 1; }
            }
        }

        public static List<Evenement> DetecterSaccades(List<Frame> frames)
        {
            if (frames == null) return new List<Evenement>();
            foreach (var f in frames) f.Saccade = false;
            if (frames.Count < 100) return new List<Evenement>();
            var d = new DetecteurSaccades();
            foreach (var f in frames) d.Ajouter(f);
            d.Finir();
            return d.Evenements;
        }

        public static Resultat Analyser(Session s)
        {
            var res = new Resultat();
            var R = new StringBuilder();
            Action<string> L = x => R.AppendLine(x);
            var echs = s.Echantillons.Skip(1).ToList();  // 1er échantillon : compteurs non initialisés
            int n = echs.Count;
            if (n < 5) { res.Texte = "Session trop courte pour une analyse (moins de 5 échantillons)."; res.Conclusion.Add(res.Texte); return res; }

            double mhzMax = Max(echs.Select(e => e["CPU_MHzMaxCoeur"] ?? e["CPU_MHz"])) ?? 0;
            double ramTotMo = Materiel.GetNb(s.Mat, "RAM_TotalMo") ?? 0;
            foreach (var e in echs) { e.Facteurs = Facteurs(e, mhzMax, ramTotMo); e.Limite = Limite(e.Facteurs); }
            var temps = echs.Select(e => e.T).ToArray();
            double duree = temps[n - 1] - temps[0];
            var inv = Outils.Fr;   // texte du rapport

            L("==============================================================");
            L(" POURQUOI ÇA LAG · RAPPORT DE LA PARTIE");
            L("==============================================================");
            L(string.Format("Jeu : {0} (PID {1})    Début : {2:yyyy-MM-dd HH:mm:ss}", s.Jeu, s.Pid, s.Debut));
            L(string.Format("Durée analysée : {0} min {1} s   Échantillons : {2}", (int)(duree / 60), (int)Math.Round(duree % 60), n));

            int posDiagnostic = R.Length;
            int nG = echs.Count(e => e.Limite == "GPU"), nC = echs.Count(e => e.Limite == "CPU"), nA = n - nG - nC;
            L("");
            L("--- 1. Ce qui limite les FPS en général -----------------------");
            L(string.Format(inv, "GPU à 100 %                           : {0,5:F1} % du temps", Pct(nG, n)));
            L(string.Format(inv, "CPU (un thread du jeu ou tout le CPU) : {0,5:F1} % du temps", Pct(nC, n)));
            L(string.Format(inv, "Ni l'un ni l'autre saturé             : {0,5:F1} % du temps", Pct(nA, n)));
            L("  (« ni l'un ni l'autre » = FPS plafonnés par V-Sync / limiteur, ou limités par le moteur du jeu)");

            L("");
            L("--- 2. Mesures moyennes / extrêmes ----------------------------");
            Func<string, double?> m = k => Moy(echs.Select(e => e[k]));
            Func<string, double?> x = k => Max(echs.Select(e => e[k]));
            var sousCharge = echs.Where(e => e["CPU_CoeurMax"] >= 50).Select(e => e["CPU_MHz"]);
            L($"CPU total moy. {Outils.F(m("CPU_Total"))} % | cœur le plus chargé moy. {Outils.F(m("CPU_CoeurMax"))} % | thread du jeu le plus chargé moy. {Outils.F(m("Jeu_ThreadMax"))} % (max {Outils.F(x("Jeu_ThreadMax"))} %)");
            L($"Fréquence CPU : max {Outils.F(mhzMax)} MHz, min sous charge {Outils.F(Min(sousCharge))} MHz, moy. {Outils.F(m("CPU_MHz"))} MHz | zone thermique max {Outils.F(x("Therm_TempC"))} °C");
            L($"GPU moy. {Outils.F(Moy(echs.Select(e => e.GpuUtil)))} % | fréquence moy. {Outils.F(m("GPU_MHz"))} MHz (min {Outils.F(Min(echs.Select(e => e["GPU_MHz"])))}) | temp. max {Outils.F(x("GPU_TempC"))} °C | puissance max {Outils.F(x("GPU_W"))} W | VRAM max {Outils.F(x("GPU_VRAM_Pct"))} %");
            string dpcTxt = x("DPC_MaxUs").HasValue
                ? $"pilotes (mesurés un par un) : exécution la plus longue {Outils.F(x("DPC_MaxUs") / 1000, 2)} ms" + (x("DPC_CoeurPct").HasValue ? $", au plus {Outils.F(x("DPC_CoeurPct"), 1)} % d'un cœur" : $", au plus {Outils.F(x("DPC_TotalMs"))} ms par seconde tous cœurs")
                : $"DPC+interruptions max (un cœur, compteur Windows approximatif) {Outils.F(x("CPU_DPC_CoeurMax"), 1)} %";
            L($"RAM dispo min {Outils.F(Min(echs.Select(e => e["RAM_DispoMB"])))} Mo | disque actif max {Outils.F(x("Disque_ActifPct"))} % | latence disque max {Outils.F(x("Disque_LatenceMs"), 1)} ms | {dpcTxt}");
            L($"Coût de la mesure : {Outils.F(m("Cout_ms"))} ms par échantillon en moyenne");

            L("");
            L("--- 3. Fréquence de chaque facteur sur la session -------------");
            bool aucun = true;
            foreach (var k in Ordre)
            {
                int c = echs.Count(e => e.Facteurs.Contains(k));
                if (c > 0) { aucun = false; L(string.Format(inv, "{0,-45} {1,5:F1} % du temps", Libelles[k], Pct(c, n))); }
            }
            if (aucun) L("Aucun facteur détecté.");

            L("");
            L("--- 4. Images et saccades (PresentMon) ------------------------");
            var att = new Dictionary<string, int> { { "GPU", 0 }, { "CPU", 0 }, { "Attente", 0 }, { "Inconnu", 0 } };
            var evs = new List<Evenement>();
            bool framesOk = s.Frames != null && s.Frames.Count >= 100;
            if (!framesOk)
            {
                if (s.Frames == null) L("PresentMon non utilisé : pas de mesure image par image. Seuls les lags signalés (touche) peuvent être analysés.");
                else L($"Trop peu d'images enregistrées par PresentMon ({s.Frames.Count}).");
            }
            else
            {
                var ft = s.Frames.Select(f => f.Ft).ToArray();
                var trie = (double[])ft.Clone(); Array.Sort(trie);
                double somme = ft.Sum();
                Func<double, double> P = p => trie[(int)Math.Floor((trie.Length - 1) * p)];
                L(string.Format(inv, "Images : {0}   FPS moyens : {1:F1}   Frametime médian : {2:F1} ms   1 % low : {3:F1} FPS   0,1 % low : {4:F1} FPS",
                    ft.Length, 1000.0 * ft.Length / somme, P(0.5), 1000.0 / P(0.99), 1000.0 / P(0.999)));
                if (s.AvecCpuGpu)
                {
                    var ok = s.Frames.Where(f => !double.IsNaN(f.Cpu) && !double.IsNaN(f.Gpu)).ToList();
                    if (ok.Count > 0)
                        L(string.Format(inv, "Part moyenne du temps d'image : CPU (jeu) occupé {0:F0} %, GPU occupé {1:F0} %",
                            100 * ok.Average(f => f.Cpu / f.Ft), 100 * ok.Average(f => f.Gpu / f.Ft)));
                }
                evs = DetecterSaccades(s.Frames);
                foreach (var ev in evs) att[ev.Cause]++;
                double minutes = Math.Max(duree / 60.0, 0.01);
                L(string.Format(inv, "Saccades détectées : {0} événement(s), soit {1:F1} par minute. Pire image : {2} ms",
                    evs.Count, evs.Count / minutes, evs.Count > 0 ? evs.Max(e => e.PireMs).ToString("F0", inv) : "-"));
                if (evs.Count > 0 && s.AvecCpuGpu)
                {
                    int ne = evs.Count;
                    L("Pour l'image la plus longue de chaque saccade, qui travaillait ?");
                    L(string.Format(inv, "  GPU occupé presque toute l'image                  : {0,5:F1} %  ({1})", Pct(att["GPU"], ne), att["GPU"]));
                    L(string.Format(inv, "  CPU du jeu occupé (calcul du jeu lui-même)        : {0,5:F1} %  ({1})", Pct(att["CPU"], ne), att["CPU"]));
                    L(string.Format(inv, "  Ni l'un ni l'autre : le jeu attendait autre chose : {0,5:F1} %  ({1})", Pct(att["Attente"], ne), att["Attente"]));
                    L("    (disque, synchronisation, pilote, DPC, compilation de shaders...)");
                }
            }
            res.Evenements = evs;

            L("");
            L("--- Pilotes : temps passé dans chaque pilote (DPC / interruptions) ---");
            var bilans = PilotesDpc.Relire(s.Mat);
            string etatDpc = Materiel.Get(s.Mat, "DPC_Etat");
            if (bilans.Count == 0) L("Mesure pilote par pilote : " + (etatDpc ?? "non faite pendant cette partie") + ".");
            else
            {
                if (etatDpc != null && etatDpc != "actif") L("Mesure : " + etatDpc);
                L(string.Format("{0,-20} {1,10} {2,12} {3,10} {4,10} {5,10}  {6}", "Pilote", "Plus long", "Total", "Nombre", "≥ 1 ms", "≥ 4 ms", "Description"));
                foreach (var b in bilans.OrderByDescending(b => b.MaxUs))
                    L(string.Format(inv, "{0,-20} {1,7:F2} ms {2,9:F0} ms {3,10} {4,10} {5,10}  {6}", b.Nom, b.MaxUs / 1000, b.TotalMs, b.Nb, b.N1, b.N4, b.Description));
                L("  (Plus long = exécution la plus longue d'un coup ; Total = temps cumulé sur la partie, tous cœurs.)");
            }

            // Corrélation
            var marqueurs = echs.Where(e => e.Marqueur).Select(e => e.T).ToList();
            var groupes = new List<Tuple<string, List<double>, double, double>>();
            if (evs.Count > 0) groupes.Add(Tuple.Create("Saccades mesurées", evs.Select(e => e.Debut).ToList(), 1.0, 1.0));
            if (marqueurs.Count > 0) groupes.Add(Tuple.Create("Lags signalés avec la touche", marqueurs, 3.0, 0.5));
            var suspects = new List<Tuple<string, double, double, string>>();
            var parFacteur = new Dictionary<string, Tuple<double, double>>();
            var autresGlobal = new List<string>();
            foreach (var g in groupes)
            {
                var refc = new Dictionary<string, int>();
                foreach (var e in echs)
                {
                    var set = new HashSet<string>(); Fenetre(echs, temps, e.T, g.Item3, g.Item4, set, null);
                    foreach (var k in set) { refc.TryGetValue(k, out int c); refc[k] = c + 1; }
                }
                var cpt = new Dictionary<string, int>(); var autres = new Dictionary<string, int>();
                foreach (var t in g.Item2)
                {
                    var set = new HashSet<string>(); Fenetre(echs, temps, t, g.Item3, g.Item4, set, autres);
                    foreach (var k in set) { cpt.TryGetValue(k, out int c); cpt[k] = c + 1; }
                }
                int ni = g.Item2.Count;
                L("");
                L($"--- 5. {g.Item1} ({ni}) : ce qui se passait au même moment");
                L(string.Format("{0,-45} {1,10} {2,18}", "Facteur", "Pendant", "Le reste du temps"));
                var lignes = Ordre.Select(k => new { K = k, Pe = Pct(cpt.ContainsKey(k) ? cpt[k] : 0, ni), Pr = Pct(refc.ContainsKey(k) ? refc[k] : 0, n) })
                                  .Where(l => l.Pe > 0 || l.Pr > 0).OrderByDescending(l => l.Pe).ToList();
                foreach (var l in lignes) L(string.Format(inv, "{0,-45} {1,8:F0} % {2,16:F0} %", Libelles[l.K], l.Pe, l.Pr));
                if (lignes.Count == 0) L("Aucun facteur système détecté pendant ces moments.");
                if (autres.Count > 0) L("Processus d'arrière-plan présents : " + string.Join(", ", autres.OrderByDescending(a => a.Value).Take(5).Select(a => $"{a.Key} ({a.Value})")));
                foreach (var l in lignes)
                    if (!parFacteur.ContainsKey(l.K) || l.Pe > parFacteur[l.K].Item1) parFacteur[l.K] = Tuple.Create(l.Pe, l.Pr);
                if (autres.Count > 0) autresGlobal.AddRange(autres.OrderByDescending(a => a.Value).Select(a => a.Key));
                foreach (var l in lignes)
                    if (l.Pe >= 25 && l.Pe >= 1.5 * l.Pr + 5) suspects.Add(Tuple.Create(l.K, l.Pe, l.Pr, g.Item1));
            }

            // Conclusion
            var C = res.Conclusion;
            if (Pct(nG, n) >= 50) C.Add($"En général, les FPS sont limités par le GPU ({Pct(nG, n):F0} % du temps à 100 %).");
            else if (Pct(nC, n) >= 50) C.Add($"En général, les FPS sont limités par le CPU ({Pct(nC, n):F0} % du temps), le plus souvent par un seul thread du jeu.");
            else if (Pct(nA, n) >= 50) C.Add($"En général, ni le CPU ni le GPU ne sont saturés ({Pct(nA, n):F0} % du temps) : FPS plafonnés (V-Sync/limiteur) ou limités par le moteur du jeu.");
            else C.Add($"Limitation mixte : GPU {Pct(nG, n):F0} %, CPU {Pct(nC, n):F0} %, aucun {Pct(nA, n):F0} % du temps.");

            if (groupes.Count == 0)
            {
                if (framesOk) C.Add("Aucune saccade détectée par PresentMon pendant cette session.");
                else C.Add("Aucune saccade mesurée ni signalée : impossible d'identifier la cause des lags. Utilisez PresentMon, ou la touche de marquage au moment des lags.");
            }
            else
            {
                var vus = new HashSet<string>();
                var tri = suspects.OrderByDescending(t => t.Item2).ToList();
                foreach (var t in tri)
                {
                    if (!vus.Add(t.Item1)) continue;
                    C.Add($"Pendant les lags : {Libelles[t.Item1]} ({t.Item2:F0} % des lags contre {t.Item3:F0} % du reste du temps, {t.Item4.ToLower()}). → {Explications[t.Item1]}");
                }
                if (evs.Count > 0 && s.AvecCpuGpu)
                {
                    int ne = evs.Count;
                    var princ = att.Where(a => a.Key != "Inconnu").OrderByDescending(a => a.Value).First();
                    if (Pct(princ.Value, ne) >= 50)
                    {
                        if (princ.Key == "GPU") C.Add($"{Pct(princ.Value, ne):F0} % des saccades sont des images où le GPU a travaillé presque tout le temps : le GPU est en cause (pic de charge graphique, bridage, VRAM).");
                        else if (princ.Key == "CPU")
                        {
                            bool sys = tri.Any(t => t.Item1 == "CPU_SATURE" || t.Item1 == "CPU_SATURE_AUTRES" || t.Item1 == "CPU_BRIDE" || t.Item1 == "ARRIERE_PLAN" || t.Item1 == "DPC");
                            C.Add($"{Pct(princ.Value, ne):F0} % des saccades sont des images où le CPU du jeu a calculé longtemps pendant que le GPU attendait. " +
                                  (sys ? "Les facteurs ci-dessus (CPU bridé, arrière-plan, DPC...) ralentissent le CPU à ces moments."
                                       : "Le reste du système n'était pas saturé : c'est le jeu lui-même (chargement de zone, compilation de shaders, scripts, thread principal)."));
                        }
                        else C.Add($"{Pct(princ.Value, ne):F0} % des saccades sont des images où ni le CPU ni le GPU ne travaillaient : le jeu attendait autre chose (disque, synchronisation, pilote, DPC, compilation de shaders dans un autre thread).");
                    }
                    else C.Add($"Saccades d'origines variées : GPU {att["GPU"]}, CPU du jeu {att["CPU"]}, attente {att["Attente"]}.");
                }
                else if (tri.Count == 0)
                    C.Add("Aucun facteur système ne se distingue pendant les lags : la cause la plus probable est le jeu lui-même (moteur, chargement, compilation de shaders) ou un élément non mesuré (réseau, souris/USB).");
            }

            int nbLagsTot = evs.Count + marqueurs.Count;
            if (nbLagsTot > 0 && nbLagsTot < 3)
                C.Add($"Seulement {nbLagsTot} lag{(nbLagsTot > 1 ? "s" : "")} pendant la partie : trop peu pour désigner une pièce avec certitude. Rejouez plus longtemps.");

            L("");
            L("==============================================================");
            L(" CONCLUSION");
            L("==============================================================");
            foreach (var c in C) L("• " + c);

            if (evs.Count > 0)
            {
                foreach (var ev in evs) Fenetre(echs, temps, ev.Debut, 1, 1, ev.Facteurs, null);
                L("");
                L("--- Détail des 15 pires saccades ------------------------------");
                L(string.Format("{0,8} {1,8} {2,6} {3,-10} {4}", "Temps", "Pire ms", "Images", "Cause", "Facteurs système à ±1 s"));
                foreach (var ev in evs.OrderByDescending(e => e.PireMs).Take(15))
                    L(string.Format(inv, "{0,8} {1,8:F0} {2,6} {3,-10} {4}", TimeSpan.FromSeconds(Math.Max(0, ev.Debut)).ToString(@"mm\:ss"), ev.PireMs, ev.Nb,
                        LibelleCause(ev.Cause), string.Join(", ", Ordre.Where(ev.Facteurs.Contains).Select(k => Libelles[k]))));
            }
            L("");
            L("Dossier : " + s.Dossier);
            // Diagnostic par composant, placé en tête du rapport
            var instants = groupes.SelectMany(g => g.Item2).ToList();
            res.Composants = Composants(s, echs, evs, att, framesOk, groupes.Count > 0, parFacteur, autresGlobal, nG, nC, mhzMax, instants);
            res.Mat = s.Mat;
            Goulots(res, echs, nG, groupes.Count > 0, framesOk, instants.Count);
            res.Jeu = s.Jeu; res.DureeMin = duree / 60; res.NbSaccades = evs.Count; res.NbSignales = marqueurs.Count;
            try
            {
                bool chargements = res.Composants.Any(c => c.Nom == "Le jeu lui-même" && c.Etat != Etat.Ok && c.Constat != null && c.Constat.Contains("charge"));
                res.Specs = CalculerSpecs(s, echs, chargements);
            }
            catch { res.Specs = null; }
            try { EcrireBesoin(s, res.Specs); } catch { }
            var D = new StringBuilder();
            D.AppendLine();
            D.AppendLine("=== DIAGNOSTIC ===");
            D.AppendLine(res.Principal);
            foreach (var c in res.Composants.Where(c => c.Etat == Etat.EnCause || c.Etat == Etat.Attention))
            {
                D.AppendLine();
                D.AppendLine(string.Format("[{0}] {1}", LibelleEtat(c.Etat), c.Nom));
                if (!string.IsNullOrEmpty(c.IlFaudrait)) D.AppendLine("   Il faudrait : " + c.IlFaudrait);
                D.AppendLine("   Pourquoi :");
                foreach (var l in EnPuces(c.Constat, "     ")) D.AppendLine(l);
                if (!string.IsNullOrEmpty(c.Conseil)) { D.AppendLine("   Sans rien acheter :"); foreach (var l in EnPuces(c.Conseil, "     ")) D.AppendLine(l); }
            }
            var okNoms = res.Composants.Where(c => c.Etat == Etat.Ok).Select(c => c.Nom).ToList();
            if (okNoms.Count > 0) { D.AppendLine(); D.AppendLine("Pas en cause dans les lags : " + string.Join(", ", okNoms) + "."); }
            var nm = res.Composants.Where(c => c.Etat == Etat.NonMesurable).Select(c => c.Nom).ToList();
            if (nm.Count > 0) D.AppendLine("Non jugé : " + string.Join(", ", nm) + ".");
            D.AppendLine("Ce qui limite les FPS en général (hors saccades) : " + res.LimiteFps + ".");
            if (res.Specs != null && res.Specs.Lignes.Count > 0)
            {
                D.AppendLine();
                D.AppendLine("=== CONFIGURATION NÉCESSAIRE POUR CE JEU ===");
                foreach (var l in TexteSpecs(res.Specs)) D.AppendLine(l);
            }
            D.AppendLine();
            D.AppendLine("=== DÉTAIL DES PIÈCES ===");
            foreach (var c in res.Composants)
            {
                D.AppendLine(string.Format("[{0,-13}] {1}", LibelleEtat(c.Etat), c.Nom));
                foreach (var l in EnPuces(c.Constat, "                ")) D.AppendLine(l);
            }
            if (s.Mat.Count > 0) { D.AppendLine(); D.AppendLine("=== MATÉRIEL ==="); D.Append(Materiel.Texte(s.Mat)); }
            R.Insert(posDiagnostic, D.ToString());
            res.Texte = R.ToString();
            try { File.WriteAllText(Path.Combine(s.Dossier, "rapport.txt"), res.Texte, new UTF8Encoding(true)); } catch { }
            try { EcrireVerification(s, res); } catch { }
            return res;
        }
    }
}
