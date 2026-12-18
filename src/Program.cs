using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace DetecteurLags
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            bool apresMaj = args.Any(a => a == MiseAJour.ArgApresMaj);
            System.Globalization.CultureInfo.DefaultThreadCurrentCulture = Outils.Fr;
            Thread.CurrentThread.CurrentCulture = Outils.Fr;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => Erreur(e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, e) => { try { Outils.ArreterTraces(); } catch { } Erreur(e.ExceptionObject as Exception); };   // erreur fatale : le logiciel va se fermer
            using (var m = new Mutex(true, "DetecteurLags_instance_unique", out bool nouveau))
            {
                // Relancé par une mise à jour : attendre que l'ancienne version ait fini de se fermer
                if (!nouveau && apresMaj)
                {
                    try { nouveau = m.WaitOne(20000); } catch (AbandonedMutexException) { nouveau = true; }
                }
                if (!nouveau) { MessageBox.Show("Pourquoi ça lag est déjà ouvert.", "Pourquoi ça lag"); return; }
                Outils.ArreterTraces();   // restes d'une session arrêtée de force
                AppDomain.CurrentDomain.ProcessExit += (s, e) => Outils.ArreterTraces();
                MiseAJour.Nettoyer();
                Application.Run(new MainForm(apresMaj));
                Outils.ArreterTraces();
            }
            MiseAJour.Relancer();   // après une mise à jour, une fois l'instance unique libérée
        }

        static void Erreur(Exception ex)
        {
            try { File.AppendAllText(Path.Combine(Outils.DossierDonnees, "erreurs.log"), DateTime.Now + "  " + ex + Environment.NewLine); } catch { }
            MessageBox.Show("Erreur inattendue (détail dans erreurs.log) :\r\n" + ex?.Message, "Pourquoi ça lag", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
