using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Threading;
using WinForms = System.Windows.Forms;

namespace WindowsFreshStart
{
    static class Program
    {
        const string Caption = "Windows Fresh Start";

        [DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        [STAThread]
        static int Main(string[] args)
        {
            // A WPF program closes without a word on any unhandled error: catch them all, log them and tell the user.
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Crash(e.ExceptionObject as Exception, true);
            TaskScheduler.UnobservedTaskException += (s, e) => { e.SetObserved(); Crash(e.Exception, false, false); };
            try { return Run(args); }
            catch (Exception error)
            {
                Crash(error, true);
                return 1;
            }
        }

        static int Run(string[] args)
        {
            bool preview = args.Contains("--preview");
            int at = Array.IndexOf(args, "--lang");
            L.Load(at >= 0 && at + 1 < args.Length ? args[at + 1] : null);   // --lang ru|en: for preview screenshots
            try { SetProcessDPIAware(); } catch (EntryPointNotFoundException) { }
            WinForms.Application.EnableVisualStyles();
            WinForms.Application.SetCompatibleTextRenderingDefault(false);
            using (var graphics = Graphics.FromHwnd(IntPtr.Zero)) Ui.Scale = Math.Max(1f, graphics.DpiX / 96f);

            if (args.Length == 2 && args[0] == "--write-icon")
            {
                AppLogo.WriteIcon(args[1]);
                return 0;
            }
            if (args.Contains("--validate"))
            {
                var test = new Catalog();
                foreach (var error in test.Errors) Console.Error.WriteLine(error);
                var untranslated = test.Untranslated().ToArray();
                foreach (var gap in untranslated) Console.Error.WriteLine("Untranslated: " + gap);
                string updates = Updater.SelfTest();
                if (updates != null) { Console.Error.WriteLine(updates); return 1; }
                return test.Errors.Count == 0 && untranslated.Length == 0 && test.Steps.Count > 0 && WizardProfile.SelfTest() ? 0 : 1;
            }
            if (args.Contains("--preview-smoke"))
            {
                var test = new Catalog();
                InstallUiHandler();
                return new Wizard(test, true).InspectPreview() ? 0 : 1;
            }

            string problem = PlacementProblem();
            if (problem != null)
            {
                WinForms.MessageBox.Show(problem, Caption, WinForms.MessageBoxButtons.OK, WinForms.MessageBoxIcon.Warning);
                return 1;
            }
            if (!preview)
            {
                int? exit = Elevate(args);
                if (exit != null) return exit.Value;
            }

            // The window is WPF: one native window drawn by the graphics card (WinForms made every control a window of its own).
            InstallUiHandler();
            var app = System.Windows.Application.Current;
            app.ShutdownMode = System.Windows.ShutdownMode.OnMainWindowClose;
            app.Run(new Wizard(new Catalog(), preview));
            return 0;
        }

        // The wizard needs its folders next to it. Started straight from an archive, Windows unpacks only the EXE.
        static string PlacementProblem()
        {
            string root = AppDomain.CurrentDomain.BaseDirectory;
            if (Directory.Exists(Path.Combine(root, "Steps"))) return null;
            string temp = Path.GetTempPath();
            bool unpacked = root.StartsWith(temp, StringComparison.OrdinalIgnoreCase) ||
                root.IndexOf("\\Rar$", StringComparison.OrdinalIgnoreCase) >= 0 || root.IndexOf("\\Temp1_", StringComparison.OrdinalIgnoreCase) >= 0;
            return unpacked ?
                L.T("Похоже, мастер запущен прямо из архива. Распакуйте архив целиком в любую папку (например, на рабочий стол) и запустите «Windows Fresh Start.exe» оттуда.", "It looks like the app was started straight from the archive. Extract the whole archive to any folder (for example, the desktop) and run “Windows Fresh Start.exe” from there.") :
                L.T("Рядом с «Windows Fresh Start.exe» нет папки Steps. Скопируйте папку мастера целиком: вместе с Steps, Assets, Lock Backgrounds и Profile.", "There is no Steps folder next to “Windows Fresh Start.exe”. Copy the whole app folder, together with Steps, Assets, Lock Backgrounds and Profile.");
        }

        // Restarts the wizard as administrator. Returns the exit code when this process should end, null to go on.
        static int? Elevate(string[] args)
        {
            var identity = WindowsIdentity.GetCurrent();
            int expected = Array.IndexOf(args, "--expected-user");
            if (expected >= 0 && (expected + 1 >= args.Length || args[expected + 1] != identity.User.Value))
            {
                WinForms.MessageBox.Show(L.T("Повышение выполнено под другой учётной записью. Изменения не начаты.", "Elevation happened under another account. Nothing was changed."), Caption);
                return 1;
            }
            if (new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) return null;
            if (expected >= 0)
            {
                WinForms.MessageBox.Show(L.T("Не удалось получить права администратора. Изменения не начаты.", "Could not get administrator rights. Nothing was changed."), Caption);
                return 1;
            }
            try
            {
                using (Process.Start(new ProcessStartInfo(WinForms.Application.ExecutablePath, "--expected-user " + identity.User.Value)
                    { UseShellExecute = true, Verb = "runas", WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory })) { }
                return 0;
            }
            catch (System.ComponentModel.Win32Exception error)
            {
                if (error.NativeErrorCode == 1223) return 1; // the user declined the UAC prompt
                WinForms.MessageBox.Show(L.T("Не удалось запустить мастер от имени администратора: ", "Could not start the app as administrator: ") + error.Message, Caption);
                return 1;
            }
        }

        static void InstallUiHandler()
        {
            Ui.EnsureApplication();
            int errors = 0;
            System.Windows.Application.Current.DispatcherUnhandledException += (s, e) => {
                // An error in one click or check should not take the whole wizard down; a storm of them should.
                e.Handled = ++errors <= 5;
                Crash(e.Exception, !e.Handled);
            };
        }

        static bool reporting;

        static void Crash(Exception error, bool fatal, bool show = true)
        {
            if (error == null) return;
            string path = null;
            try
            {
                path = Path.Combine(AppFolders.Of("Logs"), "crash-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".log");
                File.AppendAllText(path, DateTimeOffset.Now.ToString("o") + (fatal ? " FATAL" : " ERROR") + "\r\n" +
                    Environment.OSVersion.VersionString + (Environment.Is64BitProcess ? " x64" : " x86") + ", .NET " + Environment.Version + "\r\n" +
                    error + "\r\n\r\n", new UTF8Encoding(false));
            }
            catch (Exception) { path = null; }
            if (!show || reporting) return;
            reporting = true;
            try
            {
                string text = (fatal ? L.T("Мастер столкнулся с ошибкой и будет закрыт.", "The app ran into an error and will close.") : L.T("Во время работы произошла ошибка. Мастер продолжит работу.", "An error occurred. The app will keep working.")) +
                    "\n\n" + error.GetBaseException().Message + (path == null ? "" : L.T("\n\nПодробности: ", "\n\nDetails: ") + path);
                WinForms.MessageBox.Show(text, Caption, WinForms.MessageBoxButtons.OK,
                    fatal ? WinForms.MessageBoxIcon.Error : WinForms.MessageBoxIcon.Warning);
            }
            catch (Exception) { }
            finally { reporting = false; }
        }
    }
}
