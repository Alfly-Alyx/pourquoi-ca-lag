using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace DetecteurLags
{
    sealed class MainForm : Form
    {
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vKey);

        static readonly HashSet<string> Exclus = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "dwm", "explorer", "chrome", "msedge", "msedgewebview2", "firefox", "opera", "brave", "discord", "steamwebhelper", "steam",
            "epicgameslauncher", "epicwebhelper", "galaxyclient", "ubisoftconnect", "eadesktop", "battle.net", "nvcontainer", "nvidia share",
            "nvidia overlay", "nvidia app", "claude", "code", "obs64", "obs32", "searchhost", "shellexperiencehost", "startmenuexperiencehost",
            "textinputhost", "applicationframehost", "systemsettings", "widgets", "lockapp", "powershell", "pwsh", "windowsterminal", "conhost",
            "csrss", "idle", "system", "audiodg", "spotify", "vlc", "mpc-hc64", "teams", "ms-teams", "slack", "whatsapp", "telegram", "detecteurlags", "pourquoicalag" };


        static int S(float v) => Theme.S(v);
        static float Sf(float v) => Theme.Sf(v);
        bool _ecranAccueil;

        static readonly Color CVert = Theme.Vert, CRouge = Theme.Rouge, CBleu = Theme.Bleu, CGris = Theme.Texte2, CTexte = Theme.Texte;

        readonly string _racine = AppDomain.CurrentDomain.BaseDirectory;
        string Sessions => Path.Combine(Outils.DossierDonnees, "sessions");

        BoutonRond btnStart, btnRapport, btnExport, btnSetup;
        Selecteur selJeu, selTouche;
        Statut lblEtat;
        Compteurs _compteurs;
        Bandeau bandeau;
        FlowLayoutPanel flowCartes;
        System.Windows.Forms.Timer _timerTouche, _timerAnim;

        Thread _thread;
        volatile bool _arret, _marqueEnAttente;
        Stopwatch _sw;
        PresentMonCapture _pm;
        bool _enCours, _toucheBas;
        double _dernierMarqueur = -10;
        int _nbMarqueurs, _nbSaccades;
        string _infoEnr = "", _rapport, _export, _jeuEnCours = "", _touche = "F8";

        public MainForm(bool apresMaj = false)
        {
            Text = "Pourquoi ça lag";
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            Font = new Font("Segoe UI", 9f);
            BackColor = Theme.Fond;
            ForeColor = Theme.Texte;
            MinimumSize = new Size(S(980), S(600));
            var ecran = Screen.PrimaryScreen.WorkingArea;
            Size = new Size(Math.Min(S(1080), ecran.Width), Math.Min(S(760), ecran.Height));
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.None;   // les dimensions sont déjà multipliées par l'échelle de Windows (Theme.E)
            DoubleBuffered = true;

            // ---- Bandeau du haut : logo + titre, actions à droite
            var entete = new Peint { Dock = DockStyle.Top, Height = S(68), BackColor = Theme.Surface };
            Image logo = Theme.Logo;
            if (logo == null) try { logo = Icon?.ToBitmap(); } catch { }
            var v = typeof(MainForm).Assembly.GetName().Version;
            string version = v.Major + "." + v.Minor + (v.Build > 0 ? "." + v.Build : "");
            var fVer = new Font("Segoe UI", 7.5f, FontStyle.Bold);
            var fTitre = new Font("Segoe UI", 13f, FontStyle.Bold); var fSous = new Font("Segoe UI", 9f);
            entete.Dessin = (g, r) =>
            {
                using (var p = new Pen(Theme.Bordure)) g.DrawLine(p, 0, r.Height - 1, r.Width, r.Height - 1);
                int x = S(24);
                if (logo != null) { g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic; g.DrawImage(logo, new Rectangle(x, (r.Height - S(38)) / 2, S(38), S(38))); x += S(52); }
                // Titre et sous-titre centrés verticalement ensemble
                var tt = TextRenderer.MeasureText("Pourquoi ça lag", fTitre);
                var ts = TextRenderer.MeasureText("Ce qui cause vos lags, et ce qu'il faudrait changer", fSous);
                int y0 = (r.Height - tt.Height - ts.Height - S(1)) / 2;
                TextRenderer.DrawText(g, "Pourquoi ça lag", fTitre, new Point(x, y0), Theme.Texte);
                var tv = TextRenderer.MeasureText(version, fVer);
                var rv = new RectangleF(x + tt.Width + S(2), y0 + (tt.Height - S(18)) / 2f, tv.Width + S(10), S(18));
                using (var pv = Theme.Arrondi(rv, Sf(9))) using (var bv = new SolidBrush(Theme.Surface2)) g.FillPath(bv, pv);
                TextRenderer.DrawText(g, version, fVer, Rectangle.Round(rv), Theme.Texte2, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, "Ce qui cause vos lags, et ce qu'il faudrait changer", fSous, new Point(x + 1, y0 + tt.Height + S(1)), Theme.Texte3);
            };
            var actions = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, BackColor = Theme.Surface, Padding = new Padding(0), Margin = new Padding(0), Anchor = AnchorStyles.Top | AnchorStyles.Right };
            btnRapport = BoutonAction("Rapport", "Ouvrir le rapport détaillé de la partie (toutes les mesures)", (s, e) => { try { if (_rapport != null && File.Exists(_rapport)) Process.Start("notepad.exe", "\"" + _rapport + "\""); } catch { } });
            btnExport = BoutonAction("Exporter constat", "Enregistrer où vous voulez le constat de la partie (toutes les mesures et le verdict), par exemple pour le donner à une IA qui refera l'analyse et dira si le verdict est juste", (s, e) => VerifierVerdict());
            btnSetup = BoutonAction("Mon setup idéal", BulleSetup, (s, e) => { if (_surSetup) Retour(); else AfficherSetup(); });
            btnRapport.Enabled = btnExport.Enabled = false;
            actions.Controls.AddRange(new Control[] { btnSetup, btnRapport, btnExport });
            entete.Controls.Add(actions);
            entete.Layout += (s, e) => actions.Location = new Point(entete.ClientSize.Width - actions.Width - S(20), (entete.ClientSize.Height - actions.Height) / 2);

            // ---- Zone principale
            var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(S(24), S(20), S(24), S(8)), BackColor = Theme.Fond };
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            var outils = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Dock = DockStyle.Fill, BackColor = Theme.Fond, Margin = new Padding(0) };
            btnStart = new BoutonRond { Style = StyleBouton.Primaire, Accent = Theme.Vert, Icone = IconeBouton.Lecture, Text = "Démarrer", Height = S(50), Rayon = 10,
                                        Font = new Font("Segoe UI", 12f, FontStyle.Bold), Margin = new Padding(0, 0, S(14), 0) };
            btnStart.AjusterLargeur(34);
            btnStart.Click += (s, e) => { if (_enCours) Arreter(); else Demarrer(); };
            Theme.Bulle.SetToolTip(btnStart, "Lancer l'enregistrement, avant ou après le jeu : il est détecté tout seul");
            selJeu = new Selecteur("Jeu") { Height = S(40), Margin = new Padding(0, S(5), S(10), 0), LargeurMax = 330 };
            selJeu.Options = () => ListeJeux().Select(j => Tuple.Create(j.Texte, (object)j)).ToList();
            selJeu.Egal = (a, b) => a is ItemJeu x && b is ItemJeu y && x.Nom == y.Nom;
            selJeu.Changement += () => { var j = (ItemJeu)selJeu.Selection; selJeu.Choisir(j, j.Court); };
            var auto = new ItemJeu { Nom = "", Texte = "Détection automatique", Court = "Détection automatique" };
            selJeu.Choisir(auto, auto.Court);
            Theme.Bulle.SetToolTip(selJeu, "Le jeu à observer. En automatique, c'est le programme qui utilise le plus la carte graphique.");
            selTouche = new Selecteur("Touche « lag »") { Height = S(40), Margin = new Padding(0, S(5), 0, 0) };
            selTouche.Options = () => Enumerable.Range(1, 12).Select(i => "F" + i).Concat(new[] { "Pause", "Inser", "Arrêt défil" }).Select(t => Tuple.Create(t, (object)t)).ToList();
            selTouche.Changement += () => { _touche = (string)selTouche.Selection; if (_ecranAccueil) Accueil(); };
            selTouche.Choisir("F8", "F8");
            Theme.Bulle.SetToolTip(selTouche, "À presser en jeu à chaque lag ressenti : un bip confirme");
            outils.Controls.AddRange(new Control[] { btnStart, selJeu, selTouche });
            table.Controls.Add(outils, 0, 0);

            lblEtat = new Statut { Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0, S(12), 0, S(12)) };
            table.Controls.Add(lblEtat, 0, 1);

            flowCartes = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, BackColor = Theme.Fond, Margin = new Padding(0), Padding = new Padding(0, 0, 0, S(10)) };
            flowCartes.Resize += (s, e) => Ajuster();
            flowCartes.HandleCreated += (s, e) => Theme.DefilementSombre(flowCartes);
            bandeau = new Bandeau();
            table.Controls.Add(flowCartes, 0, 2);

            Controls.Add(table);
            Controls.Add(entete);

            _timerTouche = new System.Windows.Forms.Timer { Interval = 30 };
            _timerTouche.Tick += (s, e) => SurveillerTouche();
            _timerAnim = new System.Windows.Forms.Timer { Interval = 50 };
            _timerAnim.Tick += (s, e) =>
            {
                bandeau.Phase += 0.16f; bandeau.Invalidate();
                if (_compteurs != null && !_compteurs.IsDisposed && _enCours)
                {
                    double m = _sw != null && _jeuEnCours.Length > 0 ? _sw.Elapsed.TotalMinutes : -1;
                    if (Math.Floor(m * 60) != Math.Floor(_compteurs.Minutes * 60)) { _compteurs.Minutes = m; _compteurs.Invalidate(); }
                }
            };

            MajPresentMon();
            Accueil();
            Etat(apresMaj ? "Mis à jour : vous utilisez maintenant la version " + MiseAJour.VersionActuelle + "." : "Prêt.", apresMaj ? CVert : Theme.Texte3);
            Shown += (s, e) => VerifierMiseAJour();
            FormClosing += (s, e) => { if (_enCours) { _arret = true; _thread?.Join(15000); } };
        }

        // ------------------------------------------------------------------ mise à jour depuis GitHub
        // Au lancement, en arrière-plan : si une release plus récente existe, propose de l'installer (sans rien faire pendant un enregistrement)
        void VerifierMiseAJour()
        {
            new Thread(() =>
            {
                var r = MiseAJour.Chercher();
                if (r == null) return;
                try { BeginInvoke((Action)(() => ProposerMiseAJour(r))); } catch { }
            }) { IsBackground = true }.Start();
        }

        bool _majEnCours;
        void ProposerMiseAJour(MiseAJour.Release r)
        {
            if (IsDisposed || _majEnCours) return;
            if (_enCours) { Etat("Nouvelle version " + r.Version + " disponible : elle sera proposée au prochain lancement.", CBleu); return; }
            string resume = MiseAJour.Resume(r);
            string msg = "Une nouvelle version est disponible : " + r.Version + " (vous avez la " + MiseAJour.VersionActuelle + ")."
                       + (resume.Length > 0 ? "\r\n\r\n" + resume : "")
                       + "\r\n\r\nL'installer maintenant ? Le logiciel sera remplacé puis relancé. Vos parties enregistrées sont conservées.";
            if (MessageBox.Show(this, msg, "Pourquoi ça lag : mise à jour", MessageBoxButtons.YesNo, MessageBoxIcon.Information) != DialogResult.Yes)
            {
                Etat("Version " + r.Version + " disponible, pas installée. Elle sera reproposée au prochain lancement.", Theme.Texte3);
                return;
            }
            _majEnCours = true;
            btnStart.Enabled = false;
            Etat("Téléchargement de la version " + r.Version + "…", CBleu);
            new Thread(() =>
            {
                try
                {
                    int dernier = -1;
                    MiseAJour.Installer(r, p => { if (p != dernier) { dernier = p; try { BeginInvoke((Action)(() => Etat("Téléchargement de la version " + r.Version + "… " + p + " %", CBleu))); } catch { } } });
                    BeginInvoke((Action)(() => { Etat("Relance sur la version " + r.Version + "…", CVert); Close(); }));
                }
                catch (Exception ex)
                {
                    try { BeginInvoke((Action)(() => { _majEnCours = false; btnStart.Enabled = true; Etat("Mise à jour impossible : " + ex.Message, CRouge); })); } catch { }
                }
            }) { IsBackground = true }.Start();
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.TitreSombre(Handle); }

        BoutonRond BoutonAction(string texte, string bulle, EventHandler clic)
        {
            var b = new BoutonRond { Style = StyleBouton.Secondaire, Text = texte, Height = S(36), Margin = new Padding(S(8), 0, 0, 0), Font = new Font("Segoe UI", 9.5f) };
            b.AjusterLargeur(16);
            b.Click += clic;
            Theme.Bulle.SetToolTip(b, bulle);
            return b;
        }

        // Enregistre le constat là où l'utilisateur veut, puis le montre dans l'Explorateur,
        // prêt à être glissé dans une conversation avec une IA
        void VerifierVerdict()
        {
            try
            {
                if (_export == null || !File.Exists(_export)) { Etat("Constat introuvable pour cette partie.", CRouge); return; }
                string nom = "constat_" + Path.GetFileName(Path.GetDirectoryName(_export)) + ".txt";
                using (var dlg = new SaveFileDialog
                {
                    Title = "Où enregistrer le constat ?",
                    FileName = nom, DefaultExt = "txt", AddExtension = true, OverwritePrompt = true,
                    Filter = "Texte, lisible par toutes les IA (*.txt)|*.txt|Markdown (*.md)|*.md|Tous les fichiers (*.*)|*.*",
                    InitialDirectory = DossierExport()
                })
                {
                    if (dlg.ShowDialog(this) != DialogResult.OK) return;
                    string dest = dlg.FileName;
                    if (!string.Equals(Path.GetFullPath(dest), Path.GetFullPath(_export), StringComparison.OrdinalIgnoreCase)) File.Copy(_export, dest, true);
                    try { File.WriteAllText(FichierDossierExport, Path.GetDirectoryName(dest)); } catch { }
                    Process.Start("explorer.exe", "/select,\"" + dest + "\"");
                    Etat("Constat enregistré : " + dest + ". Pour faire vérifier le verdict, joignez ce fichier à une conversation avec une IA (ChatGPT, Claude, Gemini…).", CBleu);
                }
            }
            catch (Exception ex) { Etat("Impossible d'enregistrer le constat : " + ex.Message, CRouge); }
        }

        static string FichierDossierExport => Path.Combine(Outils.DossierDonnees, "dossier-export.txt");

        // Dernier dossier choisi, sinon Documents
        static string DossierExport()
        {
            try { var d = File.ReadAllText(FichierDossierExport).Trim(); if (Directory.Exists(d)) return d; } catch { }
            return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        }

        // ------------------------------------------------------------------ contenu
        void Remplir(params Control[] c)
        {
            _ecranAccueil = false;
            if (_surSetup) { _surSetup = false; MajBoutonSetup(); }
            flowCartes.SuspendLayout();
            foreach (Control x in flowCartes.Controls.Cast<Control>().ToList()) if (x != bandeau) x.Dispose();
            flowCartes.Controls.Clear();
            flowCartes.Controls.Add(bandeau);
            flowCartes.Controls.AddRange(c);
            flowCartes.ResumeLayout();
            Ajuster();
        }

        void Accueil()
        {
            _timerAnim.Stop();
            bandeau.Afficher(Humeur.Neutre, "Trouvez ce qui cause vos lags", "À la fin de la partie, le logiciel dit ce qui ne va pas, et la valeur minimale qu'il faudrait sur la fiche constructeur de la pièce en cause.", "EN TROIS ÉTAPES");
            Remplir(
                new Etape(1, "Cliquez sur Démarrer", "Avant ou après avoir lancé le jeu : il est détecté tout seul."),
                new Etape(2, "Jouez, et appuyez sur " + _touche + " à chaque lag", "Au moins 10 minutes, là où les lags arrivent. Un bip confirme chaque lag signalé."),
                new Etape(3, "Fermez le jeu ou cliquez sur Arrêter", "Le verdict s'affiche ici : la pièce en cause, et la valeur minimale à chercher sur la fiche constructeur."));
            _ecranAccueil = true;
        }

        void AfficherEnCours()
        {
            bandeau.Afficher(Humeur.EnCours, _jeuEnCours.Length > 0 ? _jeuEnCours : "En attente du jeu…",
                _jeuEnCours.Length > 0 ? $"Jouez là où les lags arrivent, et appuyez sur {_touche} à chaque lag ressenti. Fermez le jeu ou cliquez sur Arrêter pour le verdict."
                                       : "Lancez le jeu : il est détecté dès qu'il utilise la carte graphique.",
                _jeuEnCours.Length > 0 ? "ENREGISTREMENT EN COURS" : "PRÊT À ENREGISTRER");
            if (_compteurs != null && !_compteurs.IsDisposed)
            {
                _compteurs.Saccades = _nbSaccades; _compteurs.Lags = _nbMarqueurs; _compteurs.Touche = _touche;
                _compteurs.Invalidate();
            }
        }

        void AfficherDiagnostic(Resultat res)
        {
            _timerAnim.Stop();
            var causes = res.Composants.Where(c => c.Etat == DetecteurLags.Etat.EnCause).ToList();
            var surv = res.Composants.Where(c => c.Etat == DetecteurLags.Etat.Attention && (c.IlFaudrait != null || c.Conseil != null)).ToList();
            string titre = res.Principal ?? "", sur = "VERDICT";
            const string prefixe = "Ce qui ne va pas : ";
            if (titre.StartsWith(prefixe)) { sur = "CE QUI NE VA PAS"; titre = titre.Substring(prefixe.Length).TrimEnd('.').Trim(); }
            string sous = string.Join("   ·   ", new[] {
                string.IsNullOrEmpty(res.Jeu) ? null : res.Jeu,
                res.DureeMin > 0 ? res.DureeMin.ToString("0") + " min" : null,
                res.NbSaccades + " saccade" + (res.NbSaccades > 1 ? "s" : "") + " mesurée" + (res.NbSaccades > 1 ? "s" : ""),
                res.NbSignales + " lag" + (res.NbSignales > 1 ? "s" : "") + " signalé" + (res.NbSignales > 1 ? "s" : "") }.Where(x => x != null));
            var humeur = causes.Count > 0 ? Humeur.Mal : titre.StartsWith("Rien ne va mal") ? Humeur.Bien : Humeur.Info;
            bandeau.Afficher(humeur, titre, sous, sur);
            var c2 = new List<Control>();
            foreach (var c in causes.Concat(surv)) c2.Add(new Carte(c));
            var ok = res.Composants.Where(c => c.Etat == DetecteurLags.Etat.Ok).Select(c => c.Nom).ToList();
            var nm = res.Composants.Where(c => c.Etat == DetecteurLags.Etat.NonMesurable).Select(c => c.Nom).ToList();
            if (ok.Count > 0) c2.Add(new Puces("PAS EN CAUSE DANS LES LAGS", ok, Theme.Vert, true));
            if (nm.Count > 0) c2.Add(new Puces("NON JUGÉ", nm, Theme.Texte3));
            if (res.Specs != null && res.Specs.Lignes.Count > 0) c2.Add(new TableSpecs(res.Specs, res.Jeu));
            Remplir(c2.ToArray());
        }

        void Ajuster()
        {
            int w = flowCartes.ClientSize.Width - (flowCartes.VerticalScroll.Visible ? 0 : SystemInformation.VerticalScrollBarWidth) - S(4);
            if (w < 200) return;
            foreach (Control c in flowCartes.Controls)
            {
                if (c is Carte k) k.Ajuster(w);
                else if (c is Bandeau b) b.Ajuster(w);
                else if (c is Puces p) p.Ajuster(w);
                else if (c is TableSpecs t) t.Ajuster(w);
                else if (c is Etape s) s.Ajuster(w);
                else if (c is Compteurs n) n.Ajuster(w);
            }
        }

        void Etat(string t, Color c) { lblEtat.Definir(t, c); }

        void MajEnregistrement()
        {
            if (!_enCours) return;
            AfficherEnCours();
            if (!string.IsNullOrEmpty(_infoEnr)) Etat(_infoEnr, CVert);
        }

        sealed class ItemJeu
        {
            public string Nom; public int Pid; public string Texte, Court;
            public override string ToString() => Texte;
        }

        List<ItemJeu> ListeJeux()
        {
            var r = new List<ItemJeu> { new ItemJeu { Nom = "", Texte = "Détection automatique", Court = "Détection automatique" } };
            var liste = new List<ItemJeu>();
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (p.MainWindowHandle != IntPtr.Zero && !Exclus.Contains(p.ProcessName) && p.Id != Process.GetCurrentProcess().Id)
                        liste.Add(new ItemJeu { Nom = p.ProcessName, Pid = p.Id, Court = p.ProcessName,
                                                Texte = p.ProcessName + (string.IsNullOrEmpty(p.MainWindowTitle) ? "" : "  —  " + p.MainWindowTitle) });
                }
                catch { }
                finally { p.Dispose(); }
            }
            r.AddRange(liste.OrderBy(i => i.Nom));
            return r;
        }

        string _pmExe;
        void MajPresentMon() { _pmExe = PresentMonCapture.Trouver(_racine); }

        int CodeTouche()
        {
            string t = _touche ?? "F8";
            if (t.StartsWith("F") && int.TryParse(t.Substring(1), out int n)) return 0x6F + n;
            if (t == "Pause") return 0x13;
            if (t == "Inser") return 0x2D;
            return 0x91;
        }

        // ------------------------------------------------------------------ session
        void Demarrer()
        {
            MajPresentMon();
            var choix = (ItemJeu)selJeu.Selection;
            bool pm = _pmExe != null;
            _arret = false; _marqueEnAttente = false; _nbMarqueurs = 0; _nbSaccades = 0; _dernierMarqueur = -10; _infoEnr = ""; _jeuEnCours = "";
            _sw = null;
            EcranEnCours();
            _thread = new Thread(() => Boucle(choix, pm)) { IsBackground = true, Name = "Mesure" };
            _thread.Start();
        }

        void EcranEnCours()
        {
            _enCours = true;
            btnStart.Text = "Arrêter"; btnStart.Icone = IconeBouton.Arret; btnStart.Accent = Theme.Rouge; btnStart.Invalidate();
            selJeu.Enabled = selTouche.Enabled = btnRapport.Enabled = btnExport.Enabled = btnSetup.Enabled = false;
            Remplir(_compteurs = new Compteurs { Touche = _touche });
            AfficherEnCours();
            _timerAnim.Start();
        }

        void Arreter()
        {
            _arret = true;
            btnStart.Enabled = false;
            Etat("Arrêt en cours, analyse…", CBleu);
        }

        void Ui(Action a) { try { if (!IsDisposed) BeginInvoke(a); } catch { } }

        void Boucle(ItemJeu choix, bool avecPM)
        {
            Session session = null;
            Collecteur coll = null;
            CompteursCpu pmc = null;
            PilotesDpc dpc = null;
            StreamWriter csv = null;
            try
            {
                // 1. Trouver le jeu
                int pid = 0; string nom = null;
                while (!_arret)
                {
                    if (!string.IsNullOrEmpty(choix.Nom))
                    {
                        Process p = null;
                        try { p = Process.GetProcessById(choix.Pid); if (p.HasExited || p.ProcessName != choix.Nom) p = null; } catch { p = null; }
                        if (p == null) p = Process.GetProcessesByName(choix.Nom).OrderByDescending(x => { try { return x.WorkingSet64; } catch { return 0; } }).FirstOrDefault();
                        if (p != null) { pid = p.Id; nom = p.ProcessName; break; }
                        Ui(() => Etat("En attente du processus « " + choix.Nom + " »…", CBleu));
                    }
                    else
                    {
                        Ui(() => Etat("En attente d'un jeu : lancez-le, il sera détecté dès qu'il utilise le GPU…", CBleu));
                        var parPid = GpuMoteurs.MesurerUneFois();
                        foreach (var kv in parPid.Where(k => k.Value >= 10).OrderByDescending(k => k.Value))
                        {
                            try
                            {
                                using (var p = Process.GetProcessById(kv.Key))
                                    if (!Exclus.Contains(p.ProcessName) && p.Id != Process.GetCurrentProcess().Id) { pid = p.Id; nom = p.ProcessName; break; }
                            }
                            catch { }
                        }
                        if (pid > 0) break;
                    }
                    for (int i = 0; i < 15 && !_arret; i++) Thread.Sleep(100);
                }
                if (_arret || pid == 0) { Ui(() => { Fin(null); Etat("Annulé.", CGris); }); return; }

                // 2. Préparer la session
                _sw = Stopwatch.StartNew();
                var debut = DateTime.Now;
                string sur = new string(nom.Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : '_').ToArray());
                string dossier = Path.Combine(Sessions, debut.ToString("yyyy-MM-dd_HH-mm-ss") + "_" + sur);
                Directory.CreateDirectory(dossier);
                session = new Session { Dossier = dossier, Jeu = nom, Pid = pid, Debut = debut };
                string jeuNom = nom; int jeuPid = pid;
                Ui(() => { _jeuEnCours = jeuNom; if (_enCours) AfficherEnCours(); });
                Ui(() => Etat($"Préparation des mesures pour {jeuNom} (PID {jeuPid})…", CBleu));
                string chemin = null;
                try { using (var p = Process.GetProcessById(pid)) chemin = p.MainModule.FileName; } catch { }
                Ui(() => Etat("Relevé du matériel…", CBleu));
                session.Mat = Materiel.Relever(chemin, NvidiaSmi.Trouver());
                coll = new Collecteur(_sw, Materiel.Get(session.Mat, "Jeu_Lecteur"));
                coll.VramTotaleMo = Materiel.GetNb(session.Mat, "NV_memory.total") ?? 0;
                pmc = new CompteursCpu();
                session.Mat["PMC_Etat"] = pmc.Demarrer() ? "actif" : "indisponible : " + pmc.Erreur;
                dpc = new PilotesDpc();
                dpc.Demarrer();
                session.Mat["DPC_Etat"] = dpc.Etat;
                string infoPM = "";
                if (avecPM)
                {
                    _pm = new PresentMonCapture();
                    _pm.Saccade += ev => Ui(AjouterSaccade);
                    session.PresentMonDebutT = _sw.Elapsed.TotalSeconds;
                    if (!_pm.Demarrer(_pmExe, pid, debut, _sw, Path.Combine(dossier, "frames.csv")))
                    {
                        infoPM = " | PresentMon n'a pas démarré" + (string.IsNullOrEmpty(_pm.Erreur) ? "" : " : " + _pm.Erreur.Split('\n')[0]);
                        _pm = null;
                    }
                }
                session.EcrireInfo();
                csv = new StreamWriter(Path.Combine(dossier, "echantillons.csv"), false, new UTF8Encoding(true)) { AutoFlush = true };
                csv.WriteLine(string.Join(";", Echantillon.Colonnes));
                string infoNv = coll.NvidiaOk ? "" : " | nvidia-smi indisponible";
                string touche = _touche;
                _infoEnr = $"Enregistrement de {jeuNom}. Appuyez sur {touche} en jeu à chaque lag ressenti.{infoPM}{infoNv}";
                Ui(() => { MajEnregistrement(); _timerTouche.Start(); });

                // 3. Boucle de mesure
                while (!_arret)
                {
                    double t0 = _sw.Elapsed.TotalSeconds;
                    var e = coll.Mesurer(pid);
                    if (pmc != null && pmc.Actif) { pmc.Lire(e); pmc.DefinirThreadsJeu(coll.DerniersThreads); }
                    if (dpc != null && dpc.Actif) dpc.Lire(e);
                    if (_marqueEnAttente) { e.Marqueur = true; _marqueEnAttente = false; }
                    session.Echantillons.Add(e);
                    csv.WriteLine(e.LigneCsv());
                    bool vivant;
                    try { using (var p = Process.GetProcessById(pid)) vivant = !p.HasExited; } catch { vivant = false; }
                    if (!vivant) { Ui(() => Etat("Le jeu est fermé. Analyse…", CBleu)); break; }
                    while (!_arret && _sw.Elapsed.TotalSeconds < t0 + 1.0) Thread.Sleep(20);
                }
            }
            catch (Exception ex)
            {
                Ui(() => MessageBox.Show(this, "Erreur pendant la mesure :\r\n" + ex, "Pourquoi ça lag", MessageBoxButtons.OK, MessageBoxIcon.Error));
            }
            finally
            {
                Ui(() => _timerTouche.Stop());
                try { _pm?.Arreter(); } catch { }
                try { csv?.Dispose(); } catch { }
                try { coll?.Dispose(); } catch { }
                try { pmc?.Dispose(); } catch { }
                try { if (dpc != null && session != null) { dpc.Resumer(session.Mat); session.EcrireInfo(); } } catch { }
                try { dpc?.Dispose(); } catch { }
            }

            // 4. Analyse
            Resultat res = null;
            try
            {
                if (session != null)
                {
                    if (_pm != null)
                    {
                        session.Frames = _pm.Copie(double.MinValue); session.AvecCpuGpu = _pm.AvecCpuGpu;
                        if (!double.IsNaN(_pm.Decalage) && _pm.Decalage != 0) { session.DecalageFrames = _pm.Decalage; try { session.EcrireInfo(); } catch { } }
                    }
                    res = Analyse.Analyser(session);
                    // la configuration cumulée suit chaque nouvelle partie
                    try { EcrireSetup(Analyse.CalculerCumul(Analyse.ChargerBesoins(Sessions, false))); } catch { }
                }
            }
            catch (Exception ex) { res = new Resultat { Texte = "Erreur pendant l'analyse : " + ex }; }
            _pm = null;
            Ui(() => Fin(res));
        }

        void Fin(Resultat res)
        {
            _enCours = false;
            _timerAnim.Stop();
            btnStart.Enabled = true; btnStart.Text = "Démarrer"; btnStart.Icone = IconeBouton.Lecture; btnStart.Accent = Theme.Vert; btnStart.Invalidate();
            selJeu.Enabled = selTouche.Enabled = btnSetup.Enabled = true;
            MajPresentMon();
            if (res != null) AfficherResultat(res, null);
            else Accueil();
        }

        void AfficherResultat(Resultat res, string dossier)
        {
            _dernier = res; _dernierDossier = dossier;
            if (res.Composants.Count > 0) AfficherDiagnostic(res);
            else { _timerAnim.Stop(); bandeau.Afficher(Humeur.Info, res.Texte.Split('\n')[0].Trim(), ""); Remplir(); }
            _rapport = null;
            var d = dossier ?? (res.Texte.Split('\n').Where(l => l.StartsWith("Dossier : ")).Select(l => l.Substring(10).Trim()).FirstOrDefault());
            if (d != null && File.Exists(Path.Combine(d, "rapport.txt"))) _rapport = Path.Combine(d, "rapport.txt");
            btnRapport.Enabled = _rapport != null;
            _export = d != null && File.Exists(Path.Combine(d, Analyse.FichierVerification)) ? Path.Combine(d, Analyse.FichierVerification) : null;
            btnExport.Enabled = _export != null;
            Etat("Analyse terminée.", Theme.Texte3);
        }

        // ------------------------------------------------------------------ mon setup idéal
        // Écran à part : la configuration qui couvre toutes les parties enregistrées, sur tous les jeux
        void AfficherSetup()
        {
            Specs sp;
            try
            {
                Cursor = Cursors.WaitCursor;
                Etat("Calcul de la configuration sur toutes vos parties…", CBleu);
                Application.DoEvents();
                sp = Analyse.CalculerCumul(Analyse.ChargerBesoins(Sessions, true));   // parties d'avant cette version : analysées une fois
                EcrireSetup(sp);
            }
            catch (Exception ex) { Etat("Impossible de calculer la configuration : " + ex.Message, CRouge); return; }
            finally { Cursor = Cursors.Default; }
            _timerAnim.Stop();
            bool manque = sp.Lignes.Any(l => l.PartieOk == false);
            bandeau.Afficher(sp.Lignes.Count == 0 ? Humeur.Neutre : manque ? Humeur.Info : Humeur.Bien,
                sp.Lignes.Count == 0 ? "Pas encore de partie" : manque ? "Ce PC ne couvre pas encore toutes vos parties" : "Ce PC couvre toutes vos parties",
                sp.Titre, "MON SETUP IDÉAL");
            Remplir(new TableSpecs(sp, null));
            _surSetup = true; MajBoutonSetup();
            _rapport = File.Exists(FichierSetup) ? FichierSetup : null;
            btnRapport.Enabled = _rapport != null;
            _export = null; btnExport.Enabled = false;
            Etat("Configuration calculée sur toutes vos parties. Démarrer une partie la met à jour.", Theme.Texte3);
        }

        // Quitte « Mon setup idéal » : retour au dernier verdict affiché, sinon à l'accueil
        void Retour()
        {
            if (_dernier != null) AfficherResultat(_dernier, _dernierDossier);
            else
            {
                Accueil();
                _rapport = null; btnRapport.Enabled = false;
                Etat("Prêt.", Theme.Texte3);
            }
        }

        Resultat _dernier; string _dernierDossier;
        bool _surSetup;

        void MajBoutonSetup()
        {
            btnSetup.Text = _surSetup ? "← Retour" : "Mon setup idéal";
            Theme.Bulle.SetToolTip(btnSetup, _surSetup ? "Revenir à l'écran précédent" : BulleSetup);
            btnSetup.AjusterLargeur(16); btnSetup.Invalidate();
            btnSetup.Parent?.Parent?.PerformLayout();
        }

        const string BulleSetup = "La configuration qui fait tourner toutes vos parties, sur tous vos jeux : pour chaque pièce, la valeur la plus exigeante et le jeu qui l'exige";

        string FichierSetup => Path.Combine(Sessions, "setup-ideal.txt");

        void EcrireSetup(Specs sp)
        {
            Directory.CreateDirectory(Sessions);
            File.WriteAllLines(FichierSetup, Analyse.TexteCumul(sp), new UTF8Encoding(true));
        }

        void SurveillerTouche()
        {
            if (!_enCours || _sw == null) return;
            bool bas = (GetAsyncKeyState(CodeTouche()) & 0x8000) != 0;
            if (bas && !_toucheBas)
            {
                double t = _sw.Elapsed.TotalSeconds;
                if (t - _dernierMarqueur >= 1.0)
                {
                    _dernierMarqueur = t; _marqueEnAttente = true; _nbMarqueurs++;
                    ThreadPool.QueueUserWorkItem(_ => { try { Console.Beep(880, 80); } catch { } });
                    MajEnregistrement();
                }
            }
            _toucheBas = bas;
        }

        void AjouterSaccade()
        {
            if (!_enCours) return;
            _nbSaccades++; MajEnregistrement();
        }
    }
}
