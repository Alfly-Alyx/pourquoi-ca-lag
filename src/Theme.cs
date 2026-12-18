using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using static DetecteurLags.Theme;

namespace DetecteurLags
{
    // ------------------------------------------------------------------ palette et outils de dessin
    static class Theme
    {
        public static readonly Color Fond = Color.FromArgb(14, 16, 21);
        public static readonly Color Surface = Color.FromArgb(23, 26, 33);
        public static readonly Color Surface2 = Color.FromArgb(32, 36, 46);
        public static readonly Color Survol = Color.FromArgb(42, 47, 60);
        public static readonly Color Bordure = Color.FromArgb(44, 50, 63);
        public static readonly Color Texte = Color.FromArgb(232, 235, 241);
        public static readonly Color Texte2 = Color.FromArgb(154, 163, 178);
        public static readonly Color Texte3 = Color.FromArgb(104, 113, 128);
        public static readonly Color Vert = Color.FromArgb(46, 194, 116);
        public static readonly Color Rouge = Color.FromArgb(240, 82, 90);
        public static readonly Color Orange = Color.FromArgb(242, 169, 59);
        public static readonly Color Bleu = Color.FromArgb(76, 154, 255);

        public static string Police => _police ?? (_police = new InstalledFontCollection().Families.Any(f => f.Name == "Segoe UI Semibold") ? "Segoe UI Semibold" : "Segoe UI");
        static string _police;
        public static Font F(float taille, bool gras = false) => gras ? new Font(Police, taille, FontStyle.Regular) : new Font("Segoe UI", taille);
        public static Font FGras(float taille) => new Font("Segoe UI", taille, FontStyle.Bold);

        public static Color Melange(Color a, Color b, float t) =>
            Color.FromArgb((int)(a.A + (b.A - a.A) * t), (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

        public static GraphicsPath Arrondi(RectangleF r, float rayon)
        {
            var p = new GraphicsPath();
            float d = Math.Min(rayon * 2, Math.Min(r.Width, r.Height));
            if (d <= 0.5f) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // Logo (icône de l'application en PNG, embarqué)
        public static Image Logo => _logoLu ? _logo : (_logo = ChargerLogo());
        static Image _logo; static bool _logoLu;
        static Image ChargerLogo()
        {
            _logoLu = true;
            try { using (var st = typeof(Theme).Assembly.GetManifestResourceStream("DetecteurLags.logo.png")) return st == null ? null : new Bitmap(st); }
            catch { return null; }
        }

        // Échelle d'affichage de Windows (1 = 100 %, 1,25 = 125 %...) : toutes les dimensions en pixels sont multipliées par E.
        public static readonly float E = Echelle();
        static float Echelle()
        {
            try { var v = Environment.GetEnvironmentVariable("DL_ECHELLE"); if (!string.IsNullOrEmpty(v)) return float.Parse(v, System.Globalization.CultureInfo.InvariantCulture); } catch { }
            try { using (var g = Graphics.FromHwnd(IntPtr.Zero)) return Math.Max(1f, g.DpiX / 96f); } catch { return 1f; }
        }
        public static int S(float v) => (int)Math.Round(v * E);
        public static float Sf(float v) => v * E;

        public static void Lisse(Graphics g) { g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighQuality; g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit; }

        // Barre de titre et barres de défilement sombres (Windows 10 1809+ / 11 ; sans effet ailleurs)
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int taille);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string app, string id);
        public static void TitreSombre(IntPtr h) { try { int v = 1; if (DwmSetWindowAttribute(h, 20, ref v, 4) != 0) DwmSetWindowAttribute(h, 19, ref v, 4); } catch { } }
        public static void DefilementSombre(Control c) { try { SetWindowTheme(c.Handle, "DarkMode_Explorer", null); } catch { } }

        // Infobulles sombres
        public static readonly ToolTip Bulle = CreerBulle();
        static ToolTip CreerBulle()
        {
            var t = new ToolTip { OwnerDraw = true, InitialDelay = 350, AutoPopDelay = 15000 };
            var f = new Font("Segoe UI", 9f);
            t.Popup += (s, e) => { var sz = TextRenderer.MeasureText(t.GetToolTip(e.AssociatedControl), f, new Size(S(360), 1000), TextFormatFlags.WordBreak); e.ToolTipSize = new Size(Math.Min(S(380), sz.Width + S(20)), sz.Height + S(14)); };
            t.Draw += (s, e) =>
            {
                using (var b = new SolidBrush(Surface2)) e.Graphics.FillRectangle(b, e.Bounds);
                using (var p = new Pen(Bordure)) e.Graphics.DrawRectangle(p, 0, 0, e.Bounds.Width - 1, e.Bounds.Height - 1);
                TextRenderer.DrawText(e.Graphics, e.ToolTipText, f, new Rectangle(S(10), S(7), e.Bounds.Width - S(20), e.Bounds.Height - S(14)), Texte, TextFormatFlags.WordBreak);
            };
            return t;
        }

        // Menus sombres
        public sealed class RenduMenu : ToolStripProfessionalRenderer
        {
            public RenduMenu() : base(new Couleurs()) { RoundedEdges = false; }
            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) { e.TextColor = e.Item.Enabled ? Texte : Texte3; base.OnRenderItemText(e); }
            protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
            {
                var g = e.Graphics; Lisse(g);
                var r = e.ImageRectangle; float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
                using (var p = new Pen(Vert, Sf(2f))) g.DrawLines(p, new[] { new PointF(cx - Sf(5), cy), new PointF(cx - Sf(1.5f), cy + Sf(3.5f)), new PointF(cx + Sf(5), cy - Sf(4)) });
            }
            protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e) { e.ArrowColor = Texte2; base.OnRenderArrow(e); }
            sealed class Couleurs : ProfessionalColorTable
            {
                public override Color ToolStripDropDownBackground => Surface2;
                public override Color ImageMarginGradientBegin => Surface2;
                public override Color ImageMarginGradientMiddle => Surface2;
                public override Color ImageMarginGradientEnd => Surface2;
                public override Color MenuBorder => Bordure;
                public override Color MenuItemBorder => Survol;
                public override Color MenuItemSelected => Survol;
                public override Color MenuItemSelectedGradientBegin => Survol;
                public override Color MenuItemSelectedGradientEnd => Survol;
                public override Color CheckBackground => Surface2;
                public override Color CheckSelectedBackground => Survol;
                public override Color CheckPressedBackground => Survol;
                public override Color SeparatorDark => Bordure;
                public override Color SeparatorLight => Surface2;
            }
        }
    }

    // ------------------------------------------------------------------ bouton arrondi, animé au survol
    enum StyleBouton { Primaire, Secondaire, Fantome }
    enum IconeBouton { Aucune, Lecture, Arret }

    class BoutonRond : Control
    {
        public StyleBouton Style = StyleBouton.Secondaire;
        public IconeBouton Icone = IconeBouton.Aucune;
        Color _accent = Theme.Vert;
        public Color Accent { get => _accent; set { _accent = value; Invalidate(); } }
        public float Rayon = 8;
        protected bool _survol, _appui;
        float _anim;   // 0 = repos, 1 = survol
        readonly Timer _t = new Timer { Interval = 15 };

        public BoutonRond()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            SetStyle(ControlStyles.Selectable, false);
            Cursor = Cursors.Hand;
            Font = Theme.F(9.5f, true);
            ForeColor = Theme.Texte;
            BackColor = Color.Transparent;
            Height = S(34);
            _t.Tick += (s, e) =>
            {
                float cible = _survol && Enabled ? 1 : 0;
                _anim += Math.Sign(cible - _anim) * 0.2f;
                if (Math.Abs(_anim - cible) < 0.2f) { _anim = cible; _t.Stop(); }
                Invalidate();
            };
        }

        public void AjusterLargeur(int marge = 18)
        {
            int w = TextRenderer.MeasureText(Text, Font).Width + 2 * S(marge) + (Icone != IconeBouton.Aucune ? S(22) : 0);
            Width = w;
        }

        protected override void OnMouseEnter(EventArgs e) { _survol = true; _t.Start(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _survol = false; _appui = false; _t.Start(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { _appui = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _appui = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Cursor = Enabled ? Cursors.Hand : Cursors.Default; Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }

        protected Color CouleurFond()
        {
            switch (Style)
            {
                case StyleBouton.Primaire:
                    var c = Theme.Melange(Accent, Color.White, 0.12f * _anim);
                    return _appui ? Theme.Melange(Accent, Color.Black, 0.15f) : c;
                case StyleBouton.Fantome: return Theme.Melange(Color.FromArgb(0, Theme.Survol), Theme.Survol, _anim);
                default: return _appui ? Theme.Bordure : Theme.Melange(Theme.Surface2, Theme.Survol, _anim);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.Lisse(g);
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            if (Style == StyleBouton.Primaire && Enabled && _anim > 0)
                for (int i = 3; i >= 1; i--)   // halo
                    using (var p = Theme.Arrondi(RectangleF.Inflate(r, -3 + i, -3 + i), Sf(Rayon) + i))
                    using (var b = new SolidBrush(Color.FromArgb((int)(18 * _anim), Accent))) g.FillPath(b, p);
            using (var p = Theme.Arrondi(Style == StyleBouton.Primaire ? RectangleF.Inflate(r, -3, -3) : r, Sf(Rayon)))
            {
                Color fond = CouleurFond();
                if (!Enabled) fond = Style == StyleBouton.Primaire ? Theme.Surface2 : Theme.Melange(fond, Theme.Surface, 0.5f);
                using (var b = new SolidBrush(fond)) g.FillPath(b, p);
                if (Style == StyleBouton.Secondaire)
                    using (var pen = new Pen(Enabled ? Theme.Melange(Theme.Bordure, Theme.Texte3, _anim) : Theme.Bordure)) g.DrawPath(pen, p);
            }
            DessinerContenu(g, r);
        }

        protected virtual void DessinerContenu(Graphics g, RectangleF r)
        {
            Color c = !Enabled ? Theme.Texte3 : Style == StyleBouton.Primaire ? Color.White : ForeColor;
            var sz = TextRenderer.MeasureText(Text, Font);
            int largeurIcone = Icone != IconeBouton.Aucune ? S(22) : 0;
            int x = (Width - sz.Width - largeurIcone) / 2;
            if (Icone != IconeBouton.Aucune)
            {
                float cy = Height / 2f, s = Sf(Font.Size * 0.95f);
                using (var b = new SolidBrush(c))
                {
                    if (Icone == IconeBouton.Lecture) g.FillPolygon(b, new[] { new PointF(x, cy - s * 0.75f), new PointF(x + s * 1.3f, cy), new PointF(x, cy + s * 0.75f) });
                    else using (var p = Theme.Arrondi(new RectangleF(x, cy - s * 0.65f, s * 1.3f, s * 1.3f), Sf(2))) g.FillPath(b, p);
                }
                x += largeurIcone;
            }
            TextRenderer.DrawText(g, Text, Font, new Rectangle(x, 0, sz.Width + 4, Height), c, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding);
        }
    }

    // ------------------------------------------------------------------ sélecteur : « Libellé  Valeur ⌄ », ouvre un menu sombre
    sealed class Selecteur : BoutonRond
    {
        public string Libelle;
        public Func<List<Tuple<string, object>>> Options;
        public Func<object, object, bool> Egal = (a, b) => Equals(a, b);
        public object Selection;
        string _valeur = "";
        public int LargeurMax = 320;
        public event Action Changement;
        static readonly Font FLib = new Font("Segoe UI", 9f);

        public Selecteur(string libelle) { Libelle = libelle; Style = StyleBouton.Secondaire; }

        public void Choisir(object valeur, string texte) { Selection = valeur; _valeur = texte; Ajuster(); Invalidate(); }

        void Ajuster()
        {
            int w = S(14) + TextRenderer.MeasureText(Libelle, FLib).Width + S(8) + TextRenderer.MeasureText(_valeur, Font).Width + S(30);
            Width = Math.Min(S(LargeurMax), w);
        }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            if (Options == null) return;
            var menu = new ContextMenuStrip { Renderer = new Theme.RenduMenu(), ShowImageMargin = false, ShowCheckMargin = true, Font = new Font("Segoe UI", 9.5f) };
            foreach (var o in Options())
            {
                var it = new ToolStripMenuItem(o.Item1) { Checked = Egal(o.Item2, Selection), Padding = new Padding(0, S(3), 0, S(3)) };
                var val = o.Item2; var txt = o.Item1;
                it.Click += (s, a) => { Choisir(val, txt); Changement?.Invoke(); };
                menu.Items.Add(it);
            }
            menu.Closed += (s, a) => BeginInvoke(new Action(menu.Dispose));
            menu.Show(this, new Point(0, Height + S(4)));
        }

        protected override void DessinerContenu(Graphics g, RectangleF r)
        {
            int x = S(14);
            var szL = TextRenderer.MeasureText(Libelle, FLib);
            TextRenderer.DrawText(g, Libelle, FLib, new Rectangle(x, 0, szL.Width + 2, Height), Theme.Texte2, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            x += szL.Width + S(8);
            TextRenderer.DrawText(g, _valeur, Font, new Rectangle(x, 0, Width - x - S(28), Height), Enabled ? Theme.Texte : Theme.Texte3,
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
            float cx = Width - Sf(16), cy = Height / 2f;
            using (var p = new Pen(Enabled ? Theme.Texte2 : Theme.Texte3, Sf(1.6f))) g.DrawLines(p, new[] { new PointF(cx - Sf(4), cy - Sf(2)), new PointF(cx, cy + Sf(2)), new PointF(cx + Sf(4), cy - Sf(2)) });
        }
    }

    // ------------------------------------------------------------------ bandeau du verdict : pastille + titre + sous-titre
    enum Humeur { Neutre, Bien, Mal, EnCours, Info }

    // ------------------------------------------------------------------ bandeau du verdict (grand titre en tête)
    sealed class Bandeau : Control
    {
        public Humeur Humeur = Humeur.Neutre;
        public string Titre = "", SousTitre = "", Surtitre = "";
        static readonly Font FT = new Font("Segoe UI", 17f, FontStyle.Bold), FS = new Font("Segoe UI", 10f), FSur = new Font("Segoe UI", 8f, FontStyle.Bold);
        public float Phase;   // animation de la pastille « en cours »
        static int X => S(100);

        public Bandeau()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Fond; Margin = new Padding(0, S(4), 0, S(16)); Height = S(100);
        }

        public void Afficher(Humeur h, string titre, string sousTitre, string surtitre = null)
        {
            Humeur = h; Titre = titre ?? ""; SousTitre = sousTitre ?? ""; Surtitre = surtitre ?? "";
            Ajuster(Width); Invalidate();
        }

        int Tw(int largeur) => Math.Max(100, largeur - X - S(24));
        int HSur => Surtitre.Length > 0 ? TextRenderer.MeasureText(Surtitre, FSur).Height + S(3) : 0;
        int HTitre(int tw) => TextRenderer.MeasureText(Titre, FT, new Size(tw, 1000), TextFormatFlags.WordBreak).Height;
        int HSous(int tw) => SousTitre.Length > 0 ? S(6) + TextRenderer.MeasureText(SousTitre, FS, new Size(tw, 1000), TextFormatFlags.WordBreak).Height : 0;

        public void Ajuster(int largeur)
        {
            Width = largeur;
            int tw = Tw(largeur);
            Height = Math.Max(S(104), S(26) + HSur + HTitre(tw) + HSous(tw) + S(26));
        }

        Color Couleur => Humeur == Humeur.Bien ? Theme.Vert : Humeur == Humeur.Mal ? Theme.Rouge : Humeur == Humeur.EnCours ? Theme.Rouge : Theme.Bleu;

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Theme.Lisse(g); g.Clear(BackColor);
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            float d = Sf(52), cx = Sf(26) + d / 2, cy = Height / 2f;
            using (var p = Theme.Arrondi(r, Sf(16)))
            {
                using (var b = new LinearGradientBrush(new RectangleF(-1, 0, Width + 2, Height), Theme.Melange(Theme.Surface, Couleur, 0.09f), Theme.Surface, LinearGradientMode.Horizontal)) g.FillPath(b, p);
                // halo coloré derrière la pastille
                var clip = g.Clip; g.SetClip(p);
                using (var halo = new GraphicsPath())
                {
                    halo.AddEllipse(cx - Sf(170), cy - Sf(170), Sf(340), Sf(340));
                    using (var pb = new PathGradientBrush(halo) { CenterColor = Color.FromArgb(46, Couleur), SurroundColors = new[] { Color.FromArgb(0, Couleur) } })
                        g.FillPath(pb, halo);
                }
                // reflet en haut
                using (var b = new LinearGradientBrush(new RectangleF(0, -1, Width, Height / 2f + 2), Color.FromArgb(14, Color.White), Color.FromArgb(0, Color.White), LinearGradientMode.Vertical))
                    g.FillRectangle(b, 0, 0, Width, Height / 2f);
                g.Clip = clip;
                using (var pen = new Pen(Theme.Melange(Theme.Bordure, Couleur, 0.30f))) g.DrawPath(pen, p);
            }
            // Pastille
            var rc = new RectangleF(cx - d / 2, cy - d / 2, d, d);
            float pulse = Humeur == Humeur.EnCours ? (float)(0.5 + 0.5 * Math.Sin(Phase)) : 1f;
            float ext = Sf(Humeur == Humeur.EnCours ? 5 + 5 * pulse : 7);
            using (var b = new SolidBrush(Color.FromArgb((int)(Humeur == Humeur.EnCours ? 30 + 40 * pulse : 42), Couleur))) g.FillEllipse(b, RectangleF.Inflate(rc, ext, ext));
            using (var b = new LinearGradientBrush(rc, Theme.Melange(Couleur, Color.White, 0.18f), Theme.Melange(Couleur, Color.Black, 0.12f), LinearGradientMode.Vertical)) g.FillEllipse(b, rc);
            // Pictogramme dessiné autour de (0, 0) à l'échelle d'affichage
            var etat = g.Save();
            g.TranslateTransform(cx, cy); g.ScaleTransform(E, E); cx = 0; cy = 0;
            using (var p = new Pen(Color.White, 3.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                if (Humeur == Humeur.Bien) g.DrawLines(p, new[] { new PointF(cx - 11, cy + 1), new PointF(cx - 3.5f, cy + 8.5f), new PointF(cx + 12, cy - 7.5f) });
                else if (Humeur == Humeur.Mal) { g.DrawLine(p, cx, cy - 12, cx, cy + 3); using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, cx - 2.4f, cy + 8f, 4.8f, 4.8f); }
                else if (Humeur == Humeur.EnCours) using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, cx - 9, cy - 9, 18, 18);
                else if (Humeur == Humeur.Info) { g.DrawLine(p, cx, cy - 2, cx, cy + 11); using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, cx - 2.6f, cy - 12f, 5.2f, 5.2f); }
                else using (var b = new SolidBrush(Color.White)) g.FillPolygon(b, new[] { new PointF(cx - 7, cy - 12), new PointF(cx + 13, cy), new PointF(cx - 7, cy + 12) });
            }
            g.Restore(etat);
            int tw = Tw(Width), hsur = HSur, ht = HTitre(tw), hs = HSous(tw);
            int y = (Height - hsur - ht - hs) / 2;
            if (hsur > 0) TextRenderer.DrawText(g, Surtitre, FSur, new Point(X + 1, y), Theme.Melange(Couleur, Color.White, 0.30f));
            y += hsur;
            TextRenderer.DrawText(g, Titre, FT, new Rectangle(X, y, tw, ht), Theme.Texte, TextFormatFlags.WordBreak);
            if (hs > 0) TextRenderer.DrawText(g, SousTitre, FS, new Rectangle(X + 1, y + ht + S(6), tw, hs - S(6)), Theme.Texte2, TextFormatFlags.WordBreak);
        }
    }

    // ------------------------------------------------------------------ pictogrammes des pièces (dessinés, nets à toutes les tailles)
    static class Picto
    {
        public static void Dessiner(Graphics g, string nom, RectangleF r, Color c)
        {
            float x = r.X, y = r.Y, w = r.Width, h = r.Height;
            Func<float, float, PointF> P = (u, v) => new PointF(x + u * w, y + v * h);
            Func<float, float, float, float, RectangleF> R = (u, v, uw, vh) => new RectangleF(x + u * w, y + v * h, uw * w, vh * h);
            using (var pen = new Pen(c, Math.Max(1.6f, w / 13f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            using (var b = new SolidBrush(c))
            {
                string n = nom ?? "";
                if (n.StartsWith("GPU"))
                {
                    using (var p = Theme.Arrondi(R(0.04f, 0.2f, 0.92f, 0.56f), w * 0.08f)) g.DrawPath(pen, p);
                    g.DrawEllipse(pen, R(0.2f, 0.3f, 0.36f, 0.36f));
                    g.FillEllipse(b, R(0.335f, 0.435f, 0.09f, 0.09f));
                    g.DrawLine(pen, P(0.68f, 0.36f), P(0.82f, 0.36f));
                    g.DrawLine(pen, P(0.68f, 0.5f), P(0.82f, 0.5f));
                    g.DrawLine(pen, P(0.68f, 0.64f), P(0.82f, 0.64f));
                    g.DrawLine(pen, P(0.16f, 0.76f), P(0.16f, 0.88f));
                    g.DrawLine(pen, P(0.16f, 0.88f), P(0.6f, 0.88f));
                }
                else if (n.StartsWith("Processeur"))
                {
                    using (var p = Theme.Arrondi(R(0.22f, 0.22f, 0.56f, 0.56f), w * 0.08f)) g.DrawPath(pen, p);
                    using (var p = Theme.Arrondi(R(0.38f, 0.38f, 0.24f, 0.24f), w * 0.04f)) g.FillPath(b, p);
                    foreach (float t in new[] { 0.36f, 0.5f, 0.64f })
                    {
                        g.DrawLine(pen, P(t, 0.06f), P(t, 0.2f)); g.DrawLine(pen, P(t, 0.8f), P(t, 0.94f));
                        g.DrawLine(pen, P(0.06f, t), P(0.2f, t)); g.DrawLine(pen, P(0.8f, t), P(0.94f, t));
                    }
                }
                else if (n.StartsWith("Mémoire"))
                {
                    using (var p = Theme.Arrondi(R(0.02f, 0.28f, 0.96f, 0.38f), w * 0.05f)) g.DrawPath(pen, p);
                    foreach (float u in new[] { 0.14f, 0.37f, 0.6f }) g.FillRectangle(b, R(u, 0.37f, 0.16f, 0.2f));
                    foreach (float u in new[] { 0.12f, 0.24f, 0.36f, 0.6f, 0.72f, 0.84f }) g.DrawLine(pen, P(u, 0.72f), P(u, 0.8f));
                }
                else if (n.StartsWith("Disque"))
                {
                    using (var p = Theme.Arrondi(R(0.1f, 0.06f, 0.8f, 0.88f), w * 0.1f)) g.DrawPath(pen, p);
                    g.DrawEllipse(pen, R(0.27f, 0.2f, 0.46f, 0.46f));
                    g.FillEllipse(b, R(0.455f, 0.385f, 0.09f, 0.09f));
                    g.DrawLine(pen, P(0.5f, 0.43f), P(0.7f, 0.78f));
                }
                else if (n.StartsWith("Pilote"))
                {
                    g.DrawLines(pen, new[] { P(0.32f, 0.22f), P(0.08f, 0.5f), P(0.32f, 0.78f) });
                    g.DrawLines(pen, new[] { P(0.68f, 0.22f), P(0.92f, 0.5f), P(0.68f, 0.78f) });
                    g.DrawLine(pen, P(0.58f, 0.14f), P(0.42f, 0.86f));
                }
                else if (n.StartsWith("Programmes"))
                {
                    using (var p = Theme.Arrondi(R(0.3f, 0.1f, 0.64f, 0.5f), w * 0.07f)) g.DrawPath(pen, p);
                    using (var p = Theme.Arrondi(R(0.06f, 0.4f, 0.64f, 0.5f), w * 0.07f)) { using (var f = new SolidBrush(Theme.Surface)) g.FillPath(f, p); g.DrawPath(pen, p); }
                    g.DrawLine(pen, P(0.06f, 0.54f), P(0.7f, 0.54f));
                }
                else if (n.StartsWith("Alimentation"))
                {
                    g.FillPolygon(b, new[] { P(0.58f, 0.04f), P(0.2f, 0.56f), P(0.46f, 0.56f), P(0.4f, 0.96f), P(0.8f, 0.42f), P(0.54f, 0.42f) });
                }
                else if (n.StartsWith("Le jeu"))
                {
                    using (var p = Theme.Arrondi(R(0.02f, 0.24f, 0.96f, 0.54f), h * 0.27f)) g.DrawPath(pen, p);
                    g.DrawLine(pen, P(0.17f, 0.51f), P(0.39f, 0.51f));
                    g.DrawLine(pen, P(0.28f, 0.4f), P(0.28f, 0.62f));
                    g.FillEllipse(b, R(0.64f, 0.36f, 0.11f, 0.11f));
                    g.FillEllipse(b, R(0.76f, 0.52f, 0.11f, 0.11f));
                }
                else
                {
                    g.DrawEllipse(pen, R(0.08f, 0.08f, 0.84f, 0.84f));
                    g.DrawLine(pen, P(0.5f, 0.28f), P(0.5f, 0.56f));
                    g.FillEllipse(b, R(0.445f, 0.66f, 0.11f, 0.11f));
                }
            }
        }
    }

    // ------------------------------------------------------------------ carte « ce qui ne va pas »
    sealed class Carte : Control
    {
        readonly Composant _c;
        readonly string _faut, _detail;
        static readonly Font FTitre = new Font("Segoe UI", 12.5f, FontStyle.Bold), FEtiq = new Font("Segoe UI", 7.5f, FontStyle.Bold),
                             FFaut = new Font("Segoe UI", 14f, FontStyle.Bold), FDet = new Font("Segoe UI", 9.25f), FTexte = new Font("Segoe UI", 9.75f),
                             FBadge = new Font("Segoe UI", 7.5f, FontStyle.Bold);
        static int P => S(22); static int Ico => S(42); static int HautBadge => S(22); static int PadBoite => S(16); static int Gouttiere => S(28);

        public Carte(Composant c)
        {
            _c = c;
            Decouper(c.IlFaudrait, out _faut, out _detail);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Fond;
            Margin = new Padding(0, 0, 0, S(14));
            Width = 600; Height = 160;
        }

        // « VRAM ≥ 10 Go (le jeu a demandé…). Une carte… » → valeur à chercher (en grand) + précisions (en petit). Le texte complet reste dans le rapport.
        static void Decouper(string s, out string tete, out string detail)
        {
            tete = (s ?? "").Trim(); detail = "";
            if (tete.Length == 0) return;
            Func<string, int> fin = t => new[] { t.IndexOf(". "), t.IndexOf(" : ") }.Where(i => i > 0).DefaultIfEmpty(int.MaxValue).Min();
            string sans = tete, paren = null;
            int a = tete.IndexOf(" (");
            if (a > 0 && a < fin(tete))
            {
                // parenthèse fermante correspondante (les parenthèses peuvent être imbriquées)
                int prof = 0, b = -1;
                for (int i = a + 1; i < tete.Length; i++)
                {
                    if (tete[i] == '(') prof++;
                    else if (tete[i] == ')' && --prof == 0) { b = i; break; }
                }
                if (b > a) { paren = tete.Substring(a + 2, b - a - 2).Trim(); sans = tete.Substring(0, a) + tete.Substring(b + 1); }
            }
            int cut = fin(sans);
            string reste = "";
            if (cut < int.MaxValue) { reste = sans.Substring(cut + (sans.Substring(cut).StartsWith(". ") ? 2 : 3)).Trim(); sans = sans.Substring(0, cut); }
            tete = sans.Trim().TrimEnd('.').Trim();
            Func<string, string> maj = t => string.IsNullOrEmpty(t) ? t : char.ToUpper(t[0]) + t.Substring(1);
            Func<string, string> point = t => string.IsNullOrEmpty(t) ? t : (".!?…".IndexOf(t[t.Length - 1]) >= 0 ? t : t + ".");
            var parts = new[] { paren, reste }.Where(t => !string.IsNullOrEmpty(t)).Select(t => point(maj(t)));
            detail = string.Join(" ", parts);
        }

        Color Couleur => _c.Etat == Etat.EnCause ? Theme.Rouge : Theme.Orange;
        Color Clair => Theme.Melange(Couleur, Color.White, 0.32f);

        static int H(string t, Font f, int w) => string.IsNullOrEmpty(t) ? 0 : TextRenderer.MeasureText(t, f, new Size(w, 10000), TextFormatFlags.WordBreak).Height;
        int LargeurBadge => TextRenderer.MeasureText(Analyse.LibelleEtat(_c.Etat), FBadge).Width + S(18);
        int XTitre => P + Ico + S(14);
        int TwTitre => Math.Max(80, Width - XTitre - LargeurBadge - P - S(12));
        int TwBoite => Math.Max(80, Width - 2 * P - 2 * PadBoite);
        bool DeuxColonnes => Width >= S(760) && !string.IsNullOrEmpty(_c.Constat) && !string.IsNullOrEmpty(_c.Conseil);
        int TwCol => DeuxColonnes ? (Width - 2 * P - Gouttiere) / 2 : Width - 2 * P;

        int HauteurBoite()
        {
            if (string.IsNullOrEmpty(_faut)) return 0;
            int h = PadBoite + H("IL FAUDRAIT", FEtiq, TwBoite) + S(4) + H(_faut, FFaut, TwBoite);
            if (_detail.Length > 0) h += S(6) + H(_detail, FDet, TwBoite);
            return h + PadBoite;
        }

        IEnumerable<Tuple<string, string>> Blocs()
        {
            if (!string.IsNullOrEmpty(_c.Constat)) yield return Tuple.Create("POURQUOI", _c.Constat);
            if (!string.IsNullOrEmpty(_c.Conseil)) yield return Tuple.Create("SANS RIEN ACHETER", _c.Conseil);
        }

        // Texte en puces : une idée par ligne, sous-éléments (« – ») en retrait
        static int Retrait(string l) => l.StartsWith("– ") ? S(30) : S(14);
        static string SansTiret(string l) => l.StartsWith("– ") ? l.Substring(2) : l;
        internal static int HPuces(string t, int w)
        {
            var ls = Analyse.Lignes(t);
            return ls.Sum(l => H(SansTiret(l), FTexte, w - Retrait(l))) + S(6) * Math.Max(0, ls.Count - 1);
        }
        internal static void DessinerPuces(Graphics g, string t, int x, int y, int w, Color couleur, Color puce)
        {
            foreach (var l in Analyse.Lignes(t))
            {
                string txt = SansTiret(l); int r = Retrait(l), h = H(txt, FTexte, w - r);
                int hl = TextRenderer.MeasureText("Ag", FTexte).Height;
                float d = l.StartsWith("– ") ? Sf(4) : Sf(5);
                using (var b = new SolidBrush(puce))
                    if (l.StartsWith("– ")) g.FillRectangle(b, x + r - Sf(12), y + hl / 2f - Sf(1), Sf(7), Sf(2));
                    else g.FillEllipse(b, x + Sf(2), y + hl / 2f - d / 2, d, d);
                TextRenderer.DrawText(g, txt, FTexte, new Rectangle(x + r, y, w - r, h), couleur, TextFormatFlags.WordBreak);
                y += h + S(6);
            }
        }

        int HauteurBlocs()
        {
            var bl = Blocs().ToList();
            if (bl.Count == 0) return 0;
            Func<Tuple<string, string>, int> hb = x => H(x.Item1, FEtiq, TwCol) + S(6) + HPuces(x.Item2, TwCol);
            if (DeuxColonnes) return bl.Max(hb);
            return bl.Sum(hb) + S(16) * (bl.Count - 1);
        }

        public void Ajuster(int largeur)
        {
            Width = largeur;
            int hEntete = Math.Max(Ico, H(_c.Nom, FTitre, TwTitre));
            int h = P + hEntete;
            int hb = HauteurBoite(); if (hb > 0) h += S(16) + hb;
            int hc = HauteurBlocs(); if (hc > 0) h += S(18) + hc;
            Height = h + P;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Theme.Lisse(g); g.Clear(BackColor);
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var p = Theme.Arrondi(r, Sf(14)))
            {
                using (var b = new SolidBrush(Theme.Surface)) g.FillPath(b, p);
                var clip = g.Clip; g.SetClip(p);
                using (var halo = new GraphicsPath())
                {
                    halo.AddEllipse(-Sf(160), -Sf(160), Sf(420), Sf(320));
                    using (var pb = new PathGradientBrush(halo) { CenterColor = Color.FromArgb(30, Couleur), SurroundColors = new[] { Color.FromArgb(0, Couleur) } })
                        g.FillPath(pb, halo);
                }
                using (var b = new SolidBrush(Couleur)) g.FillRectangle(b, 0, 0, Sf(4), Height);
                g.Clip = clip;
                using (var pen = new Pen(Theme.Melange(Theme.Bordure, Couleur, 0.18f))) g.DrawPath(pen, p);
            }

            // En-tête : pictogramme, nom, badge
            var ri = new RectangleF(P, P, Ico, Ico);
            using (var p = Theme.Arrondi(ri, Sf(11))) using (var b = new SolidBrush(Color.FromArgb(34, Couleur))) g.FillPath(b, p);
            Picto.Dessiner(g, _c.Nom, RectangleF.Inflate(ri, -Sf(9), -Sf(9)), Clair);
            int ht = H(_c.Nom, FTitre, TwTitre), hEntete = Math.Max(Ico, ht);
            TextRenderer.DrawText(g, _c.Nom, FTitre, new Rectangle(XTitre, P + (hEntete - ht) / 2, TwTitre, ht), Theme.Texte, TextFormatFlags.WordBreak);
            string badge = Analyse.LibelleEtat(_c.Etat);
            var rb = new RectangleF(Width - P - LargeurBadge, P + (Ico - HautBadge) / 2f, LargeurBadge, HautBadge);
            using (var p = Theme.Arrondi(rb, HautBadge / 2f))
            {
                using (var b = new SolidBrush(Color.FromArgb(40, Couleur))) g.FillPath(b, p);
                using (var pen = new Pen(Color.FromArgb(90, Couleur))) g.DrawPath(pen, p);
            }
            TextRenderer.DrawText(g, badge, FBadge, Rectangle.Round(rb), Clair, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            int y = P + hEntete;

            // Encadré « Il faudrait »
            int hb = HauteurBoite();
            if (hb > 0)
            {
                y += S(16);
                var rbx = new RectangleF(P + 0.5f, y + 0.5f, Width - 2 * P - 1, hb - 1);
                using (var p = Theme.Arrondi(rbx, Sf(10)))
                {
                    using (var b = new LinearGradientBrush(new RectangleF(rbx.X - 1, rbx.Y, rbx.Width + 2, rbx.Height), Color.FromArgb(30, Couleur), Color.FromArgb(12, Couleur), LinearGradientMode.Horizontal)) g.FillPath(b, p);
                    using (var pen = new Pen(Color.FromArgb(64, Couleur))) g.DrawPath(pen, p);
                }
                int x = P + PadBoite, yy = y + PadBoite, h;
                h = H("IL FAUDRAIT", FEtiq, TwBoite);
                TextRenderer.DrawText(g, "IL FAUDRAIT", FEtiq, new Rectangle(x, yy, TwBoite, h), Theme.Melange(Couleur, Theme.Texte2, 0.35f), TextFormatFlags.WordBreak);
                yy += h + S(4);
                h = H(_faut, FFaut, TwBoite);
                TextRenderer.DrawText(g, _faut, FFaut, new Rectangle(x, yy, TwBoite, h), Clair, TextFormatFlags.WordBreak);
                yy += h;
                if (_detail.Length > 0)
                {
                    yy += S(6); h = H(_detail, FDet, TwBoite);
                    TextRenderer.DrawText(g, _detail, FDet, new Rectangle(x, yy, TwBoite, h), Theme.Texte2, TextFormatFlags.WordBreak);
                }
                y += hb;
            }

            // Pourquoi / Sans rien acheter
            var bl = Blocs().ToList();
            if (bl.Count > 0)
            {
                y += S(18);
                int tw = TwCol, x = P, y0 = y;
                foreach (var b in bl)
                {
                    int h1 = H(b.Item1, FEtiq, tw), h2 = HPuces(b.Item2, tw);
                    TextRenderer.DrawText(g, b.Item1, FEtiq, new Rectangle(x, y, tw, h1), Theme.Texte3, TextFormatFlags.WordBreak);
                    DessinerPuces(g, b.Item2, x, y + h1 + S(6), tw, Theme.Texte2, Theme.Melange(Couleur, Theme.Texte3, 0.4f));
                    if (DeuxColonnes) { x += tw + Gouttiere; y = y0; }
                    else y += h1 + S(6) + h2 + S(16);
                }
                if (DeuxColonnes) using (var pen = new Pen(Theme.Bordure)) g.DrawLine(pen, P + tw + Gouttiere / 2f, y0 + 2, P + tw + Gouttiere / 2f, Height - P - 2);
            }
        }
    }

    // ------------------------------------------------------------------ configuration nécessaire pour le jeu analysé
    sealed class TableSpecs : Control
    {
        readonly Specs _sp; readonly string _jeu;
        static readonly Font FEtiq = new Font("Segoe UI", 7.5f, FontStyle.Bold), FTitre = new Font("Segoe UI", 12.5f, FontStyle.Bold),
                             FNom = new Font("Segoe UI", 9.75f), FVal = new Font("Segoe UI", 9.75f), FBesoin = new Font("Segoe UI", 10.5f, FontStyle.Bold),
                             FEqv = new Font("Segoe UI", 9.75f, FontStyle.Bold),
                             FMod = new Font("Segoe UI", 9f), FModB = new Font("Segoe UI", 9f, FontStyle.Bold), FChoix = new Font("Segoe UI", 8f);
        static int P => S(22); static int HL => S(34); static int HE => S(25); static int HM => S(24);
        const string TitreEquiv = "MÊME BESOIN, AUTRES GÉNÉRATIONS  ·  ORDRE DE GRANDEUR (± 20 %)  ·  CLIQUER SUR UNE GÉNÉRATION POUR VOIR SES MODÈLES";
        string NoteModeles => "Variantes F / KF regroupées. Pastille verte : le modèle atteint la fréquence et le nombre de cœurs nécessaires (GPU : les TFLOPS et la VRAM) ; "
            + "en orange, la valeur qui manque. Cœurs : seuls les cœurs performants (P) comptent, et il en faut moins sur un modèle plus rapide. "
            + "Les X3D (grand cache L3) vont souvent plus vite en jeu que leur fréquence ne l'indique. La fréquence tenue en jeu dépasse souvent la fréquence boost de la fiche."
            + (_gpuPortable
                ? " GPU portables : leur puissance dépend de celle que le fabricant du portable donne à la carte (TGP) ; la fourchette va de la version la moins puissante à la plus puissante. "
                  + "Pastille mi-verte, mi-orange : suffit seulement dans les versions les plus puissantes (voir la fréquence boost sur la fiche du portable)."
                : " Un GPU pour portable a moins de TFLOPS que la carte de bureau du même nom : voir « Portable ».")
            + (_cpuPortable ? " Processeurs portables : la fréquence turbo n'est tenue qu'avec une alimentation et un refroidissement suffisants." : "");
        bool _cpuPortable, _gpuPortable;   // choix Bureau / Portable de chaque colonne, réglé par défaut sur le type de ce PC
        readonly HashSet<string> _ouverts = new HashSet<string>();   // générations dépliées (« c3 », « g2 »…)
        readonly List<KeyValuePair<Rectangle, string>> _zones = new List<KeyValuePair<Rectangle, string>>();
        string _survol;
        readonly List<KeyValuePair<Rectangle, string>> _bulles = new List<KeyValuePair<Rectangle, string>>();   // texte complet des jeux, au survol
        string _bulle;
        const string ColCpu = "PROCESSEUR : VITESSE D'UN CŒUR (TURBO MAX)", ColGpu = "GPU : TFLOPS FP32 DE LA FICHE";
        bool AEquiv => _sp.EquivCpu.Count > 0 || _sp.EquivGpu.Count > 0;
        bool DeuxCol => Tw >= S(600) && _sp.EquivCpu.Count > 0 && _sp.EquivGpu.Count > 0;
        int HEquiv => AEquiv ? Equiv(null, 0) : 0;

        public TableSpecs(Specs sp, string jeu)
        {
            _sp = sp; _jeu = jeu; _cpuPortable = sp.CpuPortable; _gpuPortable = sp.GpuPortable;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable | ControlStyles.StandardDoubleClick, false);   // pas de saut de défilement au clic ; chaque clic compte
            BackColor = Theme.Fond; Margin = new Padding(0, S(10), 0, S(14));
        }

        string Zone(Point p) { foreach (var z in _zones) if (z.Key.Contains(p)) return z.Value; return null; }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            string k = Zone(e.Location);
            Cursor = k != null ? Cursors.Hand : Cursors.Default;
            string b = null; foreach (var z in _bulles) if (z.Key.Contains(e.Location)) b = z.Value;
            if (b != _bulle) { _bulle = b; Theme.Bulle.SetToolTip(this, b ?? ""); }
            if (k != _survol) { _survol = k; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (_survol != null) { _survol = null; Invalidate(); } }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            string k = e.Button == MouseButtons.Left ? Zone(e.Location) : null;
            if (k == null) return;
            if (k.EndsWith(":b") || k.EndsWith(":p"))
            {
                bool portable = k.EndsWith(":p");
                if (k[0] == 'c') _cpuPortable = portable; else _gpuPortable = portable;
            }
            else if (!_ouverts.Remove(k)) _ouverts.Add(k);
            Ajuster(Width);
        }

        static int H(string t, Font f, int w) => string.IsNullOrEmpty(t) ? 0 : TextRenderer.MeasureText(t, f, new Size(w, 10000), TextFormatFlags.WordBreak).Height;
        string Titre => _sp.Titre ?? "Pour jouer comme cette partie" + (_sp.Fps.HasValue ? " : " + _sp.Fps.Value.ToString("0", Outils.Fr) + " FPS, mêmes réglages" : ", mêmes réglages");
        bool AvecSource => _sp.Lignes.Any(l => !string.IsNullOrEmpty(l.Source));   // configuration cumulée : colonne « exigé par »
        string Precisions => string.Join("\n", _sp.Precisions);
        int Tw => Width - 2 * P;
        int XCePc => P + (int)(Tw * (AvecSource ? 0.30 : 0.44));
        int XBesoin => P + (int)(Tw * (AvecSource ? 0.50 : 0.68));
        int XSource => P + (int)(Tw * 0.75);

        public void Ajuster(int largeur)
        {
            Width = largeur;
            int h = P + H("X", FEtiq, Tw) + S(4) + H(Titre, FTitre, Tw) + S(16) + H("X", FEtiq, Tw) + S(6) + HL * _sp.Lignes.Count + S(18) + HEquiv + Carte.HPuces(Precisions, Tw) + P;
            Height = h; Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Theme.Lisse(g); g.Clear(BackColor);
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var p = Theme.Arrondi(r, Sf(14)))
            {
                using (var b = new SolidBrush(Theme.Surface)) g.FillPath(b, p);
                using (var pen = new Pen(Theme.Bordure)) g.DrawPath(pen, p);
            }
            int y = P, h;
            h = H("X", FEtiq, Tw);
            TextRenderer.DrawText(g, (_sp.Etiquette ?? "CONFIGURATION NÉCESSAIRE POUR CE JEU") + (string.IsNullOrEmpty(_jeu) ? "" : "  ·  " + _jeu.ToUpperInvariant()), FEtiq, new Rectangle(P, y, Tw, h), Theme.Texte3, TextFormatFlags.EndEllipsis);
            y += h + S(4);
            h = H(Titre, FTitre, Tw);
            TextRenderer.DrawText(g, Titre, FTitre, new Rectangle(P, y, Tw, h), Theme.Texte, TextFormatFlags.WordBreak);
            y += h + S(16);
            // En-têtes de colonnes
            h = H("X", FEtiq, Tw);
            TextRenderer.DrawText(g, "CE PC", FEtiq, new Point(XCePc, y), Theme.Texte3);
            TextRenderer.DrawText(g, _sp.ColonneBesoin ?? "NÉCESSAIRE", FEtiq, new Rectangle(XBesoin, y, (AvecSource ? XSource : Width - P) - XBesoin - S(8), h), Theme.Texte3, TextFormatFlags.EndEllipsis);
            if (AvecSource) TextRenderer.DrawText(g, "EXIGÉ PAR", FEtiq, new Point(XSource, y), Theme.Texte3);
            y += h + S(6);
            _bulles.Clear();
            foreach (var l in _sp.Lignes)
            {
                using (var pen = new Pen(Theme.Bordure)) g.DrawLine(pen, P, y, Width - P, y);
                var fl = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
                TextRenderer.DrawText(g, l.Nom, FNom, new Rectangle(P, y, XCePc - P - S(8), HL), Theme.Texte2, fl);
                TextRenderer.DrawText(g, l.CePc, FVal, new Rectangle(XCePc, y, XBesoin - XCePc - S(8), HL), Theme.Texte2, fl);
                Color c = l.PartieOk == false ? Theme.Orange : Theme.Texte;
                int xb = XBesoin;
                if (l.PartieOk.HasValue)
                {
                    // pastille : vert = ce PC suffit, orange = ce PC est en dessous
                    var rc = new RectangleF(xb, y + HL / 2f - Sf(8), Sf(16), Sf(16));
                    Color pc = l.PartieOk.Value ? Theme.Vert : Theme.Orange;
                    using (var b = new SolidBrush(Color.FromArgb(46, pc))) g.FillEllipse(b, rc);
                    using (var b = new SolidBrush(pc)) g.FillEllipse(b, RectangleF.Inflate(rc, -Sf(5), -Sf(5)));
                    xb += S(24);
                }
                TextRenderer.DrawText(g, l.Partie, FBesoin, new Rectangle(xb, y, (AvecSource ? XSource - S(8) : Width - P) - xb, HL), c, fl);
                if (AvecSource && !string.IsNullOrEmpty(l.Source))
                {
                    TextRenderer.DrawText(g, l.Source, FNom, new Rectangle(XSource, y, Width - P - XSource, HL), Theme.Texte2, fl);
                    _bulles.Add(new KeyValuePair<Rectangle, string>(new Rectangle(XSource, y, Width - P - XSource, HL), l.Source));
                }
                y += HL;
            }
            using (var pen = new Pen(Theme.Bordure)) g.DrawLine(pen, P, y, Width - P, y);
            y += S(18);
            if (AEquiv) y = Equiv(g, y);
            Carte.DessinerPuces(g, Precisions, P, y, Tw, Theme.Texte2, Theme.Texte3);
        }

        // Même besoin exprimé pour d'autres générations : deux colonnes (processeur, GPU), ou l'une sous l'autre si c'est étroit.
        // Un clic sur une génération déplie ses modèles. g null : calcule seulement la hauteur.
        int Equiv(Graphics g, int y)
        {
            if (g != null) _zones.Clear();
            int ht = H(TitreEquiv, FEtiq, Tw), he = H("X", FEtiq, Tw);
            if (g != null) TextRenderer.DrawText(g, TitreEquiv, FEtiq, new Rectangle(P, y, Tw, ht), Theme.Texte3, TextFormatFlags.WordBreak);
            y += ht + S(6);
            // colonnes de largeur limitée : sur un écran large, la valeur reste près du nom de la génération
            int gap = S(48), wc = Math.Min(DeuxCol ? (Tw - gap) / 2 : Tw, S(420));
            Func<string, string, List<LigneEquiv>, int, int, int> colonne = (cle, titre, l, x, y0) =>
            {
                bool portable = cle == "c" ? _cpuPortable : _gpuPortable;
                int hh = he + S(10), wch = DessinerChoix(g, cle, portable, x + wc, y0, hh);
                if (g != null) TextRenderer.DrawText(g, titre, FEtiq, new Rectangle(x, y0, wc - wch - S(10), hh), Theme.Texte3, TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter);
                y0 += hh + S(6);
                var fl = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
                for (int i = 0; i < l.Count; i++)
                {
                    var e = l[i]; string k = cle + i; bool ouvert = _ouverts.Contains(k);
                    var mods = portable ? e.ModelesPortable : e.Modeles;
                    if (g != null)
                    {
                        var rl = new Rectangle(x - S(6), y0, wc + S(12), HE);
                        if (mods.Count > 0) _zones.Add(new KeyValuePair<Rectangle, string>(rl, k));
                        float f = (e.CePc ? 0.12f : 0) + (_survol == k && mods.Count > 0 ? 0.08f : 0);
                        if (f > 0) using (var b = new SolidBrush(Theme.Melange(Theme.Surface, Theme.Texte3, f))) g.FillRectangle(b, rl);
                        if (mods.Count > 0) DessinerChevron(g, x, y0 + HE / 2f, ouvert);
                        TextRenderer.DrawText(g, portable ? e.GenPortable : e.Gen, FNom, new Rectangle(x + S(16), y0, wc - S(126), HE), e.CePc ? Theme.Texte : Theme.Texte2, fl);
                        TextRenderer.DrawText(g, e.Besoin, FEqv, new Rectangle(x, y0, wc, HE), Theme.Texte, fl | TextFormatFlags.Right);
                    }
                    y0 += HE;
                    if (!ouvert || mods.Count == 0) continue;
                    foreach (var m in mods)
                    {
                        if (g != null) DessinerModele(g, m, x + S(16), y0, wc - S(16));
                        y0 += HM;
                    }
                    y0 += S(6);
                }
                return y0;
            };
            int fin;
            if (DeuxCol)
                fin = Math.Max(colonne("c", ColCpu, _sp.EquivCpu, P, y), colonne("g", ColGpu, _sp.EquivGpu, P + wc + gap, y));
            else
            {
                fin = y;
                if (_sp.EquivCpu.Count > 0) fin = colonne("c", ColCpu, _sp.EquivCpu, P, fin);
                if (_sp.EquivCpu.Count > 0 && _sp.EquivGpu.Count > 0) fin += S(10);
                if (_sp.EquivGpu.Count > 0) fin = colonne("g", ColGpu, _sp.EquivGpu, P, fin);
            }
            if (_ouverts.Count > 0)
            {
                fin += S(10);
                int hn = H(NoteModeles, FMod, Tw);
                if (g != null) TextRenderer.DrawText(g, NoteModeles, FMod, new Rectangle(P, fin, Tw, hn), Theme.Texte3, TextFormatFlags.WordBreak);
                fin += hn;
            }
            return fin + S(18);
        }

        // Choix discret « Bureau | Portable » à droite de l'en-tête d'une colonne ; renvoie sa largeur (g null : mesure seulement)
        int DessinerChoix(Graphics g, string cle, bool portable, int xr, int y, int h)
        {
            string[] t = { "Bureau", "Portable" };
            int[] w = t.Select(s => TextRenderer.MeasureText(s, FChoix, new Size(1000, 100), TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width + S(18)).ToArray();
            int total = w[0] + w[1], x = xr - total;
            if (g == null) return total;
            using (var p = Theme.Arrondi(new RectangleF(x + 0.5f, y + 0.5f, total - 1, h - 1), (h - 1) / 2f))
            using (var pen = new Pen(Theme.Bordure)) g.DrawPath(pen, p);
            int xs = x;
            for (int i = 0; i < 2; i++)
            {
                bool actif = (i == 1) == portable; string k = cle + (i == 0 ? ":b" : ":p");
                var rs = new Rectangle(xs, y, w[i], h);
                if (actif)
                    using (var p = Theme.Arrondi(new RectangleF(xs + Sf(2.5f), y + Sf(2.5f), w[i] - Sf(5), h - Sf(5)), (h - Sf(5)) / 2f))
                    using (var b = new SolidBrush(Theme.Survol)) g.FillPath(b, p);
                else _zones.Add(new KeyValuePair<Rectangle, string>(rs, k));
                Color c = actif ? Theme.Texte : _survol == k ? Theme.Texte2 : Theme.Texte3;
                TextRenderer.DrawText(g, t[i], FChoix, rs, c, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
                xs += w[i];
            }
            return total;
        }

        // ▸ fermé, ▾ ouvert
        static void DessinerChevron(Graphics g, float x, float yc, bool ouvert)
        {
            float a = Sf(4);
            PointF[] pts = ouvert
                ? new[] { new PointF(x, yc - a * 0.6f), new PointF(x + 2 * a, yc - a * 0.6f), new PointF(x + a, yc + a * 0.9f) }
                : new[] { new PointF(x + a * 0.4f, yc - a), new PointF(x + a * 0.4f, yc + a), new PointF(x + a * 1.9f, yc) };
            using (var b = new SolidBrush(Theme.Texte3)) g.FillPolygon(b, pts);
        }

        // Un modèle : pastille (vert = suffit), nom, puis « 4,9 GHz · 8 cœurs » à droite, la valeur qui manque en orange
        void DessinerModele(Graphics g, LigneModele m, int x, int y, int w)
        {
            var fl = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
            if (m.CePc) using (var b = new SolidBrush(Theme.Melange(Theme.Surface, Theme.Texte3, 0.12f))) g.FillRectangle(b, x - S(22), y, w + S(28), HM);
            var rc = new RectangleF(x, y + HM / 2f - Sf(7), Sf(14), Sf(14));
            Color pc = m.Ok ? Theme.Vert : Theme.Orange;
            if (m.Ok && m.Partiel1)
            {
                // suffit seulement dans les versions les plus puissantes : moitié verte, moitié orange
                var ri = RectangleF.Inflate(rc, -Sf(3.5f), -Sf(3.5f));
                using (var b = new SolidBrush(Color.FromArgb(46, Theme.Vert))) g.FillPie(b, rc.X, rc.Y, rc.Width, rc.Height, 90, 180);
                using (var b = new SolidBrush(Color.FromArgb(46, Theme.Orange))) g.FillPie(b, rc.X, rc.Y, rc.Width, rc.Height, 270, 180);
                using (var b = new SolidBrush(Theme.Vert)) g.FillPie(b, ri.X, ri.Y, ri.Width, ri.Height, 90, 180);
                using (var b = new SolidBrush(Theme.Orange)) g.FillPie(b, ri.X, ri.Y, ri.Width, ri.Height, 270, 180);
            }
            else
            {
                using (var b = new SolidBrush(Color.FromArgb(46, pc))) g.FillEllipse(b, rc);
                using (var b = new SolidBrush(pc)) g.FillEllipse(b, RectangleF.Inflate(rc, -Sf(4.5f), -Sf(4.5f)));
            }
            Func<string, int> larg = t => TextRenderer.MeasureText(g, t, FMod, new Size(10000, 100), TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;
            int w2 = larg(m.Val2), w1 = larg(m.Val1), ws = larg("·") + S(14), xr = x + w;
            TextRenderer.DrawText(g, m.Val2, FMod, new Rectangle(xr - w2, y, w2 + S(2), HM), m.Ok2 ? Theme.Texte2 : Theme.Orange, fl);
            TextRenderer.DrawText(g, "·", FMod, new Rectangle(xr - w2 - ws, y, ws, HM), Theme.Texte3, fl | TextFormatFlags.HorizontalCenter);
            TextRenderer.DrawText(g, m.Val1, FMod, new Rectangle(xr - w2 - ws - w1, y, w1 + S(2), HM), m.Ok1 ? Theme.Texte2 : Theme.Orange, fl);
            int xn = x + S(22);
            TextRenderer.DrawText(g, m.Nom, m.CePc ? FModB : FMod, new Rectangle(xn, y, Math.Max(0, xr - w2 - ws - w1 - xn - S(8)), HM), m.CePc ? Theme.Texte : Theme.Texte2, fl | TextFormatFlags.EndEllipsis);
        }
    }

    // ------------------------------------------------------------------ pastilles « sans problème » / « non mesuré »
    sealed class Puces : Control
    {
        readonly string _titre;
        readonly List<string> _items;
        readonly Color _couleur;
        readonly bool _coche;
        static readonly Font FT = new Font("Segoe UI", 7.5f, FontStyle.Bold), FP = new Font("Segoe UI", 9f);
        static int HP => S(30); static int Esp => S(8);

        public Puces(string titre, IEnumerable<string> noms, Color point, bool coche = false)
        {
            _titre = titre; _items = noms.ToList(); _couleur = point; _coche = coche;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Fond; Margin = new Padding(0, S(8), 0, S(8));
        }

        IEnumerable<RectangleF> Places(int largeur)
        {
            float x = 0, y = S(24);
            foreach (var it in _items)
            {
                float w = TextRenderer.MeasureText(it, FP).Width + S(40);
                if (x > 0 && x + w > largeur) { x = 0; y += HP + Esp; }
                yield return new RectangleF(x, y, w, HP);
                x += w + Esp;
            }
        }

        public void Ajuster(int largeur) { Width = largeur; Height = _items.Count == 0 ? 0 : (int)Places(largeur).Last().Bottom + 2; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Theme.Lisse(g); g.Clear(BackColor);
            TextRenderer.DrawText(g, _titre + "  ·  " + _items.Count, FT, new Point(2, 2), Theme.Texte3);
            int i = 0;
            foreach (var r in Places(Width))
            {
                var it = _items[i++];
                using (var p = Theme.Arrondi(new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1), HP / 2f))
                {
                    using (var b = new SolidBrush(Theme.Surface)) g.FillPath(b, p);
                    using (var pen = new Pen(Theme.Bordure)) g.DrawPath(pen, p);
                }
                var rc = new RectangleF(r.X + Sf(10), r.Y + HP / 2f - Sf(8), Sf(16), Sf(16));
                using (var b = new SolidBrush(Color.FromArgb(_coche ? 46 : 255, _couleur))) g.FillEllipse(b, _coche ? rc : RectangleF.Inflate(rc, -Sf(4.5f), -Sf(4.5f)));
                if (_coche)
                    using (var pen = new Pen(Theme.Melange(_couleur, Color.White, 0.2f), Sf(1.8f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                        g.DrawLines(pen, new[] { new PointF(rc.X + Sf(4.5f), rc.Y + Sf(8.3f)), new PointF(rc.X + Sf(7.2f), rc.Y + Sf(11f)), new PointF(rc.X + Sf(11.8f), rc.Y + Sf(5.6f)) });
                TextRenderer.DrawText(g, it, FP, new Rectangle((int)r.X + S(32), (int)r.Y, (int)r.Width - S(34), HP), Theme.Texte2, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
        }
    }

    // ------------------------------------------------------------------ ligne d'état (point coloré + texte)
    sealed class Statut : Control
    {
        Color _c = Theme.Texte3;
        static readonly Font FX = new Font("Segoe UI", 9.25f);
        public Statut()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Fond; Height = S(22);
        }
        public void Definir(string texte, Color c) { Text = texte ?? ""; _c = c; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Theme.Lisse(g); g.Clear(BackColor);
            if (Text.Length == 0) return;
            bool neutre = _c.ToArgb() == Theme.Texte3.ToArgb() || _c.ToArgb() == Theme.Texte2.ToArgb();
            using (var b = new SolidBrush(neutre ? Theme.Texte3 : _c)) g.FillEllipse(b, Sf(3), Height / 2f - Sf(3.5f), Sf(7), Sf(7));
            TextRenderer.DrawText(g, Text, FX, new Rectangle(S(18), 0, Width - S(20), Height), neutre ? Theme.Texte2 : Theme.Melange(_c, Theme.Texte, 0.35f),
                                  TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        }
    }

    // ------------------------------------------------------------------ compteurs pendant la partie
    sealed class Compteurs : Control
    {
        public int Saccades, Lags;
        public double Minutes = -1;
        public string Touche = "F8";
        const double MinutesConseillees = 10;
        static readonly Font FN = new Font("Segoe UI", 24f, FontStyle.Bold), FL = new Font("Segoe UI", 9.25f), FU = new Font("Segoe UI", 12f, FontStyle.Bold);

        public Compteurs()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Fond; Margin = new Padding(0, 0, 0, S(14)); Height = S(116);
        }

        public void Ajuster(int largeur) { Width = largeur; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Theme.Lisse(g); g.Clear(BackColor);
            int esp = S(14);
            float w = (Width - 2 * esp) / 3f;
            string duree = Minutes < 0 ? "—" : Minutes < 1 ? "< 1" : Math.Floor(Minutes).ToString("0");
            var tuiles = new[]
            {
                Tuple.Create(Saccades.ToString(), "", "saccades détectées", Theme.Orange, -1.0),
                Tuple.Create(Lags.ToString(), "", "lags signalés avec " + Touche, Theme.Bleu, -1.0),
                Tuple.Create(duree, Minutes < 0 ? "" : "min", Minutes >= MinutesConseillees ? "de partie : assez pour un verdict fiable" : "de partie sur " + MinutesConseillees + " conseillées", Theme.Vert, Math.Max(0, Math.Min(1, Minutes / MinutesConseillees))),
            };
            for (int i = 0; i < 3; i++)
            {
                var t = tuiles[i];
                var r = new RectangleF(i * (w + esp) + 0.5f, 0.5f, w - 1, Height - 1.5f);
                using (var p = Theme.Arrondi(r, Sf(14)))
                {
                    using (var b = new SolidBrush(Theme.Surface)) g.FillPath(b, p);
                    using (var pen = new Pen(Theme.Bordure)) g.DrawPath(pen, p);
                }
                using (var b = new SolidBrush(t.Item4)) g.FillEllipse(b, r.X + Sf(20), r.Y + Sf(21), Sf(8), Sf(8));
                int x = (int)r.X + S(16), y = (int)r.Y + S(40);
                var tn = TextRenderer.MeasureText(t.Item1, FN);
                TextRenderer.DrawText(g, t.Item1, FN, new Point(x, y), Theme.Texte);
                if (t.Item2.Length > 0) TextRenderer.DrawText(g, t.Item2, FU, new Point(x + tn.Width - S(6), y + tn.Height - S(28)), Theme.Texte2);
                TextRenderer.DrawText(g, t.Item3, FL, new Rectangle(x + S(20), (int)r.Y + S(14), (int)r.Width - S(44), S(22)), Theme.Texte2, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
                if (t.Item5 >= 0)
                {
                    var rp = new RectangleF(r.X + Sf(20), r.Bottom - Sf(18), r.Width - Sf(40), Sf(5));
                    using (var p = Theme.Arrondi(rp, Sf(2.5f))) using (var b = new SolidBrush(Theme.Surface2)) g.FillPath(b, p);
                    if (t.Item5 > 0.01)
                        using (var p = Theme.Arrondi(new RectangleF(rp.X, rp.Y, Math.Max(Sf(5), rp.Width * (float)t.Item5), rp.Height), Sf(2.5f))) using (var b = new SolidBrush(t.Item4)) g.FillPath(b, p);
                }
            }
        }
    }

    // ------------------------------------------------------------------ étape de l'écran d'accueil
    sealed class Etape : Control
    {
        readonly int _num; readonly string _titre, _texte;
        static readonly Font FN = new Font("Segoe UI", 12f, FontStyle.Bold), FT = new Font("Segoe UI", 11.5f, FontStyle.Bold), FX = new Font("Segoe UI", 9.75f);

        public Etape(int num, string titre, string texte)
        {
            _num = num; _titre = titre; _texte = texte;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Fond; Margin = new Padding(0, 0, 0, S(10));
        }

        public void Ajuster(int largeur)
        {
            Width = largeur; int tw = Math.Max(100, largeur - S(92));
            Height = Math.Max(S(76), S(20) + TextRenderer.MeasureText(_titre, FT, new Size(tw, 1000), TextFormatFlags.WordBreak).Height + S(4) + TextRenderer.MeasureText(_texte, FX, new Size(tw, 1000), TextFormatFlags.WordBreak).Height + S(20));
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Theme.Lisse(g); g.Clear(BackColor);
            using (var p = Theme.Arrondi(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Sf(12)))
            {
                using (var b = new SolidBrush(Theme.Surface)) g.FillPath(b, p);
                using (var pen = new Pen(Theme.Bordure)) g.DrawPath(pen, p);
            }
            var rc = new RectangleF(Sf(22), Height / 2f - Sf(18), Sf(36), Sf(36));
            using (var b = new SolidBrush(Color.FromArgb(40, Theme.Vert))) g.FillEllipse(b, rc);
            TextRenderer.DrawText(g, _num.ToString(), FN, Rectangle.Round(rc), Theme.Vert, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            int x = S(76), tw = Math.Max(100, Width - x - S(16));
            int ht = TextRenderer.MeasureText(_titre, FT, new Size(tw, 1000), TextFormatFlags.WordBreak).Height;
            int hx = TextRenderer.MeasureText(_texte, FX, new Size(tw, 1000), TextFormatFlags.WordBreak).Height;
            int y = (Height - ht - S(4) - hx) / 2;
            TextRenderer.DrawText(g, _titre, FT, new Rectangle(x, y, tw, ht), Theme.Texte, TextFormatFlags.WordBreak);
            TextRenderer.DrawText(g, _texte, FX, new Rectangle(x, y + ht + S(4), tw, hx), Theme.Texte2, TextFormatFlags.WordBreak);
        }
    }
}

namespace DetecteurLags
{
    // Zone dessinée librement (double tampon)
    sealed class Peint : System.Windows.Forms.Control
    {
        public System.Action<System.Drawing.Graphics, System.Drawing.Rectangle> Dessin;
        public Peint()
        {
            SetStyle(System.Windows.Forms.ControlStyles.UserPaint | System.Windows.Forms.ControlStyles.AllPaintingInWmPaint |
                     System.Windows.Forms.ControlStyles.OptimizedDoubleBuffer | System.Windows.Forms.ControlStyles.ResizeRedraw, true);
        }
        protected override void OnPaint(System.Windows.Forms.PaintEventArgs e) { e.Graphics.Clear(BackColor); Theme.Lisse(e.Graphics); Dessin?.Invoke(e.Graphics, ClientRectangle); }
    }
}
