using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace DetecteurLags
{
    enum Etat { EnCause, Attention, Ok, NonMesurable }

    sealed class Composant
    {
        public string Nom, Constat, Conseil;
        public string IlFaudrait;   // valeur minimale, dans l'unité de la fiche constructeur
        public Etat Etat;
    }

    static partial class Analyse
    {
        public static string LibelleEtat(Etat e)
        {
            switch (e)
            {
                case Etat.EnCause: return "EN CAUSE";
                case Etat.Attention: return "À SURVEILLER";
                case Etat.Ok: return "OK";
                default: return "NON JUGÉ";
            }
        }

        static readonly CultureInfo IC = Outils.Fr;
        static string N0(double? v) => v.HasValue ? v.Value.ToString("#,0", IC) : "?";
        static string Go(double mo) => (mo / 1024).ToString("0.#", IC) + " Go";

        // Arrondi au palier commercial supérieur
        static double Palier(double v, double[] paliers) { foreach (var p in paliers) if (p >= v) return p; return Math.Ceiling(v / paliers[paliers.Length - 1]) * paliers[paliers.Length - 1]; }
        // Arrondi « 1-1,5-2-3-5-7 » supérieur (IOPS, Mo/s, MHz)
        static double Rond(double v) { if (v <= 0) return 0; double e = Math.Pow(10, Math.Floor(Math.Log10(v))); foreach (var m in new[] { 1, 1.1, 1.2, 1.3, 1.5, 1.7, 2, 2.5, 3, 3.5, 4, 4.5, 5, 6, 7, 8, 9, 10 }) if (m * e >= v - 1e-9) return Math.Round(m * e); return 10 * e; }
        static string Mil(double v) => v.ToString("#,0", IC);
        static double Quantile(List<double> v, double q) { v.Sort(); return v[(int)Math.Floor((v.Count - 1) * q)]; }
        static readonly double[] PaliersL3 = { 8, 12, 16, 20, 24, 32, 36, 64, 96, 128 };

        // Largeur du bus mémoire de la carte actuelle (pour calculer sa bande passante en Go/s). Les noms les plus longs d'abord.
        static int? BusBits(string nom)
        {
            if (string.IsNullOrEmpty(nom)) return null;
            string n = nom.ToUpperInvariant();
            bool port = n.Contains("LAPTOP") || n.Contains("MOBILE") || n.Contains("MAX-Q");
            var t = new[] {
                Tuple.Create("965M", 128), Tuple.Create("970M", 192), Tuple.Create("980M", 256), Tuple.Create("950", 128), Tuple.Create("960", 128), Tuple.Create("970", 256), Tuple.Create("980 TI", 384), Tuple.Create("980", 256),
                Tuple.Create("1050", 128), Tuple.Create("1060", 192), Tuple.Create("1070", 256), Tuple.Create("1080 TI", 352), Tuple.Create("1080", 256),
                Tuple.Create("1650", 128), Tuple.Create("1660", 192), Tuple.Create("2060 SUPER", 256), Tuple.Create("2060", 192), Tuple.Create("2070", 256), Tuple.Create("2080 TI", 352), Tuple.Create("2080", 256),
                Tuple.Create("3050", 128), Tuple.Create("3060 TI", 256), Tuple.Create("3060", 192), Tuple.Create("3070", 256), Tuple.Create("3080 TI", port ? 256 : 384), Tuple.Create("3080", port ? 256 : 320), Tuple.Create("3090", 384),
                Tuple.Create("4050", 96), Tuple.Create("4060", 128), Tuple.Create("4070 TI SUPER", 256), Tuple.Create("4070 TI", 192), Tuple.Create("4070", port ? 128 : 192), Tuple.Create("4080", port ? 192 : 256), Tuple.Create("4090", port ? 256 : 384),
                Tuple.Create("5060", 128), Tuple.Create("5070 TI", port ? 192 : 256), Tuple.Create("5070", port ? 128 : 192), Tuple.Create("5080", 256), Tuple.Create("5090", port ? 256 : 512) };
            foreach (var x in t) if (n.Contains(x.Item1)) return x.Item2;
            return null;
        }

        // Puissance de calcul FP32 (TFLOPS) de la fiche constructeur, cartes de bureau (cœurs × fréquence boost × 2).
        // Portables récents (« Laptop GPU ») : cœurs × fréquence max relevée par nvidia-smi, car la fréquence dépend du modèle de portable.
        static double? TflopsGpu(string nom, double? mhzMax)
        {
            if (string.IsNullOrEmpty(nom)) return null;
            string n = nom.ToUpperInvariant();
            if (n.Contains("LAPTOP"))
            {
                var c = new[] {
                    Tuple.Create("3050 TI", 2560), Tuple.Create("3050", 2048), Tuple.Create("3060", 3840), Tuple.Create("3070 TI", 5888), Tuple.Create("3070", 5120), Tuple.Create("3080 TI", 7424), Tuple.Create("3080", 6144),
                    Tuple.Create("4050", 2560), Tuple.Create("4060", 3072), Tuple.Create("4070", 4608), Tuple.Create("4080", 7424), Tuple.Create("4090", 9728),
                    Tuple.Create("5060", 3328), Tuple.Create("5070 TI", 5888), Tuple.Create("5070", 4608), Tuple.Create("5080", 7680), Tuple.Create("5090", 10496) };
                foreach (var x in c) if (n.Contains(x.Item1)) return mhzMax > 0 ? x.Item2 * mhzMax.Value * 2 / 1e6 : (double?)null;
                return null;
            }
            var t = new[] {
                Tuple.Create("965M", 1.95), Tuple.Create("970M", 2.66), Tuple.Create("980M", 3.19), Tuple.Create("950", 1.83), Tuple.Create("960", 2.41), Tuple.Create("970", 3.92), Tuple.Create("980 TI", 6.05), Tuple.Create("980", 4.98),
                Tuple.Create("1050 TI", 2.14), Tuple.Create("1050", 1.86), Tuple.Create("1060 3GB", 3.94), Tuple.Create("1060", 4.37), Tuple.Create("1070 TI", 8.19), Tuple.Create("1070", 6.46), Tuple.Create("1080 TI", 11.34), Tuple.Create("1080", 8.87),
                Tuple.Create("1650 SUPER", 4.42), Tuple.Create("1650", 2.98), Tuple.Create("1660 TI", 5.44), Tuple.Create("1660", 5.03),
                Tuple.Create("2060 SUPER", 7.18), Tuple.Create("2060", 6.45), Tuple.Create("2070 SUPER", 9.06), Tuple.Create("2070", 7.47), Tuple.Create("2080 TI", 13.45), Tuple.Create("2080 SUPER", 11.15), Tuple.Create("2080", 10.07),
                Tuple.Create("3050", 9.10), Tuple.Create("3060 TI", 16.20), Tuple.Create("3060", 12.74), Tuple.Create("3070 TI", 21.75), Tuple.Create("3070", 20.31), Tuple.Create("3080 TI", 34.10), Tuple.Create("3080", 29.77), Tuple.Create("3090 TI", 40.00), Tuple.Create("3090", 35.58),
                Tuple.Create("4060 TI", 22.06), Tuple.Create("4060", 15.11), Tuple.Create("4070 TI SUPER", 44.10), Tuple.Create("4070 TI", 40.09), Tuple.Create("4070 SUPER", 35.48), Tuple.Create("4070", 29.15),
                Tuple.Create("4080 SUPER", 52.22), Tuple.Create("4080", 48.74), Tuple.Create("4090", 82.58),
                Tuple.Create("5060 TI", 23.70), Tuple.Create("5060", 19.18), Tuple.Create("5070 TI", 43.94), Tuple.Create("5070", 30.87), Tuple.Create("5080", 56.28), Tuple.Create("5090", 104.8) };
            foreach (var x in t) if (n.Contains(x.Item1)) return x.Item2;
            return null;
        }

        // Texte d'une carte découpé en lignes courtes : une phrase par ligne ; « \n » force une ligne ;
        // une ligne qui commence par « – » est un sous-élément (ex. un programme dans une liste).
        static readonly string[] Abrev = { "moy", "max", "min", "ex", "env", "etc", "cf", "p" };
        public static List<string> Lignes(string t)
        {
            var res = new List<string>();
            if (string.IsNullOrEmpty(t)) return res;
            foreach (var bloc in t.Split('\n'))
            {
                var sb = new System.Text.StringBuilder(); int prof = 0;
                for (int i = 0; i < bloc.Length; i++)
                {
                    char ch = bloc[i]; sb.Append(ch);
                    if (ch == '(') prof++;
                    else if (ch == ')' && prof > 0) prof--;
                    else if (ch == '.' && prof == 0 && i + 2 < bloc.Length && bloc[i + 1] == ' ' && (char.IsUpper(bloc[i + 2]) || char.IsDigit(bloc[i + 2]) || bloc[i + 2] == '«'))
                    {
                        string avant = sb.ToString(); int j = avant.Length - 2;
                        while (j >= 0 && char.IsLetter(avant[j])) j--;
                        if (Abrev.Contains(avant.Substring(j + 1, avant.Length - j - 2).ToLowerInvariant())) continue;
                        res.Add(sb.ToString().Trim()); sb.Clear(); i++;
                    }
                }
                if (sb.ToString().Trim().Length > 0) res.Add(sb.ToString().Trim());
            }
            return res;
        }

        // Texte d'une carte pour un fichier texte : une puce par ligne
        public static IEnumerable<string> EnPuces(string t, string marge) =>
            Lignes(t).Select(l => l.StartsWith("– ") ? marge + "    " + l : marge + "• " + l);

        static string Maj(string t) => string.IsNullOrEmpty(t) ? t : char.ToUpper(t[0]) + t.Substring(1);
        static bool Nomme(string pilote) => !string.IsNullOrEmpty(pilote) && pilote != "?";
        static string Ms(double us) => (us / 1000).ToString(us >= 10000 ? "0" : "0.0", IC);

        // Ce que fait un pilote, en clair, et quoi faire. Nom du fichier en minuscules ; sinon la description lue dans le fichier.
        static string[] InfoPilote(string nom, string description)
        {
            string n = (nom ?? "").ToLowerInvariant();
            Func<string[], bool> commence = l => l.Any(x => n.StartsWith(x));
            if (n == "acpi.sys") return new[] { "gestion de l'alimentation et de la batterie, ACPI", "Mettre à jour le BIOS et le pilote du chipset ; comparer sur secteur et sur batterie." };
            if (n == "nvlddmkm.sys") return new[] { "pilote graphique NVIDIA", "Réinstaller proprement le pilote NVIDIA (désinstallation complète puis installation), ou revenir à la version précédente." };
            if (commence(new[] { "atikmdag", "amdkmdag", "amdkmdap" })) return new[] { "pilote graphique AMD", "Réinstaller proprement le pilote graphique AMD, ou revenir à la version précédente." };
            if (commence(new[] { "igdkmd", "igdkmdn" })) return new[] { "pilote graphique Intel", "Mettre à jour le pilote graphique Intel." };
            if (n == "dxgkrnl.sys" || n == "dxgmms2.sys") return new[] { "noyau DirectX de Windows, lié au pilote graphique", "Mettre à jour ou réinstaller le pilote graphique." };
            if (commence(new[] { "netwtw", "netwlv", "netwns", "athw", "qcamain", "rtwlan", "rtwlane", "rtl8192", "bcmwl", "mrvlpcie", "mtkwl" }))
                return new[] { "Wi-Fi", "Mettre à jour le pilote Wi-Fi ; pour vérifier, jouer en câble avec le Wi-Fi désactivé." };
            if (commence(new[] { "rt640", "rt68", "rtux", "rtcx", "e1d", "e1r", "e1i", "e2f", "ixgbe", "killer", "kfe" }))
                return new[] { "carte réseau filaire", "Mettre à jour le pilote de la carte réseau ; désactiver ses économies d'énergie." };
            if (n == "ndis.sys" || n == "tcpip.sys" || n == "netio.sys" || n == "wfplwfs.sys")
                return new[] { "réseau de Windows, au service de la carte réseau ou du Wi-Fi", "Mettre à jour les pilotes réseau et Wi-Fi ; pour vérifier, désactiver le Wi-Fi pendant une partie." };
            if (commence(new[] { "rtkvhd", "rtkvhda", "hdaudbus", "hdaudio", "portcls", "ks.sys", "intcaudiobus", "intcdaud", "cthda", "ctaud" }))
                return new[] { "audio", "Mettre à jour le pilote audio ; désactiver les améliorations audio et les sorties inutilisées." };
            if (commence(new[] { "storport", "stornvme", "storahci", "iastor", "ataport", "nvme", "secnvme", "amdsata", "amdxata" }))
                return new[] { "contrôleur de disque", "Mettre à jour le pilote du contrôleur de disque (chipset, Intel RST) et le micrologiciel du SSD." };
            if (commence(new[] { "usbxhci", "usbport", "ucx01000", "usbhub", "hidusb", "usbehci" }))
                return new[] { "USB", "Débrancher les périphériques USB un par un pendant une partie pour trouver le fautif ; mettre à jour le pilote du chipset." };
            if (commence(new[] { "bthport", "bthusb", "bthenum", "ibtusb" })) return new[] { "Bluetooth", "Mettre à jour le pilote Bluetooth, ou le désactiver pendant le jeu." };
            if (n == "i8042prt.sys" || n == "kbdclass.sys" || n == "mouclass.sys") return new[] { "clavier, souris ou pavé tactile", "Mettre à jour le pilote du pavé tactile ou du clavier." };
            if (n == "wdf01000.sys") return new[] { "base commune de nombreux pilotes Windows", "La cause est un pilote qui s'appuie dessus : voir les autres pilotes cités dans le rapport." };
            if (n == "ntoskrnl.exe") return new[] { "noyau de Windows (minuteries)", "Souvent lié à l'alimentation : mettre à jour le BIOS et le chipset ; mode « Performances élevées »." };
            string d = string.IsNullOrEmpty(description) ? "pilote" : description;
            return new[] { d, "Mettre à jour ce pilote ; s'il sert à un périphérique inutile, le désactiver dans le Gestionnaire de périphériques." };
        }

        static string Tf(double v) => (Math.Ceiling(v * 2) / 2).ToString("0.#", IC);
        static string Duree(double sec) { int t = (int)Math.Round(sec); return t >= 60 ? $"{t / 60} min" + (t % 60 > 0 ? $" {t % 60} s" : "") : $"{Math.Max(1, t)} s"; }

        // Programmes hors jeu, regroupés par nom : [échantillons à 5 % du CPU ou plus, maximum %, somme %]
        static Dictionary<string, double[]> Programmes(IEnumerable<Echantillon> echs)
        {
            var d = new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in echs)
            {
                var l = new List<Tuple<string, double>>();
                if (!string.IsNullOrEmpty(e.AutresProc))
                    foreach (var x in e.AutresProc.Split('|'))
                    {
                        int i = x.LastIndexOf(':');
                        if (i > 0 && Outils.Num(x.Substring(i + 1)) is double v) l.Add(Tuple.Create(x.Substring(0, i).Trim(), v));
                    }
                else if (!string.IsNullOrEmpty(e.AutreProc) && e["AutreProc_CPU"].HasValue) l.Add(Tuple.Create(e.AutreProc, e["AutreProc_CPU"].Value));
                foreach (var x in l)
                {
                    if (!d.TryGetValue(x.Item1, out var a)) d[x.Item1] = a = new double[3];
                    if (x.Item2 >= 5) a[0]++;
                    a[1] = Math.Max(a[1], x.Item2); a[2] += x.Item2;
                }
            }
            return d;
        }

        public static List<Composant> Composants(Session s, List<Echantillon> echs, List<Evenement> evs, Dictionary<string, int> att, bool framesOk,
            bool aDesLags, Dictionary<string, Tuple<double, double>> parFacteur, List<string> autres, int nG, int nC, double mhzMax, List<double> instants)
        {
            int n = echs.Count;
            var liste = new List<Composant>();
            Func<string, double> temps = k => Pct(echs.Count(e => e.Facteurs.Contains(k)), n);
            Func<string, bool> suspect = k => parFacteur.TryGetValue(k, out var t) && t.Item1 >= 25 && t.Item1 >= 1.5 * t.Item2 + 5;
            Func<string, string> pendant = k => parFacteur.TryGetValue(k, out var t) ? $"constaté pendant {t.Item1:F0} % des lags, contre {t.Item2:F0} % du reste du temps" : "";
            // Même constat, en phrase complète (chaque ligne du rapport doit se lire seule)
            var sujets = new Dictionary<string, string> {
                { "GPU_BANDE_PASSANTE", "VRAM active plus de 85 % du temps" }, { "CPU_SATURE", $"Processeur rempli par le jeu (plus de {Seuils.CpuSature:F0} %)" },
                { "CPU_SATURE_AUTRES", $"Processeur rempli par d'autres programmes (plus de {Seuils.CpuSature:F0} %)" }, { "DPC", "Un pilote bloque un cœur" },
                { "ARRIERE_PLAN", $"Un autre programme prend plus de {Seuils.ArrierePlan:F0} % du processeur" } };
            Func<string, string> pendantPhrase = k => parFacteur.TryGetValue(k, out var t)
                ? $"{(sujets.TryGetValue(k, out var q) ? q : Libelles[k])} : pendant {t.Item1:F0} % des lags, contre {t.Item2:F0} % du reste du temps" : "";
            Func<string, double?> max = k => Max(echs.Select(e => e[k]));
            Func<string, double?> moy = k => Moy(echs.Select(e => e[k]));
            int ne = evs.Count;
            int nbLags = instants.Count;
            bool peuDeLags = aDesLags && nbLags < MinLags;
            double dtMoy = n > 1 ? (echs[n - 1].T - echs[0].T) / (n - 1) : 1;
            double? fpsMoy = framesOk ? 1000.0 * s.Frames.Count / s.Frames.Sum(f => f.Ft) : (double?)null;
            // FPS mesurés pendant les secondes choisies (images de l'intervalle qui précède chaque échantillon retenu)
            var tFr = framesOk ? s.Frames.Select(f => f.T).ToArray() : null;
            Func<Func<Echantillon, bool>, double?> fpsQuand = pred =>
            {
                if (tFr == null) return null;
                double somme = 0; int nb = 0;
                for (int i = 1; i < n; i++)
                {
                    if (!pred(echs[i])) continue;
                    int a = Array.BinarySearch(tFr, echs[i - 1].T); if (a < 0) a = ~a;
                    for (; a < tFr.Length && tFr[a] <= echs[i].T; a++) if (tFr[a] > echs[i - 1].T && s.Frames[a].Ft > 0) { somme += s.Frames[a].Ft; nb++; }
                }
                return nb >= 30 ? 1000.0 * nb / somme : (double?)null;
            };
            Func<double, string> images = v => (v < 9.95 ? v.ToString("0.#", IC) : v.ToString("F0", IC)) + (v >= 2 ? " images" : " image");
            bool attrib = ne > 0 && s.AvecCpuGpu;
            double pGpu = attrib ? Pct(att["GPU"], ne) : 0, pCpu = attrib ? Pct(att["CPU"], ne) : 0, pAtt = attrib ? Pct(att["Attente"], ne) : 0;
            Action<string, Etat, string, string, string> add = (nom, etat, constat, conseil, faut) =>
                liste.Add(new Composant { Nom = nom, Etat = etat, Constat = constat, Conseil = conseil, IlFaudrait = etat == Etat.EnCause || etat == Etat.Attention ? faut : null });

            // Objectif : que les images les plus lentes (9 saccades sur 10 d'un type donné) tiennent dans 1,5 × le temps d'image habituel
            double? ftMed = null, cibleMs = null;
            if (framesOk)
            {
                // Temps d'image habituel = celui des 2 s qui précèdent chaque saccade (un long passage au menu ou au chargement ne le fausse pas).
                var norm = new List<double>();
                var tf = s.Frames.Select(f => f.T).ToArray();
                foreach (var ev in evs)
                {
                    int i = Array.BinarySearch(tf, ev.Debut - 2);
                    if (i < 0) i = ~i;
                    for (; i < tf.Length && tf[i] < ev.Debut; i++) if (!s.Frames[i].Saccade && s.Frames[i].Ft > 0) norm.Add(s.Frames[i].Ft);
                }
                if (norm.Count < 50) norm = s.Frames.Where(f => !f.Saccade && f.Ft > 0).Select(f => f.Ft).ToList();
                if (norm.Count >= 50) { ftMed = Quantile(norm, 0.5); cibleMs = ftMed * 1.5; }
            }
            Func<string, Func<Frame, double>, double?> facteur = (cause, sel) =>
            {
                if (!cibleMs.HasValue) return null;
                var v = s.Frames.Where(f => f.Saccade && f.Cause == cause && !double.IsNaN(sel(f))).Select(sel).ToList();
                if (v.Count < 3) return null;
                return Math.Max(1.05, Quantile(v, 0.9) / cibleMs.Value);
            };
            // Avec une pièce f fois plus rapide ET le jeu plafonné aux FPS habituels, les images lourdes tiendraient dans 1,5 × le temps d'une image normale.
            // Sans plafond, une pièce plus rapide raccourcit toutes les images de la même façon et le pic resterait visible.
            int? fpsHab = ftMed.HasValue ? (int?)Math.Round(1000 / ftMed.Value) : null;
            string plafond = cibleMs.HasValue ? $"9 de ces images lourdes sur 10 ne dépasseraient plus {cibleMs:F0} ms (1,5 fois une image normale d'aujourd'hui)." : "";
            Func<Func<Frame, double>, string, double?> rapport = (sel, cause) =>
            {
                if (!ftMed.HasValue) return null;
                var v = s.Frames.Where(f => f.Saccade && f.Cause == cause && !double.IsNaN(sel(f))).Select(sel).ToList();
                return v.Count < 3 ? (double?)null : Quantile(v, 0.9) / ftMed.Value;
            };
            Func<double, double, string> ecartTexte = (r, f) => $" Écart très grand ({f:F1}×) : ces images demandent {r:F1} fois le temps d'une image normale. Ce sont des pics produits par le jeu (chargement, effets, compilation de shaders) : aucune pièce raisonnable ne les fait disparaître.";
            const double FacteurMax = 2.0;
            // « Il faudrait » d'une carte processeur quand l'écart dépasse ×2 : aucune pièce, le facteur et la fréquence équivalente en détail
            Func<double, double, double, double?, string> fautEcartCpu = (fx, cible, fmes, r) =>
                $"Aucune pièce à changer pour ces saccades. Il faudrait un cœur {fx:0.#} fois plus rapide, soit {Mil(cible)} MHz à génération égale (mesurée en jeu : {Mil(fmes)} MHz) : aucun processeur n'en est capable."
                + (r.HasValue ? $" Ces images demandent {r:0.#} fois le temps d'une image normale : ce sont des pics produits par le jeu." : " Ce sont des pics produits par le jeu.");   // au-delà, l'écart signale des pics anormaux du jeu plutôt qu'une pièce trop lente
            bool ecartGpu = false, ecartCpu = false;

            // ---------------------------------------------------------------- GPU
            double? vramTot = Materiel.GetNb(s.Mat, "NV_memory.total");
            string vramGo = vramTot.HasValue ? Go(vramTot.Value) : "?";
            bool gpuSat = Pct(nG, n) >= 50;
            {
                double sat = Pct(nG, n);
                double? f = facteur("GPU", fr => fr.Gpu);
                double? tf = TflopsGpu(Materiel.Get(s.Mat, "NV_name"), Materiel.GetNb(s.Mat, "NV_clocks.max.gr"));
                string faut;
                if (f == null) faut = "Une carte plus puissante en calcul (écart non chiffrable : pas assez d'images mesurées). Comparer les TFLOPS FP32 des fiches, à génération égale.";
                else if (tf.HasValue)
                {
                    double cible = tf.Value * f.Value;
                    faut = f > FacteurMax ? $"Puissance de calcul FP32 ≥ {Tf(cible)} TFLOPS (actuelle ≈ {tf:0.#} TFLOPS)."
                         : cible > 105 ? $"Aucune carte du commerce : il faudrait ≥ {Tf(cible)} TFLOPS FP32 (actuelle ≈ {tf:0.#} TFLOPS)."
                         : $"Puissance de calcul FP32 ≥ {Tf(cible)} TFLOPS (actuelle ≈ {tf:0.#} TFLOPS). {plafond} Chiffre valable à génération égale ; d'une génération à l'autre, les TFLOPS ne se comparent pas.";
                }
                else faut = f > FacteurMax ? $"Une carte ≥ {f:0.0}× plus puissante en calcul." : $"Une carte ≥ {f:0.0}× plus puissante en calcul (TFLOPS FP32 de la fiche, à génération égale). {plafond}";
                bool ecart = f > FacteurMax;
                if (ecart) faut += ecartTexte(rapport(fr => fr.Gpu, "GPU") ?? f.Value * 1.5, f.Value);
                Etat etatCause = ecart ? Etat.Attention : Etat.EnCause;
                if (pGpu >= 50) { add("GPU : puissance de calcul", etatCause, $"{pGpu:F0} % des saccades sont des images où le GPU a travaillé presque tout le temps.", null, faut); ecartGpu = ecart; }
                else if (suspect("GPU_SATURE")) { add("GPU : puissance de calcul", etatCause, "Le GPU est à 100 % au moment des lags : " + pendant("GPU_SATURE") + ".", null, faut); ecartGpu = ecart; }
                else add("GPU : puissance de calcul", Etat.Ok, sat >= 50
                    ? $"Le GPU fixe le nombre de FPS : à 100 % pendant {sat:F0} % du temps" + (fpsMoy.HasValue ? $", {fpsMoy:F0} FPS en moyenne." : ".") + (attrib ? " Il ne cause pas les saccades : les images lentes ne sont pas des images où il travaillait." : " Il ne cause pas les saccades.")
                    : "Le GPU n'est pas saturé.", null, null);
            }
            {
                double? vmax = max("GPU_VRAM_Pct");
                // Mémoire graphique du jeu placée en RAM : une partie est normale (tampons) ; seul l'excédent sur l'usage habituel est un débordement.
                var parts = echs.Where(e => e["Jeu_VRAMPartagee_MB"].HasValue).Select(e => e["Jeu_VRAMPartagee_MB"].Value).ToList();
                double basePart = parts.Count >= 5 ? Quantile(new List<double>(parts), 0.1) : 0;
                // Échantillon où la demande totale est la plus haute : VRAM dédiée + excédent placé en RAM
                double? besoin = null, dedie = null, deb = null;
                foreach (var e in echs)
                {
                    double? d = e["Jeu_VRAM_MB"] ?? (e["GPU_VRAM_Pct"].HasValue && vramTot.HasValue ? e["GPU_VRAM_Pct"] * vramTot / 100 : null);
                    if (!d.HasValue) continue;
                    double x = e["Jeu_VRAM_MB"].HasValue ? Math.Max(0, (e["Jeu_VRAMPartagee_MB"] ?? basePart) - basePart) : 0;
                    if (besoin == null || d.Value + x > besoin) { besoin = d.Value + x; dedie = d; deb = x; }
                }
                var pal = new double[] { 4, 6, 8, 10, 12, 16, 20, 24, 32, 48 };
                double cibleGo = besoin.HasValue ? Palier(besoin.Value * 1.15 / 1024, pal) : 0;
                if (vramTot.HasValue && cibleGo <= vramTot.Value / 1024) cibleGo = Palier(vramTot.Value / 1024 + 0.1, pal);
                string dont = deb >= 100 ? $", dont {Go(deb.Value)} débordés en RAM" : "";
                // Occupation totale de la carte (jeu + autres programmes), si elle dépasse nettement celle du jeu
                double? occTot = vmax.HasValue && vramTot.HasValue ? vmax.Value * vramTot.Value / 100 : (double?)null;
                string occ = occTot.HasValue && besoin.HasValue && occTot.Value - besoin.Value >= 512 ? $" ; avec les autres programmes, jusqu'à {Go(occTot.Value)} occupés" : "";
                string faut = besoin.HasValue ? $"VRAM ≥ {cibleGo:0} Go (le jeu a utilisé jusqu'à {Go(besoin.Value)}{dont}{occ} ; carte actuelle {vramGo}). Une carte plus rapide avec {vramGo} ne réglera rien."
                                              : $"VRAM > {vramGo}.";
                string c = $"VRAM {vramGo}" + (besoin.HasValue ? $", le jeu a utilisé jusqu'à {Go(besoin.Value)}{dont}{occ}" : "") + ".";
                if (!vmax.HasValue && !besoin.HasValue) add("GPU : quantité de VRAM", Etat.NonMesurable, "Utilisation de la VRAM non mesurée.", null, null);
                else if (suspect("VRAM_DEBORDE"))
                    add("GPU : quantité de VRAM", Etat.EnCause, c + " Elle déborde en RAM au moment des lags : " + pendant("VRAM_DEBORDE") + ".", null, faut);
                else if (suspect("VRAM_PLEINE"))
                    add("GPU : quantité de VRAM", Etat.Attention, c + " Elle est pleine au moment des lags : " + pendant("VRAM_PLEINE") + ". Aucun débordement mesuré en RAM : elle peut y contribuer, sans certitude.",
                        null, faut);
                else if (Pct(echs.Count(e => e.Facteurs.Contains("VRAM_DEBORDE")), n) >= 10) add("GPU : quantité de VRAM", Etat.Attention, c + $" Elle déborde {temps("VRAM_DEBORDE"):F0} % du temps, sans coïncider avec les lags.", null, null);
                else add("GPU : quantité de VRAM", Etat.Ok, c, null, null);
            }
            {
                var vals = echs.Where(e => e["GPU_MemUtil"].HasValue).Select(e => e["GPU_MemUtil"].Value).ToList();
                double p95 = vals.Count > 0 ? Quantile(vals, 0.95) : 0;
                double f = Math.Max(1.3, p95 / 70.0);   // viser un contrôleur mémoire occupé à 70 % max ; saturé = au moins +30 %
                double? memMHz = Materiel.GetNb(s.Mat, "NV_clocks.max.mem");
                int? bus = BusBits(Materiel.Get(s.Mat, "NV_name"));
                double? bp = memMHz.HasValue && bus.HasValue ? memMHz.Value * 2 * bus.Value / 8 / 1000 : (double?)null;
                string faut = bp.HasValue ? $"Bande passante mémoire ≥ {Math.Ceiling(bp.Value * f / 10) * 10:F0} Go/s (actuelle ≈ {bp:F0} Go/s)." : $"Bande passante mémoire ≥ {f:F1}× celle de la carte actuelle (Go/s sur la fiche).";
                // nvidia-smi donne la part du temps où la VRAM est lue ou écrite, pas la bande passante consommée :
                // seule une coïncidence avec des saccades venant du GPU la met en cause.
                string c = $"VRAM lue ou écrite plus de {Seuils.GpuMemUtil:F0} % du temps pendant {temps("GPU_BANDE_PASSANTE"):F0} % de la partie (nvidia-smi mesure cette durée d'activité, pas la bande passante consommée).";
                bool imagesGpu = !attrib || pGpu >= 50;
                if (vals.Count == 0) add("GPU : bande passante mémoire", Etat.NonMesurable, "Non mesurée (nvidia-smi indisponible).", null, null);
                else if (suspect("GPU_BANDE_PASSANTE") && imagesGpu) add("GPU : bande passante mémoire", Etat.EnCause, c + " " + pendantPhrase("GPU_BANDE_PASSANTE") + ".", null, faut);
                else add("GPU : bande passante mémoire", Etat.Ok, c + (attrib && !imagesGpu ? " Les images lentes ne sont pas des images où le GPU travaillait." : " Sans lien avec les lags."), null, null);
            }
            if (!max("GPU_TempC").HasValue && !echs.Any(e => e["GPU_Raisons"].HasValue))
                add("GPU : chaleur et limite de puissance", Etat.NonMesurable, "nvidia-smi indisponible.", null, null);
            else
            {
                double br = temps("GPU_BRIDE"); double? tmax = max("GPU_TempC");
                Func<ulong, int> bits = m => echs.Count(e => e["GPU_Raisons"].HasValue && (((ulong)e["GPU_Raisons"].Value) & m) != 0);
                var raisons = new List<string>();
                if (bits(0x60) > 0) raisons.Add("chaleur");
                if (bits(0x08) > 0) raisons.Add("ralentissement matériel");
                if (bits(0x80) > 0) raisons.Add("frein d'alimentation");
                double? mhzMaxGpu = Materiel.GetNb(s.Mat, "NV_clocks.max.gr");
                // Perte due à la chaleur, à charge égale (GPU chargé à 85 % ou plus) : fréquence bridée par la chaleur,
                // comparée à la fréquence sans bridage thermique (la limite de puissance, elle, reste normale).
                // Les 2 100 MHz « max » de la puce ne servent pas de référence : sous la limite de puissance, un GPU chargé ne les atteint pas.
                Func<Echantillon, bool> charge = e => (e.GpuUtil ?? 0) >= 85 && e["GPU_MHz"].HasValue && e["GPU_Raisons"].HasValue;
                var chaud = echs.Where(e => charge(e) && (((ulong)e["GPU_Raisons"].Value) & 0x60) != 0).Select(e => e["GPU_MHz"].Value).ToList();
                var libre = echs.Where(e => charge(e) && (((ulong)e["GPU_Raisons"].Value) & 0xE8) == 0).Select(e => e["GPU_MHz"].Value).ToList();
                string perte = "";
                // Effet sur les FPS : au plus proportionnel à la fréquence ; en images par seconde, d'après les FPS mesurés à ces moments
                Func<double, double, string> effet = (fc, fref) =>
                {
                    double p = Math.Max(0, 100 * (1 - fc / fref));
                    double? fps = fpsQuand(e => charge(e) && (((ulong)e["GPU_Raisons"].Value) & 0x60) != 0);
                    return fps.HasValue
                        ? $" Effet sur les FPS : au plus ≈ {p:F0} %, soit au plus ≈ {images(fps.Value * (fref / fc - 1))} par seconde en moins ({fps:F0} FPS mesurés à ces moments)."
                        : $" Effet sur les FPS : au plus ≈ {p:F0} % quand le GPU limite les FPS.";
                };
                if (chaud.Count >= 3 && libre.Count >= 1)
                {
                    double fc = Quantile(chaud, 0.5), fl = Quantile(libre, 0.5), p = Math.Max(0, 100 * (1 - fc / fl));
                    perte = $" Perte due à la chaleur : ≈ {p:F0} % de fréquence ({N0(fc)} MHz au lieu de {N0(fl)} MHz à charge égale, mesuré sur {libre.Count} s" + (libre.Count < 3 ? ", à confirmer" : "") + ")." +
                            effet(fc, fl) +
                            (mhzMaxGpu > fl * 1.05 ? $" Sans la chaleur, sa limite de puissance le retiendrait vers {N0(fl)} MHz : les {N0(mhzMaxGpu)} MHz de la puce ne sont pas atteints en pleine charge." : "");
                }
                else if (chaud.Count >= 3 && mhzMaxGpu.HasValue)
                {
                    double fc = Quantile(chaud, 0.5), p = Math.Max(0, 100 * (1 - fc / mhzMaxGpu.Value));
                    perte = $" Perte due à la chaleur : au plus {p:F0} % de fréquence ({N0(fc)} MHz bridé, {N0(mhzMaxGpu)} MHz au maximum de la puce)." + effet(fc, mhzMaxGpu.Value) +
                            " Le GPU n'a jamais tourné chargé sans bridage thermique : sa limite de puissance explique peut-être une partie de l'écart.";
                }
                string c = $"Température max {N0(tmax)} °C. " + (br > 0
                    ? $"Le GPU baisse sa fréquence {br:F0} % du temps ({string.Join(", ", raisons)})." + perte
                    : "Le GPU ne baisse pas sa fréquence : aucune perte due à la chaleur.");
                string lien = !aDesLags ? " Cela baisse les FPS." :
                    parFacteur.TryGetValue("GPU_BRIDE", out var pb) && pb.Item1 <= pb.Item2 + 10 ? " Il est bridé autant hors des lags que pendant : cela baisse les FPS, sans causer les saccades." : " Sans lien net avec les lags.";
                const string faut = "Rien à acheter : le GPU n'atteint pas sa propre vitesse à cause de la chaleur ou de sa limite de puissance. C'est le refroidissement (ou l'alimentation) qu'il faut régler, pas la carte.";
                if (suspect("GPU_BRIDE") || suspect("GPU_CHAUD")) add("GPU : chaleur et limite de puissance", Etat.EnCause, c + " Le bridage coïncide avec les lags.", "Nettoyer les ventilateurs, surélever le portable, refaire la pâte thermique du GPU.", faut);
                else if (br >= 10 || tmax >= Seuils.GpuTempMax) add("GPU : chaleur et limite de puissance", Etat.Attention, c + lien, "Nettoyer ventilateurs et radiateurs, surélever le portable, refaire la pâte thermique du GPU.", null);
                else add("GPU : chaleur et limite de puissance", Etat.Ok, c, null, null);
            }

            // ---------------------------------------------------------------- CPU
            double l3Ko = Materiel.GetNb(s.Mat, "CPU_L3Ko") ?? 0, l2Ko = Materiel.GetNb(s.Mat, "CPU_L2Ko") ?? 0;
            // Cache : compteurs matériels (instructions par cycle, défauts de cache L3 pour 1000 instructions)
            var pmcEchs = echs.Where(e => e["Jeu_IPC"].HasValue && e["Jeu_L3_MPKI"].HasValue).ToList();
            var pmcSat = pmcEchs.Where(e => e.Facteurs.Contains("THREAD_JEU_SATURE")).ToList();
            var pmcBase = pmcSat.Count >= 5 ? pmcSat : pmcEchs;
            double? ipc = pmcBase.Count >= 5 ? pmcBase.Average(e => e["Jeu_IPC"].Value) : (double?)null;
            double? mpki = pmcBase.Count >= 5 ? pmcBase.Average(e => e["Jeu_L3_MPKI"].Value) : (double?)null;
            string natureCpu = ipc == null ? null : mpki >= 5 && ipc < 1.0 ? "MEMOIRE" : mpki <= 2 || ipc >= 1.5 ? "CALCUL" : "MIXTE";
            string l3Cible = l3Ko > 0 ? $"Cache L3 ≥ {Palier(l3Ko / 1024 * 2, PaliersL3):0} Mo (actuel {l3Ko / 1024:0.#} Mo)" : "Cache L3 au moins 2× plus grand";
            bool tousCoeurs = suspect("CPU_SATURE") || temps("CPU_SATURE") >= 20;
            string pasCoeurs = tousCoeurs ? "" : " Plus de cœurs n'aiderait pas : c'est un seul thread qui limite.";
            bool cpuUnEnCause;
            {
                double th = temps("THREAD_JEU_SATURE");
                double? f = facteur("CPU", fr => fr.Cpu);
                double fmax = mhzMax;
                string faut;
                bool ecart = f > FacteurMax;
                bool memoire = natureCpu == "MEMOIRE";
                if (memoire && !ecart) faut = null;   // c'est la carte « cache L2 / L3 » qui porte l'« Il faudrait »
                else if (f == null) faut = $"Fréquence max par cœur > {Mil(fmax)} MHz (écart non chiffrable : pas assez d'images mesurées).{pasCoeurs}";
                else
                {
                    double cible = Math.Ceiling(fmax * f.Value / 100) * 100;
                    faut = ecart ? fautEcartCpu(f.Value, cible, fmax, rapport(fr => fr.Cpu, "CPU"))
                         : cible > 6200
                         ? $"Fréquence max par cœur ≥ {Mil(cible)} MHz à génération égale (mesurée en jeu : {Mil(fmax)} MHz). Aucun processeur n'atteint cette fréquence : seule une génération plus récente, au moins {Math.Ceiling(f.Value * 10) / 10:0.0}× plus rapide par cœur, pourrait suffire. {plafond}"
                         : $"Fréquence max par cœur ≥ {Mil(cible)} MHz (mesurée en jeu : {Mil(fmax)} MHz). {plafond} Chiffre valable à génération égale ; une génération plus récente fait plus de travail par MHz.";
                    if (!ecart) faut += (natureCpu == "MIXTE" ? $" Et {l3Cible}." : "") + pasCoeurs;
                }

                string c = $"Un thread du jeu sature un cœur {th:F0} % du temps.";
                cpuUnEnCause = suspect("THREAD_JEU_SATURE") || (pCpu >= 50 && th >= 10);
                if (cpuUnEnCause)
                {
                    string lien = parFacteur.ContainsKey("THREAD_JEU_SATURE") ? pendantPhrase("THREAD_JEU_SATURE") + "." : c;
                    string pq = lien + (pCpu >= 50 ? $" {pCpu:F0} % des saccades sont des images où le CPU du jeu a calculé longtemps." : "");
                    if (memoire && !ecart)
                        add("Processeur : vitesse d'un cœur", Etat.Attention, pq + "\nLe jeu attend surtout la mémoire : une fréquence plus haute aiderait peu, c'est le cache L3 qui compte (voir « Processeur : cache L2 / L3 »).", null, null);
                    else
                        add("Processeur : vitesse d'un cœur", ecart ? Etat.Attention : Etat.EnCause,
                            pq + (ecart ? "\nLa cause première est le jeu (voir « Le jeu lui-même »)." : ""),
                            null, faut);
                    ecartCpu = ecart;
                }
                else if (peuDeLags && pCpu >= 50)
                    add("Processeur : vitesse d'un cœur", Etat.NonMesurable, c + $" Les {ne} saccade{(ne > 1 ? "s sont des images" : " est une image")} où le calcul du jeu a duré longtemps : il en faut au moins {MinLags} pour juger la vitesse d'un cœur.", null, null);
                else if (attrib && pCpu >= 50 && f.HasValue && cibleMs.HasValue
                         && !(suspect("CPU_SATURE_AUTRES") || suspect("ARRIERE_PLAN") || suspect("DPC") || suspect("CPU_BRIDE") || suspect("RAM") || suspect("CPU_SATURE")))
                {
                    // Saccades = calcul du jeu sur un cœur, sans cœur plein le reste du temps : un cœur plus rapide les raccourcit (au mieux en proportion) ; le jeu en reste la cause première
                    double? r = rapport(fr => fr.Cpu, "CPU");
                    var lourdes = s.Frames.Where(fr => fr.Saccade && fr.Cause == "CPU" && !double.IsNaN(fr.Cpu)).ToList();
                    int a15 = lourdes.Count(fr => fr.Cpu / 1.5 <= cibleMs.Value);
                    bool trop = f > FacteurMax;
                    add("Processeur : vitesse d'un cœur", Etat.Attention,
                        $"{pCpu:F0} % des saccades sont des images où le jeu a calculé longtemps sur le processeur" + (r.HasValue ? $" : 9 sur 10 durent jusqu'à {r:0.#} fois une image normale de {ftMed:F0} ms" : "") + "."
                        + $"\nSur toute la partie, le jeu ne remplit un cœur que {th:F0} % du temps : en temps normal, la vitesse d'un cœur ne le limite pas."
                        + "\nPendant ces pics, c'est un cœur qui calcule : plus rapide, il les raccourcirait (au mieux en proportion de sa vitesse)."
                        + (lourdes.Count >= 3 ? "\nAvec un cœur 1,5 fois plus rapide, " + (a15 == 0 ? $"aucune de ces {lourdes.Count} images lourdes ne descendrait sous {cibleMs:F0} ms" : $"au mieux {a15} de ces {lourdes.Count} images lourdes descendraient sous {cibleMs:F0} ms") + " (1,5 fois une image normale)." : "")
                        + (trop ? $"\nPour 9 sur 10, il en faudrait un {f:0.#} fois plus rapide : plus que ce qu'apporte une mise à niveau raisonnable. La cause première est le jeu (voir « Le jeu lui-même »)." : ""),
                        null, trop ? fautEcartCpu(f.Value, Math.Ceiling(fmax * f.Value / 100) * 100, fmax, r) : faut);
                    ecartCpu = trop;
                }
                else add("Processeur : vitesse d'un cœur", Etat.Ok, c, null, null);
            }
            {
                double br = temps("CPU_BRIDE");
                double? minCharge = Min(echs.Where(e => e["CPU_CoeurMax"] >= 50).Select(e => e["CPU_MHzMaxCoeur"] ?? e["CPU_MHz"]));
                // Perte de fréquence quand il est bridé, sous charge : comparée à la fréquence sous charge sans bridage
                var sousCharge = echs.Where(e => e["CPU_CoeurMax"] >= 50 && (e["CPU_MHzMaxCoeur"] ?? e["CPU_MHz"]).HasValue).ToList();
                var mhzBride = sousCharge.Where(e => e.Facteurs.Contains("CPU_BRIDE")).Select(e => (e["CPU_MHzMaxCoeur"] ?? e["CPU_MHz"]).Value).ToList();
                var mhzLibre = sousCharge.Where(e => !e.Facteurs.Contains("CPU_BRIDE")).Select(e => (e["CPU_MHzMaxCoeur"] ?? e["CPU_MHz"]).Value).ToList();
                bool thermique = echs.Any(e => e.Facteurs.Contains("CPU_BRIDE") && e["Therm_LimitePassivePct"] > 0 && e["Therm_LimitePassivePct"] < 100);
                string raisonCpu = thermique ? "chaleur : limite thermique signalée par Windows" : "chaleur ou limite de puissance : Windows ne dit pas laquelle";
                string pcpu = "";
                if (mhzBride.Count >= 1)
                {
                    double fb = Quantile(mhzBride, 0.5), fl = mhzLibre.Count >= 3 ? Quantile(mhzLibre, 0.5) : mhzMax, p = Math.Max(0, 100 * (1 - fb / fl));
                    double? fps = fpsQuand(e => e["CPU_CoeurMax"] >= 50 && e.Facteurs.Contains("CPU_BRIDE"));
                    pcpu = $". Perte : ≈ {p:F0} % de fréquence ({N0(fb)} MHz sous charge au lieu de {N0(fl)} MHz)." +
                           (fps.HasValue ? $" Effet sur les FPS quand le processeur les limite : au plus ≈ {p:F0} %, soit au plus ≈ {images(fps.Value * (fl / fb - 1))} par seconde en moins ({fps:F0} FPS mesurés à ces moments)." : "");
                }
                string c = br > 0
                    ? $"Bridé {br:F0} % du temps ({raisonCpu})" + (pcpu.Length > 0 ? pcpu : ".")
                    : N0(minCharge ?? mhzMax) == N0(mhzMax) ? $"Jamais bridé : sous charge, {N0(mhzMax)} MHz pendant toute la partie, aucune perte due à la chaleur."
                    : $"Jamais bridé : sous charge, entre {N0(minCharge ?? mhzMax)} et {N0(mhzMax)} MHz pendant toute la partie, aucune perte due à la chaleur.";
                const string faut = "Rien à acheter : le processeur n'atteint pas sa propre fréquence à cause de la chaleur ou de ses limites de puissance. C'est le refroidissement ou les réglages qu'il faut corriger, pas le processeur.";
                if (suspect("CPU_BRIDE")) add("Processeur : bridage (chaleur / puissance)", Etat.EnCause, c + " Le bridage coïncide avec les lags.", "Ventilation, pâte thermique, mode d'alimentation, limites PL1/PL2 du BIOS.", faut);
                else if (br >= 10) add("Processeur : bridage (chaleur / puissance)", Etat.Attention, c, "Vérifier refroidissement et mode d'alimentation.", null);
                else add("Processeur : bridage (chaleur / puissance)", Etat.Ok, c, null, null);
            }
            {
                // Seul le processeur rempli par le jeu compte ; rempli par d'autres programmes, c'est la carte « Programmes en arrière-plan ».
                double sat = temps("CPU_SATURE"), satAutres = temps("CPU_SATURE_AUTRES");
                int thr = (int)(Materiel.GetNb(s.Mat, "CPU_Threads") ?? Environment.ProcessorCount);
                int coeurs = (int)(Materiel.GetNb(s.Mat, "CPU_Coeurs") ?? thr);
                // Demande du jeu : charge totale quand aucun autre programme ne pèse, sinon charge du jeu seul
                var tot = echs.Where(e => e["CPU_Total"].HasValue && !e.Facteurs.Contains("ARRIERE_PLAN")).Select(e => e["CPU_Total"].Value).ToList();
                if (tot.Count < 5) tot = echs.Where(e => e["Jeu_CPU"].HasValue).Select(e => e["Jeu_CPU"].Value).ToList();
                double dem = tot.Count > 0 ? Quantile(tot, 0.95) * thr / 100 : thr;
                int besoin = (int)Math.Ceiling(dem * 1.3);
                if (besoin <= thr) besoin = thr + 2;
                if (besoin % 2 == 1) besoin++;
                string faut = $"Threads ≥ {besoin}, avec au moins {coeurs} cœurs physiques (actuel {coeurs} cœurs / {thr} threads)" + (sat >= 50 ? ". C'est un minimum : le CPU était plein, la demande réelle peut être plus haute." : ".");
                string c = $"{coeurs} cœurs / {thr} threads. " + (sat >= 0.5 ? $"Le jeu les a remplis à plus de {Seuils.CpuSature:F0} % pendant {sat:F0} % du temps." : $"Le jeu ne les a jamais remplis à plus de {Seuils.CpuSature:F0} %.");
                if (satAutres >= 1)
                {
                    double? jeuAlors = Moy(echs.Where(e => e.Facteurs.Contains("CPU_SATURE_AUTRES")).Select(e => e["Jeu_CPU"]));
                    c += $" Ils ont aussi été pleins {satAutres:F0} % du temps à cause d'autres programmes" + (jeuAlors.HasValue ? $" (le jeu n'en prenait alors que {jeuAlors:F0} %)" : "") + " : voir « Programmes en arrière-plan ».";
                }
                if (suspect("CPU_SATURE")) add("Processeur : nombre de cœurs", Etat.EnCause, c + " " + pendantPhrase("CPU_SATURE") + ".", null, faut);
                else if (sat >= 20) add("Processeur : nombre de cœurs", Etat.Attention, c + " Sans lien net avec les lags.", null, null);
                else add("Processeur : nombre de cœurs", Etat.Ok, c, null, null);
            }
            {
                string taille = $"L2 {(l2Ko > 0 ? (l2Ko / 1024).ToString("0.#", IC) + " Mo" : "?")}, L3 {(l3Ko > 0 ? (l3Ko / 1024).ToString("0.#", IC) + " Mo" : "?")}.";
                string pmcEtat = Materiel.Get(s.Mat, "PMC_Etat");
                if (ipc == null)
                    add("Processeur : cache L2 / L3", Etat.NonMesurable, taille + " Défauts de cache non mesurés" + (pmcEtat != null && pmcEtat != "actif" ? " (" + pmcEtat + ")." : "."), null, null);
                else
                {
                    string c = taille + $" Le jeu fait {ipc:F2} instruction par cycle et rate le cache L3 {mpki:F1} fois pour 1000 instructions. (Le L2 ne se mesure pas séparément ; c'est le L3 qui différencie les processeurs en jeu.)";
                    if (natureCpu == "MEMOIRE" && cpuUnEnCause && !ecartCpu) add("Processeur : cache L2 / L3", Etat.EnCause, c + " Le processeur passe beaucoup de temps à attendre la mémoire : un cache L3 plus grand réduit ces attentes.", null, l3Cible + ".");
                    else if (natureCpu == "MEMOIRE") add("Processeur : cache L2 / L3", Etat.Ok, c + " Le jeu sollicite beaucoup la mémoire, sans que cela cause les lags.", null, null);
                    else add("Processeur : cache L2 / L3", Etat.Ok, c + (natureCpu == "CALCUL" ? " Le cache suffit." : ""), null, null);
                }
            }

            // ---------------------------------------------------------------- RAM
            {
                double? tot = Materiel.GetNb(s.Mat, "RAM_TotalMo"), mods = Materiel.GetNb(s.Mat, "RAM_Modules");
                double? eng = max("RAM_EngageeMB"), dispoMin = Min(echs.Select(e => e["RAM_DispoMB"]));
                double? utilise = eng ?? (tot.HasValue && dispoMin.HasValue ? tot - dispoMin : null);
                var paliers = new double[] { 8, 12, 16, 24, 32, 48, 64, 96, 128 };
                double cible = utilise.HasValue ? Palier(utilise.Value * 1.1 / 1024, paliers) : 0;
                if (tot.HasValue && cible <= tot.Value / 1024) cible = Palier(tot.Value / 1024 + 1, paliers);
                string mesure = eng.HasValue ? $"mémoire demandée par Windows et les programmes : jusqu'à {Go(eng.Value)}" : utilise.HasValue ? $"mémoire utilisée : jusqu'à {Go(utilise.Value)}" : null;
                string faut = $"RAM ≥ {cible:0} Go" + (mesure != null ? $" ({mesure})" : "") + ", en 2 modules identiques (double canal).";
                string c = $"RAM {(tot.HasValue ? Go(tot.Value) : "?")}" + (Materiel.Get(s.Mat, "RAM_Detail") != null ? $" ({Materiel.Get(s.Mat, "RAM_Detail")})" : "") + $", au minimum {N0(dispoMin)} Mo libres.";
                if (suspect("RAM")) add("Mémoire vive (RAM)", Etat.EnCause, c + " La RAM manque au moment des lags (moins de " + Seuils.RamDispoMB.ToString("F0", IC) + $" Mo libres, ou Windows relit des pages sur le disque alors que la RAM libre est sous {Seuils.RamDispoPct:F0} %). " + pendantPhrase("RAM") + ".", "Fermer navigateur et applications lourdes.", faut);
                else if (mods == 1) add("Mémoire vive (RAM)", Etat.Attention, c + " Un seul module : simple canal, bande passante divisée par deux. Pas lié aux lags d'après les mesures.", null, $"2 modules identiques (double canal), {(tot.HasValue ? Go(tot.Value) : "la même quantité")} au total ou plus.");
                else if (temps("RAM") >= 10) add("Mémoire vive (RAM)", Etat.Attention, c + $" La RAM manque {temps("RAM"):F0} % du temps, sans lien net avec les lags.", "Fermer les applications lourdes pendant le jeu.", null);
                else add("Mémoire vive (RAM)", Etat.Ok, c, null, null);
            }

            // ---------------------------------------------------------------- Disque
            {
                string type = Materiel.Get(s.Mat, "Disque_Type"), nom = Materiel.Get(s.Mat, "Disque_Nom"), lect = Materiel.Get(s.Mat, "Jeu_Lecteur");
                string quoi = type == "HDD" ? "disque dur (HDD)" : type == "SSD" ? "SSD" + (Materiel.Get(s.Mat, "Disque_Bus") == "NVMe" ? " NVMe" : "") : "type de disque inconnu";
                string c = $"Jeu sur le disque {(lect ?? "?").TrimEnd(':')} : {quoi}{(nom != null ? " (" + nom + ")" : "")}.";
                bool suspDisque = suspect("DISQUE"), suspLecture = suspect("LECTURE_JEU");
                // Au moment de chaque lag : l'échantillon où le disque du jeu est le plus actif, et la pire latence
                var pics = new List<Echantillon>(); var lats = new List<double>();
                foreach (var t in instants)
                {
                    var fen = echs.Where(x => x.T >= t - 2 && x.T <= t + 1).ToList();
                    var e = fen.Where(x => x["DJ_LectIOPS"].HasValue || x["DJ_EcrIOPS"].HasValue)
                               .OrderByDescending(x => (x["DJ_LectIOPS"] ?? 0) + (x["DJ_EcrIOPS"] ?? 0)).FirstOrDefault();
                    if (e != null && (e["DJ_LectIOPS"] ?? 0) + (e["DJ_EcrIOPS"] ?? 0) > 5) pics.Add(e);
                    var l = Max(fen.Select(x => x["DisqueJeu_LatenceMs"] ?? x["Disque_LatenceMs"]));
                    if (l.HasValue) lats.Add(l.Value);
                }
                double? latLag = lats.Count > 0 ? lats.Average() : (double?)null;
                string spec = null; bool autreProg = false;
                if (pics.Count >= 2)
                {
                    double rI = pics.Average(e => e["DJ_LectIOPS"] ?? 0), wI = pics.Average(e => e["DJ_EcrIOPS"] ?? 0);
                    double rM = pics.Average(e => e["DJ_LectMBs"] ?? 0), wM = pics.Average(e => e["DJ_EcrMBs"] ?? 0);
                    double rIx = pics.Max(e => e["DJ_LectIOPS"] ?? 0), wIx = pics.Max(e => e["DJ_EcrIOPS"] ?? 0), rMx = pics.Max(e => e["DJ_LectMBs"] ?? 0), wMx = pics.Max(e => e["DJ_EcrMBs"] ?? 0);
                    double? latL = Moy(pics.Select(e => e["DJ_LatLectMs"])), latE = Moy(pics.Select(e => e["DJ_LatEcrMs"]));
                    bool lecture = rM + rI / 256 >= wM + wI / 256;
                    double iops = lecture ? rI : wI, mbs = lecture ? rM : wM;
                    double blocKo = iops > 0 ? mbs * 1024 / iops : 0;
                    bool aleatoire = blocKo <= 64;
                    double jeu = lecture ? pics.Average(e => e["Jeu_LectureMBs"] ?? 0) : pics.Average(e => e["Jeu_EcritureMBs"] ?? 0);
                    double partJeu = mbs > 0.1 ? Math.Min(100, 100 * jeu / mbs) : 0;
                    autreProg = partJeu < 50;
                    if ((lecture ? latL : latE).HasValue) latLag = lecture ? latL : latE;
                    string sens = lecture ? "lecture" : "écriture";
                    c += $" Pendant les lags : {sens} {(aleatoire ? "aléatoire" : "séquentielle")} (blocs de {blocKo:F0} Ko), {Mil(iops)} opérations/s, {mbs:F0} Mo/s, latence {Outils.F(lecture ? latL : latE, 1)} ms ; le jeu en fait {partJeu:F0} %.";
                    spec = aleatoire ? $"{(lecture ? "lecture" : "écriture")} aléatoire 4K ≥ {Mil(Rond(2 * (lecture ? rIx : wIx)))} IOPS, SSD NVMe avec cache DRAM"
                                     : $"{(lecture ? "lecture" : "écriture")} séquentielle ≥ {Mil(Rond(2 * (lecture ? rMx : wMx)))} Mo/s" + (lecture ? "" : " tenue dans la durée (SSD avec cache DRAM)");
                }
                const double LatSsdMs = 5;   // un SSD sain répond en moins de 1 ms ; au-delà de 5 ms au moment des lags, il peine
                Func<string, string> maj = x => char.ToUpper(x[0]) + x.Substring(1);
                if (type == "HDD")
                {
                    const string faut = "Un SSD, n'importe lequel : un SSD SATA fait environ 100 fois plus d'accès aléatoires par seconde qu'un disque dur.";
                    if (suspDisque) add("Disque (HDD / SSD)", Etat.EnCause, c + " Le disque est saturé ou lent au moment des lags.", "Installer le jeu sur un SSD.", faut);
                    else add("Disque (HDD / SSD)", Etat.Attention, c + (suspLecture ? " Le jeu lit des données au moment des lags, sans que le disque soit saturé." : " Pas en cause pendant cette partie.") + " Un HDD cause souvent des saccades aux chargements.", "Installer le jeu sur un SSD.", faut);
                }
                else if (suspDisque && autreProg)
                    add("Disque (HDD / SSD)", Etat.EnCause, c + " Le disque est occupé au moment des lags, surtout par un autre programme que le jeu.", "Vérifier antivirus, indexation, mises à jour en arrière-plan.", "Rien à acheter : c'est un autre programme qui occupe le disque (antivirus, mise à jour, indexation).");
                else if (suspDisque && (latLag == null || latLag >= LatSsdMs))
                {
                    string faut = latLag.HasValue
                        ? $"Rien à acheter d'abord : un SSD sain répond en moins de 1 ms, celui-ci a mis {latLag:F1} ms. Vérifier l'espace libre (garder plus de 15 %), la température et la santé du SSD (CrystalDiskInfo)." + (spec != null ? $" S'il faut le remplacer : {spec}." : "")
                        : (spec != null ? maj(spec) + "." : "Un disque plus rapide (type d'accès non mesuré).");
                    add("Disque (HDD / SSD)", Etat.EnCause, c + " Le disque est saturé ou lent au moment des lags.", "Vérifier antivirus, indexation, mises à jour en arrière-plan.", faut);
                }
                else if (suspDisque || suspLecture)
                    add("Disque (HDD / SSD)", Etat.Ok, c + $" Il travaille au moment des lags mais répond vite (latence {Outils.F(latLag, 1)} ms) : il suit.", null, null);
                else add("Disque (HDD / SSD)", Etat.Ok, c, null, null);
            }

            // ---------------------------------------------------------------- Réglages (rien à acheter)
            {
                // Pilotes mesurés un par un (DPC / interruptions) : le plus long d'un coup, et celui qui prend le plus de temps
                var bilans = PilotesDpc.Relire(s.Mat);
                Func<string, string> desc = nom => { var b = bilans.FirstOrDefault(x => string.Equals(x.Nom, nom, StringComparison.OrdinalIgnoreCase)); return b?.Description ?? ""; };
                Func<string, string> qui = nom => { var i = InfoPilote(nom, desc(nom)); return $"{nom} ({i[0]})"; };
                bool mesureParPilote = echs.Any(e => e["DPC_MaxUs"].HasValue);
                string etatDpc = Materiel.Get(s.Mat, "DPC_Etat");
                // Au moment de chaque lag (de -2 s à +1 s) : le pilote le plus long d'un coup et le plus chargé
                var enTeteLong = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); var maxLong = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                var enTeteCharge = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); var maxCharge = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                int lagsMesures = 0;
                foreach (var t in instants)
                {
                    var fen = echs.Where(x => x.T >= t - 2 && x.T <= t + 1 && x["DPC_MaxUs"].HasValue).ToList();
                    if (fen.Count == 0) continue;
                    lagsMesures++;
                    var l = fen.Where(x => Nomme(x.DPC_Pilote)).OrderByDescending(x => x["DPC_MaxUs"]).FirstOrDefault();
                    if (l != null) { enTeteLong.TryGetValue(l.DPC_Pilote, out int n1); enTeteLong[l.DPC_Pilote] = n1 + 1; maxLong[l.DPC_Pilote] = Math.Max(maxLong.TryGetValue(l.DPC_Pilote, out var m1) ? m1 : 0, l["DPC_MaxUs"].Value); }
                    var c2 = fen.Where(x => Nomme(x.DPC_PiloteCharge) && x["DPC_PiloteChargeMs"].HasValue).OrderByDescending(x => x["DPC_PiloteChargeMs"]).FirstOrDefault();
                    if (c2 != null) { enTeteCharge.TryGetValue(c2.DPC_PiloteCharge, out int n2); enTeteCharge[c2.DPC_PiloteCharge] = n2 + 1; maxCharge[c2.DPC_PiloteCharge] = Math.Max(maxCharge.TryGetValue(c2.DPC_PiloteCharge, out var m2) ? m2 : 0, c2["DPC_PiloteChargeMs"].Value); }
                }
                string pLong = enTeteLong.OrderByDescending(x => x.Value).ThenByDescending(x => maxLong[x.Key]).Select(x => x.Key).FirstOrDefault();
                string pCharge = enTeteCharge.OrderByDescending(x => x.Value).ThenByDescending(x => maxCharge[x.Key]).Select(x => x.Key).FirstOrDefault();
                // Ce qui a déclenché le facteur au moment des lags : une exécution longue, ou un cœur occupé par les pilotes
                int lagsLongs = instants.Count(t => echs.Any(x => x.T >= t - 2 && x.T <= t + 1 && x["DPC_MaxUs"] >= Seuils.DpcLongUs));
                // Part d'un cœur prise par les pilotes : mesure par cœur, sinon total tous cœurs (borne haute), sinon compteur Windows
                Func<Echantillon, double?> charge = x => x["DPC_CoeurPct"] ?? (x["DPC_TotalMs"].HasValue ? x["DPC_TotalMs"] / 10 : x["CPU_DPC_CoeurMax"]);
                int lagsCharge = instants.Count(t => echs.Any(x => x.T >= t - 2 && x.T <= t + 1 && charge(x) >= Seuils.DpcCoeur));
                string fautif = lagsLongs >= lagsCharge ? (pLong ?? pCharge) : (pCharge ?? pLong);
                var plusLongPartie = bilans.Where(b => Nomme(b.Nom)).OrderByDescending(b => b.MaxUs).FirstOrDefault();

                double? coeurMax = max("DPC_CoeurPct"), totMax = max("DPC_TotalMs");
                string c = mesureParPilote
                    ? (plusLongPartie != null ? $"Pilote le plus long d'un coup : {qui(plusLongPartie.Nom)}, {Ms(plusLongPartie.MaxUs)} ms." : $"Exécution de pilote la plus longue : {Ms(max("DPC_MaxUs") ?? 0)} ms.") +
                      (coeurMax.HasValue ? $" Les pilotes ont occupé au plus {coeurMax.Value.ToString("0.#", IC)} % d'un cœur." : totMax.HasValue ? $" Les pilotes ont pris au plus {N0(totMax)} ms par seconde, tous cœurs confondus." : "") +
                      $" Seuils ({PilotesDpc.LongMs:F0} ms d'un coup, {Seuils.DpcCoeur:F0} % d'un cœur) " + (temps("DPC") > 0 ? $"dépassés {temps("DPC"):F0} % du temps." : "jamais dépassés.")
                    : $"Compteur de Windows (approximatif, pilotes non identifiés) : les pilotes prennent plus de {Seuils.DpcCoeur:F0} % d'un cœur pendant {temps("DPC"):F0} % du temps.";
                string detailLags = "";
                if (pLong != null) detailLags += $" Au moment des lags, le pilote le plus long d'un coup est {qui(pLong)} : jusqu'à {Ms(maxLong[pLong])} ms, en tête pour {enTeteLong[pLong]} lag{(enTeteLong[pLong] > 1 ? "s" : "")} sur {lagsMesures}.";
                if (pCharge != null && !string.Equals(pCharge, pLong, StringComparison.OrdinalIgnoreCase))
                    detailLags += $" Celui qui prend le plus de temps au total est {qui(pCharge)} : jusqu'à {Ms(maxCharge[pCharge] * 1000)} ms par seconde.";
                string nonMesure = !mesureParPilote ? " Mesure pilote par pilote " + (etatDpc ?? "non faite pendant cette partie") + "." :
                                   (etatDpc ?? "").Contains("masque") ? " Windows masque l'adresse des pilotes : durées mesurées, pilotes non nommés." : "";
                const string conseilGeneral = "Mettre à jour les pilotes réseau, Wi-Fi, audio, chipset et le BIOS.";
                if (suspect("DPC") && mesureParPilote)
                {
                    if (fautif != null)
                    {
                        var i = InfoPilote(fautif, desc(fautif));
                        add("Pilote " + fautif, Etat.EnCause, c + " " + pendantPhrase("DPC") + "." + detailLags, i[1], $"Rien à acheter : corriger le pilote {fautif} ({i[0]}).");
                    }
                    else add("Pilotes (DPC)", Etat.EnCause, c + " " + pendantPhrase("DPC") + "." + nonMesure, conseilGeneral, "Rien à acheter : mettre à jour ou désactiver le pilote fautif (non identifié pendant cette partie).");
                }
                else if (suspect("DPC"))
                    add("Pilotes (DPC)", Etat.Attention, c + " " + pendantPhrase("DPC") + "." + nonMesure + " Mesure trop approximative pour conclure.", conseilGeneral, null);
                else if (temps("DPC") >= 5)
                {
                    string p = fautif ?? plusLongPartie?.Nom;
                    add("Pilotes (DPC)", Etat.Attention, c + (fautif != null ? detailLags : "") + nonMesure + " Sans lien net avec les lags.", p != null ? InfoPilote(p, desc(p))[1] : conseilGeneral, null);
                }
                else add("Pilotes (DPC)", Etat.Ok, c + nonMesure, null, null);
            }
            {
                // Programmes hors jeu sur toute la partie, et au moment des lags
                var progs = Programmes(echs);
                var gros = progs.Where(x => x.Value[1] >= Seuils.ArrierePlan || x.Value[0] >= 5).OrderByDescending(x => x.Value[2]).Take(5).ToList();
                string listeProgs = string.Join("\n", gros.Select(x => $"– {x.Key} : jusqu'à {x.Value[1]:F0} %" + (x.Value[0] > 0 ? $", {Duree(x.Value[0] * dtMoy)} au-dessus de 5 %" : "")));
                var auxLags = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var t in instants)
                    foreach (var nom in Programmes(echs.Where(x => x.T >= t - 1 && x.T <= t + 1)).Where(x => x.Value[1] >= 5).Select(x => x.Key))
                    { auxLags.TryGetValue(nom, out int k); auxLags[nom] = k + 1; }
                string pendantLags = auxLags.Count > 0 ? "\nPrésents au moment des lags : " + string.Join(", ", auxLags.OrderByDescending(x => x.Value).Take(4).Select((x, j) => $"{x.Key} pendant {x.Value}" + (j == 0 ? $" lags sur {nbLags}" : ""))) + "." : "";
                double satAutres = temps("CPU_SATURE_AUTRES");
                string c = gros.Count > 0 ? "Programmes qui ont pris du processeur pendant la partie (% du processeur entier) :\n" + listeProgs : $"Aucun programme n'a pris plus de {Seuils.ArrierePlan:F0} % du processeur pendant la partie.";
                if (satAutres >= 1)
                {
                    double? jeuAlors = Moy(echs.Where(e => e.Facteurs.Contains("CPU_SATURE_AUTRES")).Select(e => e["Jeu_CPU"]));
                    c += $"\nIls ont rempli le processeur (plus de {Seuils.CpuSature:F0} %) pendant {satAutres:F0} % de la partie" + (jeuAlors.HasValue ? $" ; le jeu n'en avait alors que {jeuAlors:F0} %." : ".");
                }
                // Images ralenties (au moins 1,6 fois le temps habituel) pendant que d'autres programmes remplissent le processeur, et le reste du temps
                bool ralenti = false;
                if (framesOk && satAutres >= 1)
                {
                    var normales = s.Frames.Where(f => !f.Saccade && f.Ft > 0).Select(f => f.Ft).ToList();
                    if (normales.Count >= 50)
                    {
                        double hab = Quantile(normales, 0.5), seuil = 1.6 * hab;
                        var tEch = echs.Select(e => e.T).ToArray();
                        double tOcc = 0, tAutre = 0; int nOcc = 0, nAutre = 0;
                        for (int i = 1; i < n; i++)
                        {
                            double a = tEch[i - 1], b = tEch[i];
                            int k = s.Frames.Count(f => f.T > a && f.T <= b && f.Ft >= seuil);
                            if (echs[i].Facteurs.Contains("CPU_SATURE_AUTRES")) { tOcc += b - a; nOcc += k; } else { tAutre += b - a; nAutre += k; }
                        }
                        double rOcc = tOcc > 0 ? nOcc / tOcc : 0, rAutre = tAutre > 0 ? nAutre / tAutre : 0;
                        if (nOcc >= 5 && rOcc >= 3 * rAutre)
                        {
                            ralenti = true;
                            c += $"\nPendant ces {Duree(tOcc)}, {nOcc} images ont duré plus de {seuil:F0} ms (1,6 fois l'habituel, {hab:F0} ms), contre {nAutre} pendant les {Duree(tAutre)} restantes. C'est moins qu'une saccade, mais cela peut se ressentir.";
                        }
                    }
                }
                string fermer = gros.Count > 0 ? $"Fermer pendant le jeu : {string.Join(", ", gros.Select(x => x.Key).Take(4))}." : "Fermer les programmes inutiles pendant le jeu.";
                if (suspect("ARRIERE_PLAN") || suspect("CPU_SATURE_AUTRES"))
                    add("Programmes en arrière-plan", Etat.EnCause, c + pendantLags + "\n" + pendantPhrase(suspect("CPU_SATURE_AUTRES") ? "CPU_SATURE_AUTRES" : "ARRIERE_PLAN") + ".", fermer, "Rien à acheter : fermer ces programmes pendant le jeu.");
                else if (temps("ARRIERE_PLAN") >= 10 || ralenti) add("Programmes en arrière-plan", Etat.Attention, c + pendantLags, fermer, null);
                else add("Programmes en arrière-plan", Etat.Ok, c, null, null);
            }
            {
                double bat = temps("BATTERIE");
                string plan = Materiel.Get(s.Mat, "Alim_Plan");
                bool eco = plan != null && (plan.IndexOf("conom", StringComparison.OrdinalIgnoreCase) >= 0 || plan.IndexOf("saver", StringComparison.OrdinalIgnoreCase) >= 0);
                string c = (bat > 0 ? $"Sur batterie {bat:F0} % du temps. " : "") + (plan != null ? $"Mode « {plan} »." : "");
                if (suspect("BATTERIE") || bat >= 50) add("Alimentation", Etat.EnCause, c, "Brancher le chargeur : sur batterie, CPU et GPU sont bridés.", "Rien à acheter.");
                else if (bat > 0 || eco) add("Alimentation", Etat.Attention, c, eco ? "Passer en mode « Performances élevées »." : "Jouer sur secteur.", null);
                else add("Alimentation", Etat.Ok, c.Length > 0 ? c : "Sur secteur.", null, null);
            }
            // Si la VRAM déborde, les images lourdes du GPU viennent du débordement : la puissance de calcul ne peut pas être jugée
            var cVram = liste.First(x => x.Nom == "GPU : quantité de VRAM");
            var cCalc = liste.First(x => x.Nom == "GPU : puissance de calcul");
            if (cVram.Etat == Etat.EnCause && (cCalc.Etat == Etat.EnCause || ecartGpu))
            {
                cCalc.Etat = Etat.Attention;
                cCalc.Constat += " Mais la VRAM déborde en même temps, ce qui ralentit fortement le GPU.";
                cCalc.IlFaudrait = "À juger après avoir réglé la VRAM : avec assez de VRAM, la puissance actuelle peut suffire.";
                cCalc.Conseil = null;
                ecartGpu = false;
            }

            // ---------------------------------------------------------------- Le jeu
            {
                bool causeSysteme = liste.Any(x => x.Etat == Etat.EnCause);
                // Lags qui arrivent sans aucun des facteurs des pièces mises en cause : à-coups du jeu lui-même
                var fCause = new HashSet<string>();
                bool tousConnus = true;
                foreach (var x in liste.Where(x => x.Etat == Etat.EnCause))
                {
                    if (x.Nom == "Programmes en arrière-plan") { fCause.Add("ARRIERE_PLAN"); fCause.Add("CPU_SATURE_AUTRES"); }
                    else if (x.Nom == "Processeur : nombre de cœurs") fCause.Add("CPU_SATURE");
                    else if (x.Nom == "Processeur : vitesse d'un cœur" || x.Nom == "Processeur : cache L2 / L3") { fCause.Add("THREAD_JEU_SATURE"); fCause.Add("CPU_SATURE"); }
                    else if (x.Nom.StartsWith("Pilote")) fCause.Add("DPC");
                    else if (x.Nom == "Mémoire vive (RAM)") fCause.Add("RAM");
                    else if (x.Nom == "Disque (HDD / SSD)") { fCause.Add("DISQUE"); fCause.Add("LECTURE_JEU"); }
                    else if (x.Nom == "GPU : quantité de VRAM") { fCause.Add("VRAM_DEBORDE"); fCause.Add("VRAM_PLEINE"); }
                    else if (x.Nom == "GPU : puissance de calcul") fCause.Add("GPU_SATURE");
                    else if (x.Nom == "GPU : bande passante mémoire") fCause.Add("GPU_BANDE_PASSANTE");
                    else if (x.Nom == "GPU : chaleur et limite de puissance") { fCause.Add("GPU_BRIDE"); fCause.Add("GPU_CHAUD"); fCause.Add("GPU_LIMITE_PUISSANCE"); }
                    else if (x.Nom == "Processeur : bridage (chaleur / puissance)") fCause.Add("CPU_BRIDE");
                    else if (x.Nom == "Alimentation") fCause.Add("BATTERIE");
                    else tousConnus = false;
                }
                int nonExpl = 0, lectJeu = 0, debut = 0;
                var quandNonExpl = new List<string>();
                // Facteurs venant du PC (hors jeu) : s'il n'y en a aucun au moment d'un lag, le jeu est seul en cause, par élimination
                var facteursPc = new HashSet<string> { "CPU_SATURE", "CPU_SATURE_AUTRES", "ARRIERE_PLAN", "DPC", "RAM", "DISQUE", "CPU_BRIDE", "VRAM_DEBORDE", "BATTERIE" };
                int elim = 0;
                double t0 = n > 0 ? echs[0].T : 0;
                if (causeSysteme && tousConnus)
                    foreach (var t in instants)
                    {
                        var fen = echs.Where(x => x.T >= t - 1 && x.T <= t + 1).ToList();
                        if (fen.Count == 0 || fen.Any(x => x.Facteurs.Any(fCause.Contains))) continue;
                        nonExpl++;
                        if (!fen.Any(x => x.Facteurs.Any(facteursPc.Contains))) elim++;
                        if (quandNonExpl.Count < 6) quandNonExpl.Add(Duree(t));
                        if (fen.Any(x => x.Facteurs.Contains("LECTURE_JEU"))) lectJeu++;
                        if (t - t0 <= 60) debut++;
                    }
                bool jeuAussi = !peuDeLags && nonExpl >= MinLags;
                double lectHors = parFacteur.TryGetValue("LECTURE_JEU", out var pl) ? pl.Item2 : 0;
                bool lectNette = nonExpl > 0 && 100.0 * lectJeu / nonExpl >= 1.5 * lectHors + 5;
                string quiLect = nonExpl == 1 ? "À ce moment" : lectJeu == nonExpl ? "Pendant chacun" : lectJeu == 1 ? "Pendant l'un d'entre eux" : $"Pendant {lectJeu} d'entre eux";
                string phraseLect = lectJeu == 0 ? "" : lectNette
                    ? $"\n{quiLect}, le jeu lisait beaucoup le disque (plus de {Seuils.LectureJeuMBs:F0} Mo/s), contre {lectHors:F0} % du reste du temps : chargement de zone ou de données."
                    : $"\n{quiLect}, le jeu lisait le disque (plus de {Seuils.LectureJeuMBs:F0} Mo/s), mais il le lisait aussi pendant {lectHors:F0} % du reste du temps : la lecture ne {(nonExpl == 1 ? "l'explique" : "les explique")} pas.";
                string quand = " (à " + string.Join(", ", quandNonExpl) + (nonExpl > quandNonExpl.Count ? "…" : "") + ")";
                string texteJeu = $"{nonExpl} lags sur {nbLags}{quand} arrivent sans aucune des causes signalées plus haut : ce sont des à-coups du jeu lui-même."
                    + phraseLect
                    + (debut > 0 ? "\n" + (debut == nonExpl ? "Tous arrivent" : debut == 1 ? "L'un d'entre eux arrive" : $"{debut} d'entre eux arrivent") + " dans la première minute de la partie." : "");
                string conseilJeu = null;
                // Lags pendant que le jeu charge des données : SSD rapide → c'est le traitement par le jeu, pas le disque
                string chargement = "", conseilCharge = null;
                if (suspect("LECTURE_JEU"))
                {
                    var fenL = instants.SelectMany(t => echs.Where(x => x.T >= t - 1 && x.T <= t + 1)).ToList();
                    double? lectMax = Max(fenL.Select(x => x["Jeu_LectureMBs"])), latMax = Max(fenL.Select(x => x["DJ_LatLectMs"] ?? x["DisqueJeu_LatenceMs"]));
                    chargement = $"\nElles arrivent pendant que le jeu charge des données : il lit plus de {Seuils.LectureJeuMBs:F0} Mo/s pendant {parFacteur["LECTURE_JEU"].Item1:F0} % des lags, contre {parFacteur["LECTURE_JEU"].Item2:F0} % du reste du temps"
                        + (lectMax.HasValue ? $" (jusqu'à {lectMax:F0} Mo/s)." : ".")
                        + (latMax.HasValue && latMax < 5 ? $"\nLe disque répond vite à ces moments (latence {Outils.F(latMax, 1)} ms au plus) : ce n'est pas lui qui freine, c'est le jeu qui traite ces données (chargement en cours de partie)." : "");
                    
                }
                const string fautCharge = "Aucune pièce à changer d'après les mesures : ce sont des à-coups de chargement du jeu. Mettre à jour le jeu et le pilote graphique.";
                const string faut = "Aucune pièce à changer d'après les mesures. Mettre à jour le jeu et le pilote graphique, laisser finir la compilation des shaders, vider le cache de shaders. Le réseau n'est pas mesuré : pour un jeu en ligne, vérifier aussi la connexion.";
                if (!aDesLags)
                {
                    if (framesOk) add("Le jeu lui-même", Etat.Ok, "Aucune saccade détectée pendant la partie.", null, null);
                    else add("Le jeu lui-même", Etat.NonMesurable, "Aucun lag mesuré ni signalé.", null, null);
                }
                else if (ecartGpu || ecartCpu)
                {
                    int premMin = instants.Count(t => t - t0 <= 60);
                    add("Le jeu lui-même", Etat.EnCause, $"Les saccades sont des images bien plus lourdes qu'une image normale ({(ecartGpu ? "travail du GPU" : "")}{(ecartGpu && ecartCpu ? " et " : "")}{(ecartCpu ? "calcul du CPU" : "")}) : des pics produits par le jeu, qu'une mise à niveau raisonnable n'absorbe pas." + chargement
                        + (premMin >= 2 ? $"\n{premMin} des {nbLags} lags arrivent dans la première minute de la partie." : ""), conseilCharge, chargement.Length > 0 ? fautCharge : faut);
                }
                else if (attrib && pCpu + pAtt >= 50 && !causeSysteme)
                    add("Le jeu lui-même", Etat.EnCause, $"{pCpu + pAtt:F0} % des saccades viennent du jeu (calcul ou attente interne) sans qu'aucune pièce mesurée soit en cause." + chargement, conseilCharge, chargement.Length > 0 ? fautCharge : faut);
                else if (!causeSysteme)
                    add("Le jeu lui-même", Etat.EnCause, "Aucune pièce du PC ne se distingue pendant les lags : la cause la plus probable est le jeu (moteur, chargements, shaders) ou le réseau (non mesuré)." + chargement, conseilCharge, chargement.Length > 0 ? fautCharge : faut);
                else if (jeuAussi && nonExpl >= 0.25 * nbLags) add("Le jeu lui-même", Etat.EnCause, texteJeu, conseilJeu, $"Pour ces {nonExpl} lags, aucune pièce à changer." + faut.Substring(faut.IndexOf('.') + 1));
                else if (jeuAussi) add("Le jeu lui-même", Etat.Attention, texteJeu + "\nC'est une minorité des lags : la cause principale est celle signalée plus haut.", conseilJeu, null);
                else if (nonExpl > 0)
                {
                    bool parElim = elim == nonExpl;
                    string lesquels = nonExpl == 1 ? $"Le lag à {quandNonExpl[0]}" : $"Les lags à {string.Join(" et ", quandNonExpl)}";
                    string t = $"{nbLags - nonExpl} lags sur {nbLags} coïncident avec les causes signalées plus haut."
                        + "\n" + lesquels + (parElim
                            ? (nonExpl == 1 ? " vient" : " viennent") + " du jeu lui-même, par élimination : ni le processeur, ni la RAM, ni le disque, ni les pilotes, ni un autre programme n'étaient en cause à ce moment."
                            : (nonExpl == 1 ? " arrive" : " arrivent") + " sans les causes signalées plus haut : sans doute le jeu lui-même.")
                        + phraseLect
                        + "\nRien à changer sur le PC pour " + (nonExpl == 1 ? "celui-là." : "ceux-là.")
                        + $"\nUn ou deux lags isolés : il en faut au moins {MinLags} pour dire si le jeu saccade souvent de lui-même.";
                    add("Le jeu lui-même", Etat.Attention, t, null, null);
                }
                else add("Le jeu lui-même", Etat.Ok, nbLags > 0 && causeSysteme && tousConnus
                    ? $"Les {nbLags} lags coïncident avec les causes signalées plus haut."
                    : "Les lags s'expliquent par les pièces signalées.", null, null);
            }
            // Moins de 3 lags : trop peu pour désigner une pièce avec certitude.
            if (peuDeLags)
                foreach (var c in liste.Where(c => c.Etat == Etat.EnCause))
                {
                    c.Etat = Etat.Attention;
                    c.Constat += $" Seulement {nbLags} lag{(nbLags > 1 ? "s" : "")} pendant la partie : à confirmer sur une partie plus longue.";
                }
            return liste.OrderBy(x => x.Etat).ToList();
        }

        const int MinLags = 3;

        public static void Goulots(Resultat res, List<Echantillon> echs, int nG, bool aDesLags, bool framesOk, int nbLags)
        {
            int n = echs.Count;
            Func<string, double> temps = k => Pct(echs.Count(e => e.Facteurs.Contains(k)), n);
            if (Pct(nG, n) >= 50) res.LimiteFps = "le GPU";
            else if (temps("CPU_SATURE") >= 20) res.LimiteFps = "le CPU (tous les cœurs)";
            else if (temps("CPU_SATURE_AUTRES") >= 20) res.LimiteFps = "le CPU, rempli par d'autres programmes";
            else if (temps("THREAD_JEU_SATURE") >= 30) res.LimiteFps = "le CPU (un seul cœur)";
            else res.LimiteFps = "rien de saturé (limiteur de FPS, V-Sync ou moteur du jeu)";

            var causes = res.Composants.Where(c => c.Etat == Etat.EnCause).ToList();
            if (causes.Count > 0)
                res.Principal = "Ce qui ne va pas : " + string.Join(" + ", causes.Select(c => c.Nom)) + ".";
            else if (!aDesLags)
                res.Principal = framesOk ? "Rien ne va mal : aucune saccade pendant la partie." : "Aucun lag mesuré ni signalé : appuyez sur la touche à chaque lag.";
            else if (nbLags < MinLags) res.Principal = $"Trop peu de lags pour conclure ({nbLags} pendant la partie) : rejouez plus longtemps.";
            else res.Principal = "Aucune pièce du PC ne se distingue.";
            res.QueChanger = string.Join("\n", causes.Where(c => c.IlFaudrait != null).Select(c => c.Nom + " : " + c.IlFaudrait));
        }
    }
}
