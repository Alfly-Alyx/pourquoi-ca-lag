using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace DetecteurLags
{
    // Une ligne « génération » du bloc « Même besoin, autres générations », avec ses modèles
    sealed class LigneEquiv
    {
        public string Gen, GenPortable, Besoin;
        public bool CePc;
        public List<LigneModele> Modeles = new List<LigneModele>(), ModelesPortable = new List<LigneModele>();
    }

    // Un modèle d'une génération : deux valeurs de la fiche (fréquence + cœurs, ou TFLOPS + VRAM) et si chacune suffit
    sealed class LigneModele
    {
        public string Nom, Val1, Val2;
        public bool Ok1 = true, Ok2 = true, CePc;
        public bool Partiel1;   // GPU portable : suffit seulement dans ses versions les plus puissantes (TGP élevé)
        public double Tri;   // valeur de rangement : MHz (processeur) ou TFLOPS (GPU)
        public bool Ok => Ok1 && Ok2;
    }

    static partial class Analyse
    {
        // Modèles de bureau de chaque génération (fiches Intel / AMD) : fréquence turbo max, cœurs performants, cœurs efficaces, Hyper-Threading / SMT.
        // Variantes F / KF regroupées (même fréquence) ; modèles T basse consommation omis.
        struct ModeleCpu { public string Nom; public double Ghz; public int P, E, T; public bool Ht; }   // T : threads, si le calcul P × 2 + E ne convient pas (Zen 5c)
        static ModeleCpu C(string n, double ghz, int p, int e = 0, bool ht = false, int t = 0) => new ModeleCpu { Nom = n, Ghz = ghz, P = p, E = e, Ht = ht, T = t };
        const bool HT = true;

        // Même ordre que GensCpu
        static readonly ModeleCpu[][] ModelesCpu =
        {
            new[] { C("i3-8100", 3.6, 4), C("i5-6600K", 3.9, 4), C("i7-6700K", 4.2, 4, 0, HT), C("i5-7600K", 4.2, 4), C("i7-7700K", 4.5, 4, 0, HT),
                    C("i5-8400", 4.0, 6), C("i5-8600K", 4.3, 6), C("i7-8700", 4.6, 6, 0, HT), C("i7-8700K", 4.7, 6, 0, HT), C("i7-8086K", 5.0, 6, 0, HT) },
            new[] { C("i3-9100 / F", 4.2, 4), C("i3-9350K / KF", 4.6, 4), C("i5-9400 / F", 4.1, 6), C("i5-9500", 4.4, 6), C("i5-9600K / KF", 4.6, 6),
                    C("i7-9700 / F", 4.7, 8), C("i7-9700K / KF", 4.9, 8), C("i9-9900", 5.0, 8, 0, HT), C("i9-9900K / KF", 5.0, 8, 0, HT), C("i9-9900KS", 5.0, 8, 0, HT) },
            new[] { C("i3-10100 / F", 4.3, 4, 0, HT), C("i3-10105 / F", 4.4, 4, 0, HT), C("i5-10400 / F", 4.3, 6, 0, HT), C("i5-10500", 4.5, 6, 0, HT),
                    C("i5-10600K / KF", 4.8, 6, 0, HT), C("i7-10700 / F", 4.8, 8, 0, HT), C("i7-10700K / KF", 5.1, 8, 0, HT), C("i9-10850K", 5.2, 10, 0, HT),
                    C("i9-10900 / F", 5.2, 10, 0, HT), C("i9-10900K / KF", 5.3, 10, 0, HT) },
            new[] { C("i5-11400 / F", 4.4, 6, 0, HT), C("i5-11500", 4.6, 6, 0, HT), C("i5-11600K / KF", 4.9, 6, 0, HT), C("i7-11700 / F", 4.9, 8, 0, HT),
                    C("i7-11700K / KF", 5.0, 8, 0, HT), C("i9-11900 / F", 5.2, 8, 0, HT), C("i9-11900K / KF", 5.3, 8, 0, HT) },
            new[] { C("i3-12100 / F", 4.3, 4, 0, HT), C("i5-12400 / F", 4.4, 6, 0, HT), C("i5-12500", 4.6, 6, 0, HT), C("i5-12600", 4.8, 6, 0, HT),
                    C("i5-12600K / KF", 4.9, 6, 4, HT), C("i7-12700 / F", 4.9, 8, 4, HT), C("i7-12700K / KF", 5.0, 8, 4, HT), C("i9-12900 / F", 5.1, 8, 8, HT),
                    C("i9-12900K / KF", 5.2, 8, 8, HT), C("i9-12900KS", 5.5, 8, 8, HT) },
            new[] { C("i3-13100 / F", 4.5, 4, 0, HT), C("i5-13400 / F", 4.6, 6, 4, HT), C("i5-13500", 4.8, 6, 8, HT), C("i5-13600K / KF", 5.1, 6, 8, HT),
                    C("i7-13700 / F", 5.2, 8, 8, HT), C("i7-13700K / KF", 5.4, 8, 8, HT), C("i9-13900 / F", 5.6, 8, 16, HT), C("i9-13900K / KF", 5.8, 8, 16, HT),
                    C("i9-13900KS", 6.0, 8, 16, HT) },
            new[] { C("i3-14100 / F", 4.7, 4, 0, HT), C("i5-14400 / F", 4.7, 6, 4, HT), C("i5-14500", 5.0, 6, 8, HT), C("i5-14600K / KF", 5.3, 6, 8, HT),
                    C("i7-14700 / F", 5.4, 8, 12, HT), C("i7-14700K / KF", 5.6, 8, 12, HT), C("i9-14900 / F", 5.8, 8, 16, HT), C("i9-14900K / KF", 6.0, 8, 16, HT),
                    C("i9-14900KS", 6.2, 8, 16, HT) },
            new[] { C("Ultra 5 225 / F", 4.9, 6, 4), C("Ultra 5 235", 5.0, 6, 8), C("Ultra 5 245K / KF", 5.2, 6, 8), C("Ultra 5 250K Plus", 5.3, 6, 12),
                    C("Ultra 7 265 / F", 5.3, 8, 12), C("Ultra 7 265K / KF", 5.5, 8, 12), C("Ultra 7 270K Plus", 5.4, 8, 16), C("Ultra 9 285", 5.6, 8, 16),
                    C("Ultra 9 285K", 5.7, 8, 16) },
            new[] { C("Ryzen 3 1200", 3.4, 4), C("Ryzen 5 1600", 3.6, 6, 0, HT), C("Ryzen 5 1600X", 4.0, 6, 0, HT), C("Ryzen 7 1700", 3.7, 8, 0, HT),
                    C("Ryzen 7 1800X", 4.0, 8, 0, HT), C("Ryzen 5 2600", 3.9, 6, 0, HT), C("Ryzen 5 2600X", 4.2, 6, 0, HT), C("Ryzen 7 2700", 4.1, 8, 0, HT),
                    C("Ryzen 7 2700X", 4.3, 8, 0, HT), C("Ryzen 5 3400G", 4.2, 4, 0, HT) },
            new[] { C("Ryzen 3 3100", 3.9, 4, 0, HT), C("Ryzen 3 3300X", 4.3, 4, 0, HT), C("Ryzen 5 3600", 4.2, 6, 0, HT), C("Ryzen 5 3600X", 4.4, 6, 0, HT),
                    C("Ryzen 5 3600XT", 4.5, 6, 0, HT), C("Ryzen 7 3700X", 4.4, 8, 0, HT), C("Ryzen 7 3800X", 4.5, 8, 0, HT), C("Ryzen 7 3800XT", 4.7, 8, 0, HT),
                    C("Ryzen 9 3900X", 4.6, 12, 0, HT), C("Ryzen 9 3900XT", 4.7, 12, 0, HT), C("Ryzen 9 3950X", 4.7, 16, 0, HT) },
            new[] { C("Ryzen 5 5500", 4.2, 6, 0, HT), C("Ryzen 5 5600", 4.4, 6, 0, HT), C("Ryzen 5 5600G", 4.4, 6, 0, HT), C("Ryzen 5 5600X", 4.6, 6, 0, HT),
                    C("Ryzen 5 5600X3D", 4.4, 6, 0, HT), C("Ryzen 7 5700G", 4.6, 8, 0, HT), C("Ryzen 7 5700X", 4.6, 8, 0, HT), C("Ryzen 7 5700X3D", 4.1, 8, 0, HT),
                    C("Ryzen 7 5800X", 4.7, 8, 0, HT), C("Ryzen 7 5800X3D", 4.5, 8, 0, HT), C("Ryzen 9 5900X", 4.8, 12, 0, HT), C("Ryzen 9 5950X", 4.9, 16, 0, HT) },
            new[] { C("Ryzen 5 7500F", 5.0, 6, 0, HT), C("Ryzen 5 7600", 5.1, 6, 0, HT), C("Ryzen 5 7600X", 5.3, 6, 0, HT), C("Ryzen 7 7700", 5.3, 8, 0, HT),
                    C("Ryzen 7 7700X", 5.4, 8, 0, HT), C("Ryzen 7 7800X3D", 5.0, 8, 0, HT), C("Ryzen 9 7900", 5.4, 12, 0, HT), C("Ryzen 9 7900X", 5.6, 12, 0, HT),
                    C("Ryzen 9 7900X3D", 5.6, 12, 0, HT), C("Ryzen 9 7950X", 5.7, 16, 0, HT), C("Ryzen 9 7950X3D", 5.7, 16, 0, HT) },
            new[] { C("Ryzen 5 9600", 5.2, 6, 0, HT), C("Ryzen 5 9600X", 5.4, 6, 0, HT), C("Ryzen 7 9700X", 5.5, 8, 0, HT), C("Ryzen 7 9800X3D", 5.2, 8, 0, HT),
                    C("Ryzen 7 9850X3D", 5.6, 8, 0, HT), C("Ryzen 9 9900X", 5.6, 12, 0, HT), C("Ryzen 9 9900X3D", 5.5, 12, 0, HT), C("Ryzen 9 9950X", 5.7, 16, 0, HT),
                    C("Ryzen 9 9950X3D", 5.7, 16, 0, HT) },
        };

        // GPU de bureau : TFLOPS FP32 de la fiche = unités de calcul × fréquence boost × 2 (× 4 pour les Radeon RX 7000 / 9000, comme sur la fiche AMD) ; VRAM en Go
        struct ModeleGpu { public string Nom; public double Tf, TfMin; public int Go; }   // Tf = TFLOPS max ; TfMin = version la moins puissante (portables)
        static ModeleGpu G(string n, int unites, int mhz, int go, int facteur = 2) => new ModeleGpu { Nom = n, Tf = unites * (double)mhz * facteur / 1e6, TfMin = unites * (double)mhz * facteur / 1e6, Go = go };
        // GPU portable : fréquence boost de la fiche, de la version la moins puissante à la plus puissante (selon la puissance que lui donne le fabricant du portable, TGP)
        static ModeleGpu GP(string n, int unites, int mhzMin, int mhzMax, int go, int facteur = 2) => new ModeleGpu { Nom = n, Tf = unites * (double)mhzMax * facteur / 1e6, TfMin = unites * (double)mhzMin * facteur / 1e6, Go = go };

        // Même ordre que GensGpu
        static readonly ModeleGpu[][] ModelesGpu =
        {
            new[] { G("GTX 1050", 640, 1455, 2), G("GTX 1050 Ti", 768, 1392, 4), G("GTX 1060", 1152, 1708, 3), G("GTX 1060", 1280, 1708, 6), G("GTX 1070", 1920, 1683, 8),
                    G("GTX 1070 Ti", 2432, 1683, 8), G("GTX 1080", 2560, 1733, 8), G("GTX 1080 Ti", 3584, 1582, 11) },
            new[] { G("GTX 1650", 896, 1665, 4), G("GTX 1650 Super", 1280, 1725, 4), G("GTX 1660", 1408, 1785, 6), G("GTX 1660 Super", 1408, 1785, 6),
                    G("GTX 1660 Ti", 1536, 1770, 6), G("RTX 2060", 1920, 1680, 6), G("RTX 2060", 2176, 1650, 12), G("RTX 2060 Super", 2176, 1650, 8),
                    G("RTX 2070", 2304, 1620, 8), G("RTX 2070 Super", 2560, 1770, 8), G("RTX 2080", 2944, 1710, 8), G("RTX 2080 Super", 3072, 1815, 8),
                    G("RTX 2080 Ti", 4352, 1545, 11) },
            new[] { G("RTX 3050", 2304, 1470, 6), G("RTX 3050", 2560, 1777, 8), G("RTX 3060", 3584, 1777, 8), G("RTX 3060", 3584, 1777, 12), G("RTX 3060 Ti", 4864, 1665, 8),
                    G("RTX 3070", 5888, 1725, 8), G("RTX 3070 Ti", 6144, 1770, 8), G("RTX 3080", 8704, 1710, 10), G("RTX 3080", 8960, 1845, 12),
                    G("RTX 3080 Ti", 10240, 1665, 12), G("RTX 3090", 10496, 1695, 24), G("RTX 3090 Ti", 10752, 1860, 24) },
            new[] { G("RTX 4060", 3072, 2460, 8), G("RTX 4060 Ti", 4352, 2535, 8), G("RTX 4060 Ti", 4352, 2535, 16), G("RTX 4070", 5888, 2475, 12),
                    G("RTX 4070 Super", 7168, 2475, 12), G("RTX 4070 Ti", 7680, 2610, 12), G("RTX 4070 Ti Super", 8448, 2610, 16), G("RTX 4080", 9728, 2505, 16),
                    G("RTX 4080 Super", 10240, 2550, 16), G("RTX 4090", 16384, 2520, 24) },
            new[] { G("RTX 5050", 2560, 2570, 8), G("RTX 5060", 3840, 2497, 8), G("RTX 5060 Ti", 4608, 2572, 8), G("RTX 5060 Ti", 4608, 2572, 16),
                    G("RTX 5070", 6144, 2512, 12), G("RTX 5070 Ti", 8960, 2452, 16), G("RTX 5080", 10752, 2617, 16), G("RTX 5090", 21760, 2407, 32) },
            new[] { G("RX 5500 XT", 1408, 1845, 4), G("RX 5500 XT", 1408, 1845, 8), G("RX 5600 XT", 2304, 1560, 6), G("RX 5700", 2304, 1725, 8), G("RX 5700 XT", 2560, 1905, 8) },
            new[] { G("RX 6400", 768, 2321, 4), G("RX 6500 XT", 1024, 2815, 4), G("RX 6600", 1792, 2491, 8), G("RX 6600 XT", 2048, 2589, 8), G("RX 6650 XT", 2048, 2635, 8),
                    G("RX 6700", 2304, 2450, 10), G("RX 6700 XT", 2560, 2581, 12), G("RX 6750 XT", 2560, 2600, 12), G("RX 6800", 3840, 2105, 16),
                    G("RX 6800 XT", 4608, 2250, 16), G("RX 6900 XT", 5120, 2250, 16), G("RX 6950 XT", 5120, 2310, 16) },
            new[] { G("RX 7600", 2048, 2655, 8, 4), G("RX 7600 XT", 2048, 2755, 16, 4), G("RX 7700 XT", 3456, 2544, 12, 4), G("RX 7800 XT", 3840, 2430, 16, 4),
                    G("RX 7900 GRE", 5120, 2245, 16, 4), G("RX 7900 XT", 5376, 2400, 20, 4), G("RX 7900 XTX", 6144, 2500, 24, 4) },
            new[] { G("RX 9060 XT", 2048, 3130, 8, 4), G("RX 9060 XT", 2048, 3130, 16, 4), G("RX 9070 GRE", 3072, 2790, 12, 4), G("RX 9070", 3584, 2520, 16, 4),
                    G("RX 9070 XT", 4096, 2970, 16, 4) },
            new[] { G("Arc A380", 1024, 2450, 6), G("Arc A580", 3072, 2000, 8), G("Arc A750", 3584, 2400, 8), G("Arc A770", 4096, 2400, 8), G("Arc A770", 4096, 2400, 16) },
            new[] { G("Arc B570", 2304, 2500, 10), G("Arc B580", 2560, 2670, 12) },
            new[] { G("GTX 950", 768, 1188, 2), G("GTX 960", 1024, 1178, 2), G("GTX 960", 1024, 1178, 4), G("GTX 970", 1664, 1178, 4), G("GTX 980", 2048, 1216, 4),
                    G("GTX 980 Ti", 2816, 1075, 6) },
            new[] { G("RX 460", 896, 1200, 4), G("RX 470", 2048, 1206, 4), G("RX 480", 2304, 1266, 8), G("RX 560", 1024, 1275, 4), G("RX 570", 2048, 1244, 4),
                    G("RX 570", 2048, 1244, 8), G("RX 580", 2304, 1340, 4), G("RX 580", 2304, 1340, 8), G("RX 590", 2304, 1545, 8) },
            new[] { G("RX Vega 56", 3584, 1471, 8), G("RX Vega 64", 4096, 1546, 8), G("Radeon VII", 3840, 1750, 16) },
        };

        // GPU portable donné directement en TFLOPS de la fiche (quand le constructeur publie le chiffre)
        static ModeleGpu GT(string n, double tf, int go) => new ModeleGpu { Nom = n, Tf = tf, TfMin = tf, Go = go };

        // GPU portables, même ordre que GensGpu. Nvidia : cœurs CUDA et fréquence boost de la fiche, de la version la moins puissante à la plus puissante
        // (nvidia.com, comparatifs portables RTX 30 / 40 / 50 ; RTX 20 : Wikipédia, Max-Q à standard). AMD : Wikipédia et fiches AMD (RX 6000M : une seule
        // fréquence, la « game clock »). Intel : fréquence graphique de la fiche Intel. Pas de fiche portable fiable trouvée pour GTX 10, GTX 16 et RX 5000M.
        static readonly ModeleGpu[][] ModelesGpuPortable =
        {
            new ModeleGpu[0],
            new[] { GP("RTX 2060 Laptop", 1920, 1175, 1200, 6), GP("RTX 2070 Laptop", 2304, 1185, 1440, 8), GP("RTX 2070 Super Laptop", 2560, 1155, 1380, 8),
                    GP("RTX 2080 Laptop", 2944, 1095, 1590, 8), GP("RTX 2080 Super Laptop", 3072, 1080, 1560, 8) },
            new[] { GP("RTX 3050 Laptop", 2048, 990, 1740, 4), GP("RTX 3050 Ti Laptop", 2560, 1035, 1695, 4), GP("RTX 3060 Laptop", 3840, 1283, 1703, 6),
                    GP("RTX 3070 Laptop", 5120, 1290, 1620, 8), GP("RTX 3070 Ti Laptop", 5888, 1035, 1485, 8), GP("RTX 3080 Laptop", 6144, 1245, 1710, 8),
                    GP("RTX 3080 Laptop", 6144, 1245, 1710, 16), GP("RTX 3080 Ti Laptop", 7424, 1125, 1590, 16) },
            new[] { GP("RTX 4050 Laptop", 2560, 1605, 2370, 6), GP("RTX 4060 Laptop", 3072, 1470, 2370, 8), GP("RTX 4070 Laptop", 4608, 1230, 2175, 8),
                    GP("RTX 4080 Laptop", 7424, 1350, 2280, 12), GP("RTX 4090 Laptop", 9728, 1455, 2040, 16) },
            new[] { GP("RTX 5050 Laptop", 2560, 1500, 2662, 8), GP("RTX 5060 Laptop", 3328, 1455, 2497, 8), GP("RTX 5070 Laptop", 4608, 1425, 2347, 8),
                    GP("RTX 5070 Ti Laptop", 5888, 1447, 2220, 12), GP("RTX 5080 Laptop", 7680, 1500, 2287, 16), GP("RTX 5090 Laptop", 10496, 1597, 2160, 24) },
            new ModeleGpu[0],
            new[] { GT("RX 6500M", 5.0, 4), GT("RX 6550M", 5.8, 4), GT("RX 6600S", 7.8, 4), GT("RX 6600M", 7.8, 8), GT("RX 6700S", 7.9, 8), GT("RX 6650M", 8.9, 8),
                    GT("RX 6800S", 9.2, 8), GT("RX 6650M XT", 10.0, 8), GT("RX 6700M", 10.6, 10), GT("RX 6800M", 11.8, 12), GT("RX 6850M XT", 13.2, 12) },
            new[] { GP("RX 7600S", 1792, 2200, 2200, 8, 4), GP("RX 7600M", 1792, 2410, 2410, 8, 4), GP("RX 7700S", 2048, 2500, 2500, 8, 4),
                    GP("RX 7600M XT", 2048, 2615, 2615, 8, 4), GP("RX 7900M", 4608, 2090, 2090, 16, 4), GT("RX 7800M", 39.0, 12) },
            new ModeleGpu[0],
            new[] { GP("Arc A370M", 1024, 1550, 1550, 4), GP("Arc A550M", 2048, 900, 900, 8), GP("Arc A730M", 3072, 1100, 1100, 12), GP("Arc A770M", 4096, 1650, 1650, 16) },
            new ModeleGpu[0], new ModeleGpu[0], new ModeleGpu[0], new ModeleGpu[0],
        };

        // Processeurs portables de jeu (séries H, HX, HS ; Lunar Lake V), même ordre que GensCpu : fréquence turbo max, cœurs performants, cœurs efficaces
        // (Intel : E + LP-E ; AMD Zen 5c comptés comme E), HT / SMT. Fiches Intel / AMD et Wikipédia (décembre 2026).
        static readonly ModeleCpu[][] ModelesCpuPortable =
        {
            new[] { C("i7-6700HQ", 3.5, 4, 0, HT), C("i7-7700HQ", 3.8, 4, 0, HT), C("i5-8300H", 4.0, 4, 0, HT), C("i7-8750H", 4.1, 6, 0, HT), C("i9-8950HK", 4.8, 6, 0, HT) },
            new[] { C("i5-9300H", 4.1, 4, 0, HT), C("i7-9750H", 4.5, 6, 0, HT), C("i9-9880H", 4.8, 8, 0, HT), C("i9-9980HK", 5.0, 8, 0, HT) },
            new[] { C("i5-10300H", 4.5, 4, 0, HT), C("i5-10500H", 4.5, 6, 0, HT), C("i7-10750H", 5.0, 6, 0, HT), C("i7-10870H", 5.0, 8, 0, HT),
                    C("i9-10885H", 5.3, 8, 0, HT), C("i9-10980HK", 5.3, 8, 0, HT) },
            new[] { C("i5-11400H", 4.5, 6, 0, HT), C("i7-11800H", 4.6, 8, 0, HT), C("i9-11900H", 4.9, 8, 0, HT), C("i9-11980HK", 5.0, 8, 0, HT) },
            new[] { C("i5-12450H", 4.4, 4, 4, HT), C("i5-12500H", 4.5, 4, 8, HT), C("i7-12650H", 4.7, 6, 4, HT), C("i7-12700H", 4.7, 6, 8, HT),
                    C("i9-12900H", 5.0, 6, 8, HT), C("i7-12800HX", 4.8, 8, 8, HT), C("i9-12900HX", 5.0, 8, 8, HT) },
            new[] { C("i5-13420H", 4.6, 4, 4, HT), C("i5-13500H", 4.7, 4, 8, HT), C("i7-13620H", 4.9, 6, 4, HT), C("i7-13700H", 5.0, 6, 8, HT),
                    C("i9-13900H", 5.4, 6, 8, HT), C("i5-13450HX", 4.6, 6, 4, HT), C("i7-13650HX", 4.9, 6, 8, HT), C("i7-13700HX", 5.0, 8, 8, HT),
                    C("i9-13900HX", 5.4, 8, 16, HT), C("i9-13980HX", 5.6, 8, 16, HT) },
            new[] { C("Ultra 5 125H", 4.5, 4, 10, HT), C("Ultra 7 155H", 4.8, 6, 10, HT), C("Ultra 9 185H", 5.1, 6, 10, HT), C("i5-14450HX", 4.8, 6, 4, HT),
                    C("i5-14500HX", 4.9, 6, 8, HT), C("i7-14650HX", 5.2, 8, 8, HT), C("i7-14700HX", 5.5, 8, 12, HT), C("i9-14900HX", 5.8, 8, 16, HT) },
            new[] { C("Ultra 7 258V", 4.8, 4, 4), C("Ultra 5 225H", 4.9, 4, 10), C("Ultra 7 255H", 5.1, 6, 10), C("Ultra 9 285H", 5.4, 6, 10),
                    C("Ultra 5 245HX", 5.1, 6, 8), C("Ultra 7 255HX", 5.2, 8, 12), C("Ultra 9 275HX", 5.4, 8, 16) },
            new[] { C("Ryzen 5 3550H", 3.7, 4, 0, HT), C("Ryzen 7 3750H", 4.0, 4, 0, HT) },
            new[] { C("Ryzen 5 4600H", 4.0, 6, 0, HT), C("Ryzen 7 4800H", 4.2, 8, 0, HT), C("Ryzen 9 4900H", 4.4, 8, 0, HT) },
            new[] { C("Ryzen 5 5600H", 4.2, 6, 0, HT), C("Ryzen 7 5800H", 4.4, 8, 0, HT), C("Ryzen 9 5900HX", 4.6, 8, 0, HT), C("Ryzen 9 5980HX", 4.8, 8, 0, HT),
                    C("Ryzen 5 6600H", 4.5, 6, 0, HT), C("Ryzen 7 6800H", 4.7, 8, 0, HT), C("Ryzen 9 6900HX", 4.9, 8, 0, HT), C("Ryzen 7 7735HS", 4.75, 8, 0, HT) },
            new[] { C("Ryzen 7 7840HS", 5.1, 8, 0, HT), C("Ryzen 9 7940HS", 5.2, 8, 0, HT), C("Ryzen 7 8845HS", 5.1, 8, 0, HT), C("Ryzen 9 8945HS", 5.2, 8, 0, HT),
                    C("Ryzen 7 7745HX", 5.1, 8, 0, HT), C("Ryzen 9 7845HX", 5.2, 12, 0, HT), C("Ryzen 9 7945HX", 5.4, 16, 0, HT), C("Ryzen 9 7945HX3D", 5.4, 16, 0, HT) },
            new[] { C("Ryzen AI 7 350", 5.0, 4, 4, HT, 16), C("Ryzen AI 9 365", 5.0, 4, 6, HT, 20), C("Ryzen AI 9 HX 370", 5.1, 4, 8, HT, 24),
                    C("Ryzen 9 9955HX", 5.4, 16, 0, HT), C("Ryzen 9 9955HX3D", 5.4, 16, 0, HT) },
        };

        // Libellés des générations quand le choix est sur « Portable »
        static readonly string[] GensGpuPortable = { "GeForce GTX 10", "GeForce GTX 16 / RTX 20", "GeForce RTX 30", "GeForce RTX 40", "GeForce RTX 50",
                                                     "Radeon RX 5000M", "Radeon RX 6000M / 6000S", "Radeon RX 7000M / 7000S", "Radeon RX 9000", "Intel Arc A (portables)", "Intel Arc B",
                                                     "GeForce GTX 900", "Radeon RX 400 / 500", "Radeon RX Vega" };
        static readonly string[] GensCpuPortable = { "Intel 6e à 8e gén.", "Intel 9e gén.", "Intel 10e gén.", "Intel 11e gén.", "Intel 12e gén.", "Intel 13e gén.",
                                                     "Intel 14e gén. / Core Ultra 100", "Intel Core Ultra 200", "AMD Ryzen 2000 / 3000 (Zen, Zen+)", "AMD Ryzen 4000 (Zen 2)",
                                                     "AMD Ryzen 5000 / 6000 / 7035 (Zen 3)", "AMD Ryzen 7040 / 7045 / 8040 (Zen 4)", "AMD Ryzen AI 300 / 9000HX (Zen 5)" };

        // Noms du modèle sous une forme comparable : « i7-9700K / KF » → I7-9700K, I7-9700KF ; « Ryzen 7 5800X3D » → RYZEN75800X3D
        static IEnumerable<string> ClesModele(string nom)
        {
            var parts = nom.Split(new[] { " / " }, StringSplitOptions.None);
            string premier = parts[0].ToUpperInvariant().Replace(" ", "");
            yield return premier;
            string baseNum = Regex.Replace(premier, @"[A-Z]+$", "");
            foreach (var suf in parts.Skip(1)) yield return baseNum + suf.ToUpperInvariant().Replace(" ", "");
        }

        // Clé du processeur de ce PC, ex. « Intel(R) Core(TM) i7-9700 CPU @ 3.00GHz » → I7-9700 ; null si non reconnu
        static string CleCpuPc(string n)
        {
            if (string.IsNullOrEmpty(n)) return null;
            string u = n.ToUpperInvariant();
            var m = Regex.Match(u, @"ULTRA\s*([3579])\s+(\d{3}[A-Z]*)(\s+PLUS)?");
            if (m.Success) return "ULTRA" + m.Groups[1].Value + m.Groups[2].Value + (m.Groups[3].Success ? "PLUS" : "");
            m = Regex.Match(u, @"RYZEN\s+AI\s+([3579])\s+(?:PRO\s+)?(HX\s+)?(\d{3})");
            if (m.Success) return "RYZENAI" + m.Groups[1].Value + (m.Groups[2].Success ? "HX" : "") + m.Groups[3].Value;
            m = Regex.Match(u, @"I[3579]-\d{4,5}[A-Z]*");
            if (m.Success) return m.Value;
            m = Regex.Match(u, @"RYZEN\s+([3579])\s+(?:PRO\s+)?(\d{4}[A-Z0-9]*)");
            if (m.Success) return "RYZEN" + m.Groups[1].Value + m.Groups[2].Value;
            return null;
        }

        static string CleGpu(string n)
        {
            if (string.IsNullOrEmpty(n)) return null;
            string u = " " + n.ToUpperInvariant().Replace("(R)", "").Replace("(TM)", "") + " ";
            foreach (var mot in new[] { " NVIDIA ", " GEFORCE ", " AMD ", " RADEON ", " INTEL ", " GRAPHICS ", " GPU " }) u = u.Replace(mot, " ");
            return u.Replace(" ", "");
        }

        // Nom court affiché pour la ligne « ce PC » : « Intel Core i7-9700 » → « i7-9700 » ; « GeForce RTX 3080 Laptop » → « RTX 3080 Laptop »
        static string NomModelePc(string n)
        {
            n = NomCourt(n);
            if (n == null) return null;
            n = Regex.Replace(n, @"^(Intel Core |Intel |AMD Radeon |AMD |GeForce |Radeon )", "");
            n = Regex.Replace(n, @"^Core ", "");
            n = Regex.Replace(n, @"\s+(w/|with)\s+Radeon.*$", "", RegexOptions.IgnoreCase);
            return Regex.Replace(n, @"\s+\d+-Core$", "");
        }

        static string TexteCoeurs(ModeleCpu c)
        {
            int t = c.T > 0 ? c.T : c.P * (c.Ht ? 2 : 1) + c.E;
            if (c.E > 0) return $"{c.P} P + {c.E} E" + (c.Ht ? $" / {t} t." : "");
            return $"{c.P} cœurs" + (c.Ht ? $" / {t} t." : "");
        }

        // Place la ligne « ce PC » avant le premier modèle de valeur plus haute
        static void InsererPc(List<LigneModele> l, LigneModele pc, double v)
        {
            pc.Tri = v;
            int i = l.FindIndex(m => m.Tri > v);
            if (i < 0) l.Add(pc); else l.Insert(i, pc);
        }

        static string TexteTf(double v) => v.ToString("0.0", IC) + " TFLOPS";
        static string TexteTfPlage(double a, double b) => a.ToString("0.0", IC) + " à " + b.ToString("0.0", IC) + " TFLOPS";

        // Clé GPU sans « Laptop » / « Max-Q », pour reconnaître un GPU portable que Windows nomme comme la carte de bureau (GTX 10)
        static string CleGpuSansType(string n) { var k = CleGpu(n); return k == null ? null : k.Replace("LAPTOP", "").Replace("WITHMAX-QDESIGN", "").Replace("MAX-Q", ""); }

        // Type du processeur d'après son nom : suffixes portables Intel (H, HX, HK, HS, U, Y, P, G1-G7, V), AMD (U, H, HS, HX, Ryzen AI, Z)
        static bool CpuEstPortable(string n)
        {
            if (string.IsNullOrEmpty(n)) return false;
            string u = n.ToUpperInvariant();
            if (u.Contains("RYZEN AI") || Regex.IsMatch(u, @"RYZEN\s+Z\d")) return true;
            var m = Regex.Match(u, @"ULTRA\s*[3579]\s+\d{3}([A-Z]*)");
            if (m.Success) return Regex.IsMatch(m.Groups[1].Value, "^(H|HX|U|V|HL)$");
            m = Regex.Match(u, @"I[3579]-\d{4,5}([A-Z]*\d?)");
            if (m.Success) return Regex.IsMatch(m.Groups[1].Value, "^(H|HK|HX|HS|HQ|U|Y|P|G\\d|MQ|HL)");
            m = Regex.Match(u, @"RYZEN\s+\d\s+(?:PRO\s+)?\d{4}([A-Z]*)");
            if (m.Success) return Regex.IsMatch(m.Groups[1].Value, "^(U|H|HS|HX)");
            return false;
        }

        // Type du GPU d'après son nom : « Laptop GPU », « Max-Q », Radeon RX ####M / ####S, Arc A###M
        static bool GpuEstPortable(string n)
        {
            if (string.IsNullOrEmpty(n)) return false;
            string u = n.ToUpperInvariant();
            return u.Contains("LAPTOP") || u.Contains("MOBILE") || u.Contains("MAX-Q") || Regex.IsMatch(u, @"RX\s*\d{4}\s*(M|S|M XT)\b") || Regex.IsMatch(u, @"ARC\s*A\d{3}M");
        }
    }
}
