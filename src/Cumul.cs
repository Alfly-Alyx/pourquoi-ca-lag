using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace DetecteurLags
{
    // Besoins d'une partie, en valeurs brutes mesurées sur le PC de la partie : gardés dans besoin.txt (dossier de la partie)
    // pour établir, au fil des parties, une configuration qui les couvre toutes
    sealed class BesoinPartie
    {
        public const string Fichier = "besoin.txt";
        public string Jeu = "?", Dossier;
        public DateTime Date;
        public double? Fps;
        // le PC de la partie
        public string CpuNom, GpuNom, DisqueType;
        public int NbCoeurs, NbThreads;
        public double MhzCoeur;                  // fréquence d'un cœur mesurée en jeu
        public double? TfPc, VramPcGo, RamPcGo;  // TFLOPS tenus en jeu, VRAM et RAM de ce PC
        // besoins
        public double? Coeurs;    // cœurs (ou threads si SMT) nécessaires sur ce PC
        public double? CJeu;      // travail du jeu en cœurs pleins, à MhzCoeur
        public double ActifsMin;  // au moins un cœur par thread actif du jeu, + 1
        public double? Mhz, Tf, RamGo, VramGo, LectureMos, Iops;
        public bool Ssd;
        public bool Vide;         // partie sans besoin calculable (trop courte, mesures absentes)

        public void Ecrire(string dossier)
        {
            var inv = CultureInfo.InvariantCulture;
            Func<double?, string> n = v => v.HasValue ? v.Value.ToString("R", inv) : "";
            File.WriteAllLines(Path.Combine(dossier, Fichier), new[] {
                "Version=1", "Vide=" + (Vide ? "1" : "0"), "Jeu=" + Jeu, "Date=" + Date.ToString("yyyy-MM-dd HH:mm:ss", inv), "Fps=" + n(Fps),
                "CpuNom=" + (CpuNom ?? ""), "GpuNom=" + (GpuNom ?? ""), "DisqueType=" + (DisqueType ?? ""),
                "NbCoeurs=" + NbCoeurs, "NbThreads=" + NbThreads, "MhzCoeur=" + n(MhzCoeur), "TfPc=" + n(TfPc), "VramPcGo=" + n(VramPcGo), "RamPcGo=" + n(RamPcGo),
                "Coeurs=" + n(Coeurs), "CJeu=" + n(CJeu), "ActifsMin=" + n(ActifsMin), "Mhz=" + n(Mhz), "Tf=" + n(Tf), "RamGo=" + n(RamGo), "VramGo=" + n(VramGo),
                "LectureMos=" + n(LectureMos), "Iops=" + n(Iops), "Ssd=" + (Ssd ? "1" : "0") }, new UTF8Encoding(false));
        }

        public static BesoinPartie Lire(string dossier)
        {
            string f = Path.Combine(dossier, Fichier);
            if (!File.Exists(f)) return null;
            var d = new Dictionary<string, string>();
            foreach (var l in File.ReadAllLines(f)) { int i = l.IndexOf('='); if (i > 0) d[l.Substring(0, i)] = l.Substring(i + 1); }
            Func<string, string> s = k => d.TryGetValue(k, out var v) && v.Length > 0 ? v : null;
            Func<string, double?> n = k => Outils.Num(s(k));
            var b = new BesoinPartie
            {
                Dossier = dossier, Vide = s("Vide") == "1", Jeu = s("Jeu") ?? "?", Fps = n("Fps"),
                CpuNom = s("CpuNom"), GpuNom = s("GpuNom"), DisqueType = s("DisqueType"),
                NbCoeurs = (int)(n("NbCoeurs") ?? 0), NbThreads = (int)(n("NbThreads") ?? 0), MhzCoeur = n("MhzCoeur") ?? 0,
                TfPc = n("TfPc"), VramPcGo = n("VramPcGo"), RamPcGo = n("RamPcGo"),
                Coeurs = n("Coeurs"), CJeu = n("CJeu"), ActifsMin = n("ActifsMin") ?? 0, Mhz = n("Mhz"), Tf = n("Tf"),
                RamGo = n("RamGo"), VramGo = n("VramGo"), LectureMos = n("LectureMos"), Iops = n("Iops"), Ssd = s("Ssd") == "1"
            };
            DateTime.TryParseExact(s("Date") ?? "", "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out b.Date);
            return b;
        }
    }

    static partial class Analyse
    {
        // Besoins de toutes les parties du dossier sessions. Une partie enregistrée avant cette version n'a pas de besoin.txt :
        // elle est analysée une fois (calculerManquantes), ce qui l'écrit.
        public static List<BesoinPartie> ChargerBesoins(string dossierSessions, bool calculerManquantes)
        {
            var r = new List<BesoinPartie>();
            if (!Directory.Exists(dossierSessions)) return r;
            foreach (var d in Directory.GetDirectories(dossierSessions).OrderBy(x => x, StringComparer.Ordinal))
            {
                BesoinPartie b = null;
                try { b = BesoinPartie.Lire(d); } catch { }
                if (b == null && calculerManquantes && File.Exists(Path.Combine(d, "echantillons.csv")))
                {
                    try
                    {
                        var s = Session.Charger(d);
                        var res = Analyser(s);   // écrit besoin.txt
                        b = BesoinPartie.Lire(d) ?? res.Specs?.Besoin;
                        if (b == null) { b = new BesoinPartie { Jeu = s.Jeu, Date = s.Debut, Vide = true }; b.Ecrire(d); }
                    }
                    catch { }
                }
                if (b != null) { b.Dossier = d; r.Add(b); }
            }
            return r;
        }

        // Enregistre les besoins de la partie analysée (rien n'est calculé : partie vide)
        static void EcrireBesoin(Session s, Specs sp)
        {
            var b = sp?.Besoin ?? new BesoinPartie { Jeu = s.Jeu, Date = s.Debut, Vide = true };
            if (sp == null || sp.Lignes.Count == 0) b.Vide = true;
            b.Ecrire(s.Dossier);
        }

        // Configuration qui couvre toutes les parties : pour chaque pièce séparément, la valeur la plus exigeante parmi les parties,
        // et le jeu qui l'exige. GHz et TFLOPS sont ramenés à la génération du PC de la partie la plus récente (« ce PC »).
        public static Specs CalculerCumul(List<BesoinPartie> toutes)
        {
            var sp = new Specs { Etiquette = "MON SETUP IDÉAL", ColonneBesoin = "NÉCESSAIRE POUR TOUTES VOS PARTIES" };
            var ps = toutes.Where(p => !p.Vide).OrderBy(p => p.Date).ToList();
            int nbVides = toutes.Count - ps.Count;
            var jeux = ps.Select(p => p.Jeu).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            sp.Titre = ps.Count == 0 ? "Aucune partie analysée pour l'instant"
                : $"Pour jouer à tout comme vos parties : {ps.Count} partie{(ps.Count > 1 ? "s" : "")}, {jeux.Count} jeu{(jeux.Count > 1 ? "x" : "")}";
            if (ps.Count == 0)
            {
                sp.Precisions.Add("Jouez une partie avec le logiciel : la configuration se remplit et se met à jour à chaque nouvelle partie.");
                return sp;
            }
            var pc = ps[ps.Count - 1];   // ce PC : celui de la partie la plus récente
            int gcRef = GenCpu(pc.CpuNom), ggRef = GenGpu(pc.GpuNom);
            Func<double, string> ghz = mhz => (mhz / 1000).ToString("0.0", IC) + " GHz";
            Func<double, string> tfT = v => (v < 10 ? v.ToString("0.0", IC) : v.ToString("0", IC)) + " TFLOPS";
            // Plus haute valeur et jeux qui l'exigent (ex æquo : tous)
            Func<IEnumerable<Tuple<BesoinPartie, double>>, double, Tuple<double, string>> plusHaut = (vals, tol) =>
            {
                var l = vals.ToList();
                if (l.Count == 0) return null;
                double m = l.Max(t => t.Item2);
                string src = string.Join(", ", l.Where(t => t.Item2 >= m - tol).Select(t => t.Item1.Jeu).Distinct(StringComparer.OrdinalIgnoreCase));
                return Tuple.Create(m, src);
            };
            Func<BesoinPartie, int> genCpu = p => { int g = GenCpu(p.CpuNom); return g >= 0 ? g : gcRef; };
            Func<BesoinPartie, int> genGpu = p => { int g = GenGpu(p.GpuNom); return g >= 0 ? g : ggRef; };
            // vitesse d'un cœur en points PassMark (par GHz × MHz) ; sans génération connue pour ce PC, en MHz bruts (même PC supposé)
            Func<BesoinPartie, double, double> ptsCpu = (p, mhz) => gcRef >= 0 ? mhz * ParGhzCpu[genCpu(p)] : mhz;
            Func<BesoinPartie, double, double> ptsGpu = (p, tf) => ggRef >= 0 ? tf * ParTfGpu[genGpu(p)] : tf;
            double vitRef = gcRef >= 0 ? ParGhzCpu[gcRef] * pc.MhzCoeur : pc.MhzCoeur;
            bool smt = pc.NbThreads > pc.NbCoeurs && pc.NbCoeurs > 0;
            string unite = smt ? "threads" : "cœurs";
            bool autrePc = ps.Any(p => p.CpuNom != pc.CpuNom || p.GpuNom != pc.GpuNom);

            // ---- Processeur : cœurs. Partie jouée sur un autre processeur : son travail est ramené à la vitesse d'un cœur de ce PC.
            bool? coeursOk = null, vitesseOk = null, tfOk = null;
            var coeurs = plusHaut(ps.Where(p => p.Coeurs.HasValue).Select(p =>
            {
                double b = p.Coeurs.Value;
                if (p.CpuNom != pc.CpuNom && p.CJeu.HasValue && p.MhzCoeur > 0 && vitRef > 0)
                    b = Math.Max(Palier(ptsCpu(p, p.MhzCoeur) * p.CJeu.Value / vitRef / OccupationCpuMax, PaliersCoeurs), p.ActifsMin);
                return Tuple.Create(p, b);
            }), 0.01);
            if (coeurs != null)
            {
                coeursOk = pc.NbThreads > 0 ? pc.NbThreads >= coeurs.Item1 : (bool?)null;
                sp.Lignes.Add(new LigneSpec { Nom = "Processeur : " + unite, CePc = smt ? $"{pc.NbCoeurs} cœurs / {pc.NbThreads} threads" : $"{pc.NbCoeurs} cœurs",
                    Partie = $"≥ {coeurs.Item1:0} {unite}", PartieOk = coeursOk, Source = coeurs.Item2 });
            }
            // ---- Processeur : vitesse d'un cœur
            var vit = plusHaut(ps.Where(p => p.Mhz.HasValue).Select(p => Tuple.Create(p, ptsCpu(p, p.Mhz.Value))), 1e-6);
            if (vit != null)
            {
                double mhzRef = gcRef >= 0 ? vit.Item1 / ParGhzCpu[gcRef] : vit.Item1, f1 = Math.Ceiling(mhzRef / 100) * 100;
                vitesseOk = pc.MhzCoeur > 0 ? pc.MhzCoeur >= f1 - 50 : (bool?)null;
                // ex æquo à l'arrondi affiché
                string src = string.Join(", ", ps.Where(p => p.Mhz.HasValue && Math.Ceiling((gcRef >= 0 ? ptsCpu(p, p.Mhz.Value) / ParGhzCpu[gcRef] : p.Mhz.Value) / 100) * 100 >= f1)
                                                 .Select(p => p.Jeu).Distinct(StringComparer.OrdinalIgnoreCase));
                sp.Lignes.Add(new LigneSpec { Nom = "Processeur : vitesse d'un cœur", CePc = pc.MhzCoeur > 0 ? ghz(pc.MhzCoeur) : "?",
                    Partie = "≥ " + ghz(f1), PartieOk = vitesseOk, Source = src });
            }
            // ---- RAM, VRAM : paliers en Go
            var ram = plusHaut(ps.Where(p => p.RamGo.HasValue).Select(p => Tuple.Create(p, p.RamGo.Value)), 0.01);
            if (ram != null)
                sp.Lignes.Add(new LigneSpec { Nom = "Mémoire vive (RAM)", CePc = pc.RamPcGo.HasValue ? pc.RamPcGo.Value.ToString("0.#", IC) + " Go" : "?",
                    Partie = $"≥ {ram.Item1:0} Go", PartieOk = pc.RamPcGo.HasValue ? pc.RamPcGo.Value >= ram.Item1 - 0.5 : (bool?)null, Source = ram.Item2 });
            var vram = plusHaut(ps.Where(p => p.VramGo.HasValue).Select(p => Tuple.Create(p, p.VramGo.Value)), 0.01);
            if (vram != null)
                sp.Lignes.Add(new LigneSpec { Nom = "Mémoire vidéo (VRAM)", CePc = pc.VramPcGo.HasValue ? pc.VramPcGo.Value.ToString("0.#", IC) + " Go" : "?",
                    Partie = $"≥ {vram.Item1:0} Go", PartieOk = pc.VramPcGo.HasValue ? pc.VramPcGo.Value >= vram.Item1 - 0.5 : (bool?)null, Source = vram.Item2 });
            // ---- GPU : puissance de calcul
            var gpu = plusHaut(ps.Where(p => p.Tf.HasValue).Select(p => Tuple.Create(p, ptsGpu(p, p.Tf.Value))), 1e-6);
            if (gpu != null)
            {
                double tfRef = ggRef >= 0 ? gpu.Item1 / ParTfGpu[ggRef] : gpu.Item1;
                string aff = tfT(tfRef);
                string src = string.Join(", ", ps.Where(p => p.Tf.HasValue && tfT(ggRef >= 0 ? ptsGpu(p, p.Tf.Value) / ParTfGpu[ggRef] : p.Tf.Value) == aff)
                                                 .Select(p => p.Jeu).Distinct(StringComparer.OrdinalIgnoreCase));
                tfOk = pc.TfPc.HasValue ? pc.TfPc.Value >= tfRef * 0.98 : (bool?)null;
                sp.Lignes.Add(new LigneSpec { Nom = "GPU : puissance de calcul", CePc = pc.TfPc.HasValue ? tfT(pc.TfPc.Value) : "?",
                    Partie = "≥ " + aff, PartieOk = tfOk, Source = src });
            }
            // ---- Stockage
            var lect = plusHaut(ps.Where(p => p.LectureMos.HasValue).Select(p => Tuple.Create(p, p.LectureMos.Value)), 0.01);
            if (lect != null)
            {
                var iops = plusHaut(ps.Where(p => p.Iops.HasValue).Select(p => Tuple.Create(p, p.Iops.Value)), 0.01);
                var ssd = ps.Where(p => p.Ssd).Select(p => p.Jeu).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                string src = lect.Item2 + (iops != null && iops.Item2 != lect.Item2 ? " ; IOPS : " + iops.Item2 : "");
                if (ssd.Count > 0) src += " ; SSD : " + string.Join(", ", ssd);
                string type = pc.DisqueType;
                sp.Lignes.Add(new LigneSpec { Nom = "Stockage : lecture", CePc = type ?? "?",
                    Partie = $"≥ {Mil(lect.Item1)} Mo/s" + (iops != null ? $" · {Mil(iops.Item1)} IOPS" : "") + (ssd.Count > 0 ? " · SSD" : ""),
                    PartieOk = type == "HDD" ? ssd.Count == 0 : type == "SSD" ? true : (bool?)null, Source = src });
            }

            // ---- Même besoin, autres générations, avec les modèles : comme pour une partie, à partir des valeurs cumulées
            sp.CpuPortable = CpuEstPortable(pc.CpuNom); sp.GpuPortable = GpuEstPortable(pc.GpuNom);
            if (gcRef >= 0 && vit != null)
            {
                var travaux = ps.Where(p => p.CJeu.HasValue && p.MhzCoeur > 0).Select(p => p.CJeu.Value * ptsCpu(p, p.MhzCoeur)).ToList();
                RemplirEquivCpu(sp, pc.CpuNom, gcRef, pc.MhzCoeur, pc.NbCoeurs, pc.NbThreads, vit.Item1, travaux.Count > 0 ? travaux.Max() : (double?)null,
                                ps.Select(p => p.ActifsMin).DefaultIfEmpty(0).Max(), vitesseOk, coeursOk);
            }
            if (ggRef >= 0 && gpu != null)
                RemplirEquivGpu(sp, pc.GpuNom, ggRef, gpu.Item1, pc.TfPc, pc.VramPcGo, tfOk, vram?.Item1);

            // ---- Précisions
            sp.Precisions.Add("Pour chaque pièce séparément, la valeur la plus exigeante parmi toutes vos parties, avec le jeu qui l'exige : "
                + "cette configuration fait tourner chaque partie aux FPS et avec les réglages où vous l'avez jouée. Elle se met à jour à chaque nouvelle partie.");
            sp.Precisions.Add("Parties prises en compte : " + string.Join(" ; ", ps.GroupBy(p => p.Jeu, StringComparer.OrdinalIgnoreCase).Select(g =>
            {
                var f = g.Where(p => p.Fps.HasValue).Select(p => p.Fps.Value).ToList();
                string fps = f.Count == 0 ? "" : f.Max() - f.Min() < 1 ? $", {f[0].ToString("0", IC)} FPS" : $", {f.Min().ToString("0", IC)} à {f.Max().ToString("0", IC)} FPS";
                return $"{g.Key} ({g.Count()} partie{(g.Count() > 1 ? "s" : "")}{fps})";
            })) + "." + (nbVides > 0 ? $" {nbVides} partie{(nbVides > 1 ? "s" : "")} trop courte{(nbVides > 1 ? "s" : "")} ou sans mesures, non comptée{(nbVides > 1 ? "s" : "")}." : ""));
            sp.Precisions.Add("Ce PC : celui de la partie la plus récente"
                + (pc.CpuNom != null || pc.GpuNom != null ? " (" + string.Join(" et ", new[] { NomCourt(pc.CpuNom), NomCourt(pc.GpuNom) }.Where(x => x != null)) + ")" : "") + ".");
            if (autrePc)
                sp.Precisions.Add("Parties jouées sur un autre processeur ou GPU : leurs GHz et TFLOPS sont ramenés à la génération de ce PC avec la vitesse par GHz / par TFLOPS de chaque génération (ordre de grandeur).");
            if (sp.EquivCpu.Count > 0 || sp.EquivGpu.Count > 0)
            {
                sp.Precisions.Add("Autres générations : ordre de grandeur, à environ 20 % près, calculé avec le score PassMark mono-thread par GHz de fréquence turbo max (processeurs) et le score 3DMark Time Spy graphique par TFLOPS FP32 de la fiche (GPU), médiane des modèles de bureau de chaque génération.");
                if (sp.EquivCpu.Count > 0) sp.Precisions.Add("Cœurs : sur les Intel 12e gén. et plus récents, ne compter que les cœurs performants (P-cores).");
            }
            sp.Precisions.Add("Non comptés : les autres programmes ouverts pendant les parties, et les à-coups de chargement des jeux.");
            return sp;
        }

        // Texte de la configuration cumulée, écrit dans sessions\setup-ideal.txt
        public static IEnumerable<string> TexteCumul(Specs sp)
        {
            yield return "=== MON SETUP IDÉAL ===";
            yield return sp.Titre;
            yield return "";
            if (sp.Lignes.Count == 0) { foreach (var p in sp.Precisions) yield return "• " + p; yield break; }
            int w0 = Math.Max(32, sp.Lignes.Max(l => l.Nom.Length) + 2), w1 = Math.Max(10, sp.Lignes.Max(l => l.CePc.Length) + 2), w2 = Math.Max(12, sp.Lignes.Max(l => l.Partie.Length) + 2);
            yield return "".PadRight(w0) + "Ce PC".PadRight(w1) + "Nécessaire".PadRight(w2) + "Exigé par";
            foreach (var l in sp.Lignes) yield return l.Nom.PadRight(w0) + l.CePc.PadRight(w1) + l.Partie.PadRight(w2) + (l.Source ?? "");
            if (sp.EquivCpu.Count > 0 || sp.EquivGpu.Count > 0)
            {
                yield return "";
                yield return "Même besoin, autres générations (ordre de grandeur) :";
                int w = 4 + Math.Max(sp.EquivCpu.Select(x => x.Gen.Length).DefaultIfEmpty(0).Max(), sp.EquivGpu.Select(x => x.Gen.Length).DefaultIfEmpty(0).Max()) + 2;
                if (sp.EquivCpu.Count > 0) { yield return "  Processeur, vitesse d'un cœur (fréquence turbo max de la fiche) :"; foreach (var x in sp.EquivCpu) yield return ("    " + x.Gen).PadRight(w) + x.Besoin; }
                if (sp.EquivGpu.Count > 0) { yield return "  GPU, puissance de calcul (TFLOPS FP32 de la fiche) :"; foreach (var x in sp.EquivGpu) yield return ("    " + x.Gen).PadRight(w) + x.Besoin; }
            }
            yield return "";
            foreach (var p in sp.Precisions) yield return "• " + p;
        }
    }
}
