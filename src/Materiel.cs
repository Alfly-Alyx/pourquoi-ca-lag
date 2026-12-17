using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Text;

namespace DetecteurLags
{
    // Profil matériel relevé une fois au début de la session (enregistré dans session.txt, préfixe "Mat_")
    static class Materiel
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        static IEnumerable<ManagementObject> Wmi(string requete, string scope = null)
        {
            var res = new List<ManagementObject>();
            try
            {
                using (var s = scope == null ? new ManagementObjectSearcher(requete) : new ManagementObjectSearcher(new ManagementScope(scope), new ObjectQuery(requete)))
                    foreach (ManagementObject o in s.Get()) res.Add(o);
            }
            catch { }
            return res;
        }

        // MSFT_Partition.DriveLetter est un char16 : System.Management le rend en System.Char (ou parfois en entier)
        static char LettreWmi(ManagementObject o)
        {
            try
            {
                var v = o["DriveLetter"];
                if (v is char c) return c;
                if (v is string s && s.Length > 0) return s[0];
                if (v != null) { int i = Convert.ToInt32(v, Inv); return i > 0 ? (char)i : '\0'; }
            }
            catch { }
            return '\0';
        }

        static string Txt(ManagementObject o, string p) { try { return o[p]?.ToString()?.Trim() ?? ""; } catch { return ""; } }
        static double? Nb(ManagementObject o, string p) { try { var v = o[p]; return v == null ? (double?)null : Convert.ToDouble(v, Inv); } catch { return null; } }

        public static Dictionary<string, string> Relever(string cheminJeu, string nvidiaSmi)
        {
            var m = new Dictionary<string, string>();
            // CPU
            var cpu = Wmi("SELECT Name, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed, L2CacheSize, L3CacheSize FROM Win32_Processor").ToList();
            if (cpu.Count > 0)
            {
                m["CPU_Nom"] = Txt(cpu[0], "Name");
                m["CPU_Coeurs"] = cpu.Sum(c => Nb(c, "NumberOfCores") ?? 0).ToString(Inv);
                m["CPU_Threads"] = cpu.Sum(c => Nb(c, "NumberOfLogicalProcessors") ?? 0).ToString(Inv);
                m["CPU_BaseMHz"] = (Nb(cpu[0], "MaxClockSpeed") ?? 0).ToString(Inv);
                m["CPU_L2Ko"] = (Nb(cpu[0], "L2CacheSize") ?? 0).ToString(Inv);
                m["CPU_L3Ko"] = (Nb(cpu[0], "L3CacheSize") ?? 0).ToString(Inv);
            }
            // RAM
            var ram = Wmi("SELECT Capacity, Speed, ConfiguredClockSpeed, DeviceLocator FROM Win32_PhysicalMemory").ToList();
            if (ram.Count > 0)
            {
                double tot = ram.Sum(r => Nb(r, "Capacity") ?? 0);
                m["RAM_TotalMo"] = Math.Round(tot / 1048576).ToString(Inv);
                m["RAM_Modules"] = ram.Count.ToString(Inv);
                double mhz = ram.Select(r => Nb(r, "ConfiguredClockSpeed") ?? Nb(r, "Speed") ?? 0).Where(x => x > 0).DefaultIfEmpty(0).Min();
                m["RAM_MHz"] = mhz.ToString(Inv);
                m["RAM_Detail"] = string.Join(" + ", ram.Select(r => Math.Round((Nb(r, "Capacity") ?? 0) / 1073741824.0) + " Go"));
            }
            // GPU
            var gpus = Wmi("SELECT Name, DriverVersion FROM Win32_VideoController").ToList();
            if (gpus.Count > 0) m["GPU_Liste"] = string.Join(" | ", gpus.Select(g => Txt(g, "Name")));
            if (nvidiaSmi != null)
            {
                foreach (var champ in new[] { "name", "driver_version", "memory.total", "pcie.link.gen.current", "pcie.link.gen.max",
                                              "pcie.link.width.current", "pcie.link.width.max", "power.limit", "clocks.max.gr", "clocks.max.mem", "temperature.gpu.tlimit" })
                {
                    string o = Executer(nvidiaSmi, "--query-gpu=" + champ + " --format=csv,noheader,nounits");
                    if (o == null) continue;
                    o = o.Split('\n')[0].Trim();
                    if (o.Length == 0 || o.Contains("N/A") || o.Contains("not a valid") || o.Contains("Invalid") || o.Contains("Not Supported")) continue;
                    m["NV_" + champ] = o;
                }
            }
            // Disque du jeu
            if (!string.IsNullOrEmpty(cheminJeu))
            {
                m["Jeu_Chemin"] = cheminJeu;
                string racine = Path.GetPathRoot(cheminJeu) ?? "";
                if (racine.Length >= 2 && racine[1] == ':')
                {
                    char lettre = char.ToUpperInvariant(racine[0]);
                    m["Jeu_Lecteur"] = lettre + ":";
                    const string st = @"\\.\root\Microsoft\Windows\Storage";
                    string numDisque = null;
                    foreach (var p in Wmi("SELECT DiskNumber, DriveLetter FROM MSFT_Partition", st))
                    {
                        char dl = LettreWmi(p);
                        if (dl != '\0' && char.ToUpperInvariant(dl) == lettre) { numDisque = Txt(p, "DiskNumber"); break; }
                    }
                    if (numDisque != null)
                    {
                        foreach (var d in Wmi("SELECT DeviceId, FriendlyName, MediaType, BusType FROM MSFT_PhysicalDisk", st))
                        {
                            if (Txt(d, "DeviceId") != numDisque) continue;
                            m["Disque_Nom"] = Txt(d, "FriendlyName");
                            int mt = (int)(Nb(d, "MediaType") ?? 0), bt = (int)(Nb(d, "BusType") ?? 0);
                            m["Disque_Type"] = mt == 3 ? "HDD" : mt == 4 ? "SSD" : mt == 5 ? "SSD" : "";
                            m["Disque_Bus"] = bt == 17 ? "NVMe" : bt == 11 ? "SATA" : bt == 7 ? "USB" : bt == 8 ? "RAID" : bt == 3 ? "ATA" : bt == 18 ? "SCM" : bt.ToString(Inv);
                        }
                    }
                    if (!m.ContainsKey("Disque_Type") || m["Disque_Type"] == "")
                    {
                        string nom = m.ContainsKey("Disque_Nom") ? m["Disque_Nom"] : "";
                        if (m.ContainsKey("Disque_Bus") && m["Disque_Bus"] == "NVMe") m["Disque_Type"] = "SSD";
                        else if (nom.IndexOf("SSD", StringComparison.OrdinalIgnoreCase) >= 0 || nom.IndexOf("NVMe", StringComparison.OrdinalIgnoreCase) >= 0) m["Disque_Type"] = "SSD";
                        else m["Disque_Type"] = "Inconnu";
                    }
                }
            }
            // Alimentation
            string plan = Executer("powercfg.exe", "/getactivescheme");
            if (plan != null)
            {
                int a = plan.IndexOf('('), b = plan.LastIndexOf(')');
                m["Alim_Plan"] = a >= 0 && b > a ? plan.Substring(a + 1, b - a - 1) : plan.Trim();
            }
            return m;
        }

        static string Executer(string exe, string args)
        {
            try
            {
                var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                using (var p = Process.Start(psi))
                {
                    Outils.Rattacher(p);
                    string o = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(5000);
                    return p.ExitCode == 0 ? o : null;
                }
            }
            catch { return null; }
        }

        public static string Get(Dictionary<string, string> m, string k) => m != null && m.TryGetValue(k, out var v) && !string.IsNullOrEmpty(v) ? v : null;
        public static double? GetNb(Dictionary<string, string> m, string k) => Outils.Num(Get(m, k));

        static string Mo(double? ko) => ko.HasValue && ko > 0 ? (ko.Value >= 1024 ? (ko.Value / 1024).ToString("0.#", Inv) + " Mo" : ko.Value.ToString("0", Inv) + " Ko") : "?";

        public static string Texte(Dictionary<string, string> m)
        {
            if (m == null || m.Count == 0) return "Profil matériel non disponible (session enregistrée avec une ancienne version).";
            var sb = new StringBuilder();
            Action<string, string> L = (a, b) => { if (b != null) sb.AppendLine(string.Format("{0,-24} {1}", a, b)); };
            L("Processeur", Get(m, "CPU_Nom"));
            L("Cœurs / threads", Get(m, "CPU_Coeurs") != null ? Get(m, "CPU_Coeurs") + " cœurs, " + Get(m, "CPU_Threads") + " threads" : null);
            L("Fréquence de base", Get(m, "CPU_BaseMHz") != null ? Get(m, "CPU_BaseMHz") + " MHz" : null);
            L("Cache L2 / L3", Mo(GetNb(m, "CPU_L2Ko")) + " / " + Mo(GetNb(m, "CPU_L3Ko")));
            L("RAM", Get(m, "RAM_TotalMo") != null ? (GetNb(m, "RAM_TotalMo") / 1024)?.ToString("0.#", Inv) + " Go (" + Get(m, "RAM_Detail") + ") à " + Get(m, "RAM_MHz") + " MHz" : null);
            L("Carte(s) graphique(s)", Get(m, "GPU_Liste"));
            L("GPU NVIDIA", Get(m, "NV_name"));
            L("Pilote NVIDIA", Get(m, "NV_driver_version"));
            L("VRAM", Get(m, "NV_memory.total") != null ? Get(m, "NV_memory.total") + " Mo" : null);
            L("Lien PCIe (au démarrage)", Get(m, "NV_pcie.link.gen.current") != null ? "Gen " + Get(m, "NV_pcie.link.gen.current") + " x" + Get(m, "NV_pcie.link.width.current") + "  (max possible : Gen " + Get(m, "NV_pcie.link.gen.max") + " x" + Get(m, "NV_pcie.link.width.max") + ")" : null);
            L("Limite de puissance GPU", Get(m, "NV_power.limit") != null ? Get(m, "NV_power.limit") + " W" : null);
            L("Fréquence max GPU", Get(m, "NV_clocks.max.gr") != null ? Get(m, "NV_clocks.max.gr") + " MHz" : null);
            L("Jeu", Get(m, "Jeu_Chemin"));
            L("Disque du jeu", Get(m, "Jeu_Lecteur") != null ? Get(m, "Jeu_Lecteur") + "  " + (Get(m, "Disque_Nom") ?? "?") + "  —  " + (Get(m, "Disque_Type") ?? "?") + (Get(m, "Disque_Bus") != null ? " " + Get(m, "Disque_Bus") : "") : null);
            L("Mode d'alimentation", Get(m, "Alim_Plan"));
            return sb.ToString();
        }
    }
}
