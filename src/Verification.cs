using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace DetecteurLags
{
    // Fichier « Exporter constat » : toutes les données d'une partie, pour qu'une IA (ou une personne)
    // refasse l'analyse elle-même. Les données brutes viennent d'abord ; le verdict du logiciel n'est donné
    // qu'à la fin, « à comparer », pour ne pas influencer l'analyse.
    static partial class Analyse
    {
        public const string FichierVerification = "constat.txt";   // texte brut UTF-8 : lisible par toutes les IA (ChatGPT, Claude, Gemini…) et par le Bloc-notes

        public static string EcrireVerification(Session s, Resultat res)
        {
            var cultureAvant = System.Threading.Thread.CurrentThread.CurrentCulture;
            System.Threading.Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;   // données brutes : point décimal
            try { return EcrireVerificationInv(s, res); }
            finally { System.Threading.Thread.CurrentThread.CurrentCulture = cultureAvant; }
        }

        static string EcrireVerificationInv(Session s, Resultat res)
        {
            var inv = CultureInfo.InvariantCulture;
            Func<double?, string> F = v => v.HasValue ? (Math.Abs(v.Value) >= 100 ? v.Value.ToString("0", inv) : v.Value.ToString("0.##", inv)) : "";
            Func<List<double>, double, double> P = (l, q) => l[(int)Math.Floor((l.Count - 1) * q)];
            var echs = s.Echantillons.Skip(1).ToList();
            var evs = res.Evenements ?? new List<Evenement>();
            var marqueurs = echs.Where(e => e.Marqueur).Select(e => e.T).ToList();
            double duree = echs.Count > 1 ? echs[echs.Count - 1].T - echs[0].T : 0;
            // Échantillons « pendant un lag » : ±1 s d'une saccade mesurée, -3 s / +0,5 s d'un lag signalé par le joueur
            Func<Echantillon, bool> pendant = e => evs.Any(v => e.T >= v.Debut - 1 && e.T <= v.Fin + 1) || marqueurs.Any(t => e.T >= t - 3 && e.T <= t + 0.5);
            var pend = echs.Where(pendant).ToList();
            var hors = echs.Where(e => !pendant(e)).ToList();

            var R = new StringBuilder();
            Action<string> L = x => R.AppendLine(x);
            L("# Constat de Pourquoi ça lag");
            L("");
            L("Ce fichier contient les mesures d'une partie de jeu vidéo enregistrées sur un PC Windows par le logiciel « Pourquoi ça lag ».");
            L("Le logiciel a rendu un verdict sur la cause des saccades (lags). Ce fichier sert à vérifier si ce verdict est juste.");
            L("");
            L("**Demande à l'IA qui lit ce fichier :**");
            L("1. À partir des seules données des sections 1 à 6, déterminer ce qui cause les saccades : quel composant (CPU, GPU, RAM, disque)");
            L("   et quelle caractéristique précise (vitesse d'un cœur, nombre de cœurs, cache L3, bridage thermique ou de puissance du CPU ;");
            L("   quantité de VRAM, bande passante mémoire, puissance de calcul, bridage du GPU ; quantité de RAM ; lecture ou écriture,");
            L("   aléatoire ou séquentielle, du disque), ou bien le jeu lui-même, un pilote (DPC), un programme en arrière-plan, la batterie.");
            L("   Pour une pièce à changer, donner la valeur minimale dans l'unité de la fiche constructeur (Go, Go/s, TFLOPS, MHz, threads, Mo, IOPS 4K, Mo/s).");
            L("2. Seulement ensuite, lire la section 7 (verdict du logiciel) et dire s'il est juste, faux ou incomplet, avec les chiffres qui le montrent.");
            L("");
            L($"- Jeu : {s.Jeu} ; début : {s.Debut.ToString("yyyy-MM-dd HH:mm:ss", inv)} ; durée : {duree / 60:F1} min ; mesures système : {echs.Count} (1 par seconde)");
            L($"- Saccades mesurées image par image : {evs.Count} ; lags signalés par le joueur avec une touche : {marqueurs.Count}");
            L($"- Secondes « pendant un lag » : {pend.Count} ; « hors lag » : {hors.Count} (pendant = ±1 s d'une saccade mesurée, ou de -3 s à +0,5 s d'un lag signalé)");

            L("");
            L("## 1. Matériel");
            L("```");
            L(Materiel.Texte(s.Mat).TrimEnd());
            L("```");
            L("Valeurs brutes : " + string.Join(" ; ", s.Mat.Where(k => k.Key != "PMC_Etat" && k.Key != "DPC_Etat" && !k.Key.StartsWith("Pilote_")).OrderBy(k => k.Key).Select(k => k.Key + "=" + k.Value)));
            if (Materiel.Get(s.Mat, "PMC_Etat") != null) L("Compteurs matériels du processeur (IPC, défauts de cache L3) : " + Materiel.Get(s.Mat, "PMC_Etat"));
            if (Materiel.Get(s.Mat, "DPC_Etat") != null) L("Mesure du temps passé dans chaque pilote (DPC / interruptions, trace ETW du noyau) : " + Materiel.Get(s.Mat, "DPC_Etat"));
            var bilansDpc = PilotesDpc.Relire(s.Mat);
            if (bilansDpc.Count > 0)
            {
                L("");
                L("Pilotes (sur toute la partie) :");
                L("| Pilote | Description | Exécution la plus longue (ms) | Temps total (ms) | Exécutions | ≥ 1 ms | ≥ 4 ms | Interruptions (ISR) |");
                L("|---|---|---|---|---|---|---|---|");
                foreach (var b in bilansDpc.OrderByDescending(b => b.MaxUs))
                    L($"| {b.Nom} | {b.Description} | {(b.MaxUs / 1000).ToString("0.###", inv)} | {b.TotalMs.ToString("0.#", inv)} | {b.Nb} | {b.N1} | {b.N4} | {(b.Isr ? "oui" : "non")} |");
            }

            L("");
            L("## 2. Images (PresentMon, Intel)");
            if (s.Frames != null && s.Frames.Count >= 10)
            {
                var ft = s.Frames.Select(f => f.Ft).Where(x => x > 0).OrderBy(x => x).ToList();
                L($"Images : {ft.Count} ; FPS moyens {1000.0 * ft.Count / ft.Sum():F1} ; temps d'image médian {P(ft, 0.5):F1} ms ; p99 {P(ft, 0.99):F1} ms ; p99,9 {P(ft, 0.999):F1} ms ; max {ft[ft.Count - 1]:F0} ms");
                if (s.AvecCpuGpu)
                {
                    var cpu = s.Frames.Where(f => !double.IsNaN(f.Cpu)).Select(f => f.Cpu).OrderBy(x => x).ToList();
                    var gpu = s.Frames.Where(f => !double.IsNaN(f.Gpu)).Select(f => f.Gpu).OrderBy(x => x).ToList();
                    if (cpu.Count > 0 && gpu.Count > 0)
                        L($"Temps de travail du CPU par image (CPUBusy) : médian {P(cpu, 0.5):F1} ms, p99 {P(cpu, 0.99):F1} ms. Temps de travail du GPU par image (GPUBusy) : médian {P(gpu, 0.5):F1} ms, p99 {P(gpu, 0.99):F1} ms.");
                }
                L("Saccade = image ≥ 20 ms, ≥ 2,5 × la moyenne glissante des images précédentes et ≥ cette moyenne + 12 ms ; les images à moins de 0,5 s d'intervalle forment une seule saccade. Pendant une saccade, la moyenne suit lentement (images plafonnées à 3 × la moyenne), pour qu'un changement durable de FPS ne soit pas compté comme une saccade sans fin. Si les images des 5 s qui suivent une saccade sont aussi lentes qu'elle (médiane ≥ 0,7 × celle de la saccade), c'est un changement durable de FPS (menu → jeu) et elle n'est pas comptée.");
            }
            else L("Pas de mesure image par image pour cette partie.");

            L("");
            L("## 3. Saccades (les 100 pires) : image la plus longue de chacune");
            if (evs.Count == 0) L("Aucune.");
            else
            {
                L("| Temps (s) | Image la plus longue (ms) | Nb d'images | CPUBusy (ms) | GPUBusy (ms) |");
                L("|---|---|---|---|---|");
                foreach (var v in evs.OrderByDescending(e => e.PireMs).Take(100).OrderBy(e => e.Debut))
                {
                    var pire = s.Frames?.Where(f => f.T >= v.Debut - 0.01 && f.T <= v.Fin + 0.01).OrderByDescending(f => f.Ft).FirstOrDefault();
                    L($"| {v.Debut:F1} | {v.PireMs:F0} | {v.Nb} | {(pire != null && !double.IsNaN(pire.Cpu) ? pire.Cpu.ToString("F1", inv) : "")} | {(pire != null && !double.IsNaN(pire.Gpu) ? pire.Gpu.ToString("F1", inv) : "")} |");
                }
            }
            if (marqueurs.Count > 0) L("Lags signalés par le joueur (en secondes depuis le début) : " + string.Join(", ", marqueurs.Select(t => t.ToString("F0", inv))));

            L("");
            L("## 4. Mesures système : pendant les lags et hors lags");
            L("| Mesure | Moy. pendant lags | Max pendant lags | Moy. hors lags | p95 hors lags | Max sur la partie |");
            L("|---|---|---|---|---|---|");
            foreach (var k in Echantillon.Colonnes)
            {
                if (k == "Horodatage" || k == "T" || k == "Marqueur" || k == "Facteurs" || k == "Limite" || k == "AutreProc" || k == "AutresProc" || k == "GPU_PState" || k == "Cout_ms" || k == "DPC_Pilote" || k == "DPC_PiloteCharge") continue;
                var tout = echs.Where(e => e[k].HasValue).Select(e => e[k].Value).ToList();
                if (tout.Count == 0) continue;
                var h = hors.Where(e => e[k].HasValue).Select(e => e[k].Value).OrderBy(x => x).ToList();
                var p = pend.Where(e => e[k].HasValue).Select(e => e[k].Value).ToList();
                L($"| {k} | {(p.Count > 0 ? F(p.Average()) : "")} | {(p.Count > 0 ? F(p.Max()) : "")} | {(h.Count > 0 ? F(h.Average()) : "")} | {(h.Count > 0 ? F(P(h, 0.95)) : "")} | {F(tout.Max())} |");
            }

            L("");
            L("## 5. Signification des mesures");
            foreach (var d in new[] {
                "CPU_Total : charge de tout le processeur (%). CPU_CoeurMax : cœur logique le plus chargé (%). CPU_MHz : fréquence moyenne ; CPU_MHzMaxCoeur : cœur le plus rapide (MHz).",
                "CPU_PerfPct / CPU_LimitePct : performance du processeur par rapport à sa fréquence nominale, et limite imposée (%, < 100 = bridé). Therm_* : zones thermiques ACPI (°C, peu précises sur portable).",
                "CPU_DPC / CPU_Interruptions / CPU_DPC_CoeurMax : temps passé dans les pilotes (%), max sur un cœur, d'après les compteurs de Windows (échantillonnés à chaque tic d'horloge : approximatifs, souvent surestimés). La mesure pilote par pilote (DPC_*) est exacte et prime quand elle existe.",
                "Jeu_CPU : charge du jeu sur tout le processeur (%). Jeu_ThreadMax : thread du jeu le plus chargé (% d'un cœur ; 100 = un cœur entier). Jeu_ThreadsActifs : threads du jeu à plus de 50 % d'un cœur.",
                "Jeu_IPC : instructions par cycle du jeu. Jeu_L3_MPKI : défauts de cache L3 pour 1000 instructions. Jeu_L3_DefautPct : part des accès L3 ratés. CPU_IPC : IPC de tout le processeur.",
                "GPU_Util : charge du GPU (%). GPU_MHz / GPU_MemMHz : fréquences cœur et mémoire. GPU_TempC, GPU_W : température, consommation. GPU_VRAM_Pct : VRAM utilisée (%).",
                "GPU_MemUtil : occupation du contrôleur mémoire du GPU (%). GPU_Raisons : bits de bridage nvidia-smi (0x4 limite de puissance, 0x8/0x20/0x40/0x80 bridage thermique ou matériel).",
                "Jeu_VRAM_MB : VRAM dédiée utilisée par le jeu ; Jeu_VRAMPartagee_MB / GPU_VRAMPartagee_MB : mémoire graphique placée en RAM système (Mo). Une partie est normale (tampons) ; elle augmente quand la VRAM déborde.",
                "RAM_DispoMB : RAM libre (Mo). RAM_PagesEntree : pages lues depuis le disque par seconde. RAM_CommitPct / RAM_EngageeMB : mémoire engagée (% de la limite, Mo). Jeu_RAM_MB : RAM du jeu.",
                "Disque_* : tous les disques. DisqueJeu_* et DJ_* : disque où le jeu est installé. DJ_LectIOPS / DJ_EcrIOPS : opérations par seconde ; DJ_LectMBs / DJ_EcrMBs : débit (Mo/s) ; DJ_LatLectMs / DJ_LatEcrMs : latence (ms) ; DJ_File : file d'attente.",
                "Jeu_LectureMBs / Jeu_EcritureMBs : lectures et écritures du processus du jeu (Mo/s, tous fichiers). AutreProc_CPU : programme hors jeu le plus gourmand, processus de même nom additionnés (% de tout le CPU). AutresProc : jusqu'à 6 programmes hors jeu (nom:% du CPU). Secteur : 1 sur secteur, 0 sur batterie.",
                "DPC_MaxUs : exécution de pilote (DPC ou interruption) la plus longue de la seconde (µs) ; DPC_Pilote : son pilote. DPC_TotalMs : temps total passé dans les pilotes pendant la seconde, tous cœurs (ms). DPC_PiloteCharge / DPC_PiloteChargeMs : pilote qui a pris le plus de temps dans la seconde, et ce temps (ms). DPC_CoeurPct : part du cœur le plus occupé par les pilotes pendant la seconde (%).",
                "RAM_PagesEntree compte aussi les fichiers lus par le jeu (fichiers projetés en mémoire) : ce n'est de la pagination que si la RAM libre est basse." })
                L("- " + d);

            L("");
            L("## 6. Chronologie (une ligne par seconde ; résumée si la partie est longue)");
            var cols = new[] { "CPU_Total", "CPU_CoeurMax", "Jeu_ThreadMax", "Jeu_ThreadsActifs", "CPU_MHz", "CPU_MHzMaxCoeur", "CPU_DPC_CoeurMax", "Jeu_IPC", "Jeu_L3_MPKI",
                               "GPU_Util", "GPU_MHz", "GPU_TempC", "GPU_W", "GPU_Raisons", "GPU_VRAM_Pct", "Jeu_VRAMPartagee_MB", "GPU_MemUtil",
                               "RAM_DispoMB", "RAM_PagesEntree", "DJ_LectIOPS", "DJ_LectMBs", "DJ_EcrIOPS", "DJ_EcrMBs", "DJ_LatLectMs", "DJ_LatEcrMs", "Jeu_CPU", "Jeu_LectureMBs", "AutreProc_CPU", "Secteur", "DPC_MaxUs", "DPC_TotalMs", "DPC_CoeurPct" }
                       .Where(k => echs.Any(e => e[k].HasValue)).ToArray();
            int pas = Math.Max(1, (int)Math.Ceiling(echs.Count / 900.0));
            if (pas > 1) L($"Une ligne sur {pas}, plus toutes les secondes proches d'un lag (colonne Lag = 1).");
            L("```csv");
            L("T;Lag;" + string.Join(";", cols) + ";AutresProc;DPC_Pilote");
            for (int i = 0; i < echs.Count; i++)
            {
                var e = echs[i];
                bool lag = pendant(e);
                if (!lag && i % pas != 0) continue;
                L(e.T.ToString("F0", inv) + ";" + (lag ? "1" : "0") + ";" + string.Join(";", cols.Select(k => F(e[k]))) + ";" + (string.IsNullOrEmpty(e.AutresProc) ? e.AutreProc : e.AutresProc) + ";" + e.DPC_Pilote);
            }
            L("```");

            L("");
            L("## 7. Verdict du logiciel (à comparer, à lire en dernier)");
            L(res.Principal);
            foreach (var c in res.Composants.Where(c => c.Etat == Etat.EnCause || c.Etat == Etat.Attention))
            {
                L($"- [{LibelleEtat(c.Etat)}] {c.Nom}");
                foreach (var l in EnPuces(c.Constat, "  ")) L(l);
                if (!string.IsNullOrEmpty(c.IlFaudrait)) L($"  Il faudrait : {c.IlFaudrait}");
            }
            var ok = res.Composants.Where(c => c.Etat == Etat.Ok).Select(c => c.Nom).ToList();
            var nm = res.Composants.Where(c => c.Etat == Etat.NonMesurable).Select(c => c.Nom).ToList();
            if (ok.Count > 0) L("Jugés pas en cause dans les lags : " + string.Join(", ", ok) + ".");
            if (nm.Count > 0)
            {
                L("Non jugés (pas mesurés, ou trop peu de lags) : " + string.Join(", ", nm) + ".");
                foreach (var c in res.Composants.Where(c => c.Etat == Etat.NonMesurable))
                {
                    L($"- [{LibelleEtat(c.Etat)}] {c.Nom}");
                    foreach (var l in EnPuces(c.Constat, "  ")) L(l);
                }
            }
            if (res.Specs != null && res.Specs.Lignes.Count > 0)
            {
                L("");
                L("Configuration nécessaire pour ce jeu (calcul du logiciel, avec les réglages de la partie) :");
                L("```");
                foreach (var l in TexteSpecs(res.Specs)) L(l);
                L("```");
            }
            L("");
            L("Méthode du logiciel :");
            L("- Cause d'une saccade : GPU si GPUBusy ≥ 70 % du temps de l'image, CPU si CPUBusy ≥ 70 %, sinon « attente » (ni l'un ni l'autre occupé).");
            L("- Un facteur (ex. VRAM pleine, CPU bridé) est jugé en cause s'il est présent pendant ≥ 25 % des lags et à une fréquence ≥ 1,5 × celle hors lag + 5 points.");
            L("- Seuils : " + string.Join(" ; ", typeof(Seuils).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
                .Select(f => f.Name + "=" + Convert.ToString(f.GetValue(null), inv))));
            L("- Valeurs « Il faudrait » pour le CPU et le GPU : avec la pièce plus rapide, 9 saccades sur 10 doivent durer au plus 1,5 × le temps d'image habituel d'aujourd'hui (médiane des images des 2 s qui précèdent chaque saccade). GPU en TFLOPS FP32 (table des fiches constructeur), CPU en MHz du cœur le plus rapide mesuré en jeu ; les deux valables à génération égale. Au-delà d'un facteur ×2, le logiciel attribue la cause au jeu.");
            L("- Pilotes (DPC) : facteur présent dans une seconde si les pilotes occupent plus de 15 % d'un cœur (DPC_CoeurPct ; à défaut DPC_TotalMs ≥ 150 ms), ou si une seule exécution de pilote dure 4 ms ou plus. Pilote désigné : celui qui est le plus souvent en tête au moment des lags (de -2 s à +1 s). Sans mesure pilote par pilote, le compteur de Windows ne donne qu'un « à surveiller ».");
            L("- CPU saturé (CPU_Total ≥ 90 %) : attribué au jeu si le jeu prend au moins autant que les autres programmes réunis (Jeu_CPU ≥ CPU_Total − Jeu_CPU), sinon aux autres programmes (CPU_SATURE_AUTRES, qui compte aussi comme arrière-plan). Seule la saturation par le jeu peut désigner le nombre de cœurs.");
            L("- RAM : facteur présent si moins de 700 Mo libres, ou si Windows relit plus de 1500 pages/s alors que la RAM libre est sous 10 % du total.");
            L("- Bande passante du GPU : GPU_MemUtil (nvidia-smi) est une durée d'activité de la VRAM, pas un débit ; elle n'est mise en cause que si elle coïncide avec des saccades venant du GPU.");
            L("- Configuration nécessaire : cœurs = travail du jeu (Jeu_CPU, 9 secondes sur 10) en cœurs, divisé par 0,8 (marge), arrondi au nombre de cœurs courant, et au moins les threads actifs du jeu + 1 ; vitesse d'un cœur = fréquence mesurée × Jeu_ThreadMax (9 s sur 10) / 90 % ; RAM = RAM du jeu (max) + environ 4 Go pour Windows, arrondie à 8/16/32/64 Go ; VRAM = besoin mesuré (débordement compris) + 15 % ; GPU = TFLOPS FP32 à la fréquence tenue en jeu × part du temps où le GPU travaillait ; stockage = lecture max faite sur le disque du jeu pour le jeu (min de Jeu_LectureMBs et DJ_LectMBs, car Jeu_LectureMBs compte aussi le cache de Windows) et IOPS max de ce disque pendant que le jeu lisait ; SSD nécessaire au-delà de 200 Mo/s ou 200 IOPS. Valeurs pour les FPS de cette partie, en GHz et TFLOPS de ce PC ; les autres programmes ouverts ne sont pas comptés. Autres générations : GHz × (score PassMark mono-thread par GHz de turbo de la génération de ce PC / celui de l'autre génération), TFLOPS × (score 3DMark Time Spy graphique par TFLOPS, même rapport), médianes de modèles de bureau ; ordre de grandeur à environ 20 % près.");
            L("- « Il faudrait » n'est donné que pour une pièce liée aux lags (en cause, ou à confirmer faute de lags) ; un « à surveiller » sans lien avec les lags n'en a pas.");
            L("- Moins de 3 lags (saccades + touche) dans la partie : aucune pièce n'est déclarée « en cause », seulement « à surveiller ».");
            L("- VRAM en cause seulement si elle déborde en RAM au moment des lags (pleine sans débordement : à surveiller). Besoin = VRAM dédiée + excédent de mémoire partagée au-dessus de l'usage habituel du jeu.");
            L("- Disque en cause seulement s'il est saturé ou lent au moment des lags ; un SSD qui répond en moins de 5 ms est jugé suffisant.");
            L("");
            L("Fichiers bruts complets dans le même dossier de session : echantillons.csv (toutes les mesures, 1 ligne/s), frames.csv (sortie PresentMon, 1 ligne par image), session.txt, rapport.txt.");

            string chemin = Path.Combine(s.Dossier, FichierVerification);
            File.WriteAllText(chemin, R.ToString(), new UTF8Encoding(true));
            return chemin;
        }
    }
}
