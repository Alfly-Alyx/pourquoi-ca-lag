using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace DetecteurLags
{
    // Mise à jour depuis les releases GitHub : vérification au lancement, téléchargement de PourquoiCaLag.exe,
    // remplacement de l'exe en cours et relance. Seul l'exe est remplacé : le dossier « sessions » n'est jamais touché.
    static class MiseAJour
    {
        const string Depot = "Alfly-Alyx/pourquoi-ca-lag";
        const string NomFichier = "PourquoiCaLag.exe";
        public const string ArgApresMaj = "--apres-maj";
        public static string PageReleases => "https://github.com/" + Depot + "/releases/latest";

        public sealed class Release
        {
            public Version Version;
            public string Tag, Nom, Notes, Url, Sha256;
            public long Taille;
        }

        public static Version VersionActuelle
        {
            get { var v = typeof(MiseAJour).Assembly.GetName().Version; return new Version(v.Major, v.Minor, Math.Max(v.Build, 0)); }
        }

        static Version Normaliser(Version v) => new Version(v.Major, v.Minor, Math.Max(v.Build, 0));

        static WebClient Client()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var w = new WebClient();
            w.Headers[HttpRequestHeader.UserAgent] = "PourquoiCaLag/" + VersionActuelle;
            w.Encoding = System.Text.Encoding.UTF8;
            return w;
        }

        // Dernière release publiée si elle est plus récente que la version en cours, sinon null (et null en cas d'erreur réseau).
        public static Release Chercher()
        {
            try
            {
                string json;
                using (var w = Client())
                {
                    w.Headers[HttpRequestHeader.Accept] = "application/vnd.github+json";
                    json = w.DownloadString("https://api.github.com/repos/" + Depot + "/releases/latest");
                }
                var d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
                string tag = d.TryGetValue("tag_name", out var t) ? t as string : null;
                if (string.IsNullOrEmpty(tag) || !Version.TryParse(tag.TrimStart('v', 'V'), out var v)) return null;
                v = Normaliser(v);
                if (v <= VersionActuelle) return null;
                if (!(d.TryGetValue("assets", out var a) && a is System.Collections.ArrayList assets)) return null;
                foreach (var o in assets)
                {
                    if (!(o is Dictionary<string, object> asset)) continue;
                    if (!string.Equals(asset["name"] as string, NomFichier, StringComparison.OrdinalIgnoreCase)) continue;
                    string notes = d.TryGetValue("body", out var b) ? b as string ?? "" : "";
                    var m = Regex.Match(notes, @"SHA-?256[^`\r\n]*`([0-9a-fA-F]{64})`");
                    return new Release
                    {
                        Version = v, Tag = tag,
                        Nom = d.TryGetValue("name", out var n) ? n as string ?? tag : tag,
                        Notes = notes,
                        Url = asset["browser_download_url"] as string,
                        Taille = Convert.ToInt64(asset["size"]),
                        Sha256 = m.Success ? m.Groups[1].Value.ToLowerInvariant() : null
                    };
                }
                return null;
            }
            catch { return null; }
        }

        // Résumé lisible des notes de version (sans le markdown ni le paragraphe de téléchargement)
        public static string Resume(Release r, int max = 700)
        {
            var lignes = new List<string>();
            foreach (var l0 in (r.Notes ?? "").Replace("\r", "").Split('\n'))
            {
                string l = l0.Trim();
                if (l.StartsWith("Télécharger", StringComparison.OrdinalIgnoreCase) || l.StartsWith("SHA-256", StringComparison.OrdinalIgnoreCase)) break;
                l = l.Replace("**", "").Replace("`", "");
                if (l.StartsWith("- ")) l = "• " + l.Substring(2);
                if (l.Length > 0 || (lignes.Count > 0 && lignes[lignes.Count - 1].Length > 0)) lignes.Add(l);
            }
            string s = string.Join("\r\n", lignes).Trim();
            return s.Length > max ? s.Substring(0, max).TrimEnd() + "…" : s;
        }

        // Télécharge la nouvelle version et la met à la place de l'exe en cours.
        // L'appelant doit fermer le logiciel juste après : Program lance alors la nouvelle version (Relancer). Exception avec un message clair en cas d'échec (l'exe en place reste intact).
        public static void Installer(Release r, Action<int> progres)
        {
            string exe = Process.GetCurrentProcess().MainModule.FileName;
            string dossier = Path.GetDirectoryName(exe);
            string neuf = exe + ".nouveau", ancien = exe + ".ancien";

            try { File.Delete(neuf); } catch { }
            try
            {
                using (var w = Client())
                using (var fini = new ManualResetEventSlim())
                {
                    Exception err = null;
                    w.DownloadProgressChanged += (s, e) => progres?.Invoke(e.ProgressPercentage);
                    w.DownloadFileCompleted += (s, e) => { err = e.Error; fini.Set(); };
                    w.DownloadFileAsync(new Uri(r.Url), neuf);
                    if (!fini.Wait(TimeSpan.FromMinutes(5))) { w.CancelAsync(); throw new TimeoutException("le téléchargement a pris trop de temps"); }
                    if (err != null) throw err;
                }
            }
            catch (UnauthorizedAccessException) { throw new Exception("le dossier " + dossier + " n'est pas modifiable. Téléchargez la nouvelle version depuis " + PageReleases); }

            // Vérifications : taille annoncée, exécutable Windows, empreinte SHA-256 publiée avec la release
            var fi = new FileInfo(neuf);
            string pb = null;
            if (!fi.Exists || fi.Length != r.Taille) pb = "fichier incomplet";
            else
            {
                using (var f = File.OpenRead(neuf))
                {
                    if (f.ReadByte() != 'M' || f.ReadByte() != 'Z') pb = "ce n'est pas un exécutable";
                    else if (r.Sha256 != null)
                    {
                        f.Position = 0;
                        using (var sha = SHA256.Create())
                            if (string.Concat(sha.ComputeHash(f).Select(x => x.ToString("x2"))) != r.Sha256) pb = "empreinte SHA-256 différente de celle publiée";
                    }
                }
            }
            if (pb != null) { try { File.Delete(neuf); } catch { } throw new Exception("fichier téléchargé refusé (" + pb + ")"); }

            // Windows permet de renommer un exe en cours d'exécution : l'ancien est mis de côté puis effacé au prochain lancement
            try { File.Delete(ancien); } catch { }
            File.Move(exe, ancien);
            try { File.Move(neuf, exe); }
            catch { try { File.Move(ancien, exe); } catch { } throw; }

            ARelancer = exe;
        }

        // Exe à lancer une fois le logiciel complètement fermé (instance unique libérée), après une mise à jour
        public static string ARelancer;

        public static void Relancer()
        {
            if (ARelancer == null) return;
            try { Process.Start(new ProcessStartInfo(ARelancer, ArgApresMaj) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(ARelancer) }); } catch { }
        }

        // Au lancement : efface l'ancien exe laissé par une mise à jour (il peut être encore verrouillé quelques instants)
        public static void Nettoyer()
        {
            string ancien;
            try { ancien = Process.GetCurrentProcess().MainModule.FileName + ".ancien"; } catch { return; }
            if (!File.Exists(ancien)) return;
            new Thread(() =>
            {
                for (int i = 0; i < 20; i++)
                {
                    try { File.Delete(ancien); return; } catch { Thread.Sleep(500); }
                }
            }) { IsBackground = true }.Start();
        }
    }
}
