using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WindowsFreshStart
{
    enum ResultKind { Applied, Already, Manual, Blocked, Restart, Error, Info }

    sealed class RunResult
    {
        internal string Title;
        internal ResultKind Kind;
        internal string Text;
        internal string Target;
        internal Step Step;      // set for a step the user can mark as done
        internal bool CanHide;   // Edge that could not be removed: the summary offers to hide it
    }

    // A themed dialog window. Result holds the word of the button that closed it (null when closed otherwise).
    sealed partial class Wizard : Window
    {
        internal static string[] Stages { get { return new[] {
            L.T("Подготовка системы", "Prepare the system"), L.T("Внешний вид и привычки", "Look and habits"), L.T("Меню «Пуск»", "Start menu"), L.T("Установка программ", "Install programs"),
            L.T("Удаление лишнего", "Remove clutter"), L.T("Приватность", "Privacy"), L.T("Автозагрузка и фон", "Startup and background")
        }; } }
        static string[] Subtitles { get { return new[] {
            L.T("Точка восстановления, мониторы, язык, имя компьютера, питание и активация.", "Restore point, displays, language, PC name, power and activation."),
            L.T("Проводник, панель задач, экран блокировки и клавиатура.", "File Explorer, taskbar, lock screen and keyboard."),
            L.T("Список приложений, рекомендации, закрепления и папки рядом с кнопкой питания.", "App list, recommendations, pins and folders next to the power button."),
            L.T("Отмеченные программы скачаются из официальных источников и установятся без лишних вопросов.", "Ticked programs are downloaded from their official sources and installed without extra questions."),
            L.T("Предустановленные приложения и компоненты Windows, которые обычно не нужны.", "Preinstalled apps and Windows components most people do not need."),
            L.T("Реклама, диагностика, облачный поиск и уведомления на экране блокировки.", "Ads, diagnostics, cloud search and notifications on the lock screen."),
            L.T("Что запускается вместе с Windows, работа в фоне и автоматическая очистка.", "What starts with Windows, background work and automatic cleanup.")
        }; } }
        // Steps that change Explorer or the taskbar; Explorer is restarted once at the end so they show up at once.
        static readonly HashSet<string> ExplorerSteps = new HashSet<string> {
            "E01", "E02", "E03", "E04", "E05", "E06", "E07", "E10", "E12", "E14", "U01", "U03", "U04", "U05", "U06", "U09", "U10", "U11", "U40", "U12", "U20", "U21", "U22", "E15"
        };
        static readonly HashSet<string> SlowChecks = new HashSet<string> { "F01", "F02", "F03", "F04", "F09", "P16", "D16" };

        sealed class Row
        {
            internal Step Step;
            internal RowPanel Panel;
            internal CheckMark Check;
            internal RowText Text;
            internal StatusChip Chip;
            internal bool Installer;
        }

        sealed class Choice
        {
            public Choice() {}
            public string Id { get; set; }
            public string Name { get; set; }
            public bool English { get; set; }
            public bool Current { get; set; }
            public override string ToString() { return Name; }
        }

        // FolderBrowserDialog is WinForms: it needs the window as an IWin32Window owner.
        sealed class Owner32 : System.Windows.Forms.IWin32Window
        {
            readonly IntPtr handle;
            internal Owner32(IntPtr handle) { this.handle = handle; }
            public IntPtr Handle { get { return handle; } }
        }

        readonly Catalog catalog;
        readonly bool preview;
        readonly Dictionary<string, bool> selected = new Dictionary<string, bool>();
        readonly Dictionary<string, string> values = new Dictionary<string, string>();
        readonly Dictionary<string, Outcome> probes = new Dictionary<string, Outcome>();
        readonly HashSet<string> checking = new HashSet<string>();
        readonly Dictionary<string, Row> rows = new Dictionary<string, Row>();
        readonly Dictionary<int, FrameworkElement> pages = new Dictionary<int, FrameworkElement>();
        readonly Dictionary<string, int> optionVersions = new Dictionary<string, int>();
        readonly Dictionary<string, ChoiceBox> dropdowns = new Dictionary<string, ChoiceBox>();
        readonly Dictionary<string, ToggleSwitch> toggles = new Dictionary<string, ToggleSwitch>();
        readonly Dictionary<string, ActionButton> doneButtons = new Dictionary<string, ActionButton>();
        readonly Dictionary<string, string> windowsNow = new Dictionary<string, string>();   // the option Windows has now, where the checks could tell
        readonly Dictionary<string, bool> pins = new Dictionary<string, bool>();   // programs to pin to Start, by the ID of their install step
        readonly List<CheckMark> pinTicks = new List<CheckMark>();
        readonly DoneMarks marks;
        readonly List<FrameworkElement> settingControls = new List<FrameworkElement>();   // locked while Windows is being checked
        readonly HashSet<string> fromWindows = new HashSet<string>();   // options with no saved value: shown as Windows has them now
        readonly List<Choice> keyboardChoices = new List<Choice>();
        readonly List<Choice> languageChoices = new List<Choice>();
        readonly List<RunResult> results = new List<RunResult>();
        readonly List<NavItem> nav = new List<NavItem>();
        readonly Grid root = new Grid();
        readonly ScrollViewer viewport = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, CanContentScroll = false, Focusable = false };
        readonly Grid header = new Grid { Margin = new Thickness(40, 28, 40, 16) };
        readonly ThinProgress sidebarProgress = new ThinProgress { Margin = new Thickness(16, 8, 12, 0), Visibility = Visibility.Collapsed };   // runs under the note while Windows is checked
        readonly TextBlock pageTitle = new TextBlock { FontSize = Styles.Title, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        readonly TextBlock pageSubtitle = new TextBlock { Foreground = WindowsTheme.Muted, Margin = new Thickness(1, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
        readonly TextBlock status = new TextBlock { Foreground = WindowsTheme.Muted, FontSize = Styles.Status, TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center };
        readonly TextBlock sidebarNote = new TextBlock { Foreground = WindowsTheme.Muted, FontSize = Styles.Small, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(16, 8, 12, 0) };
        readonly ThinProgress progress = new ThinProgress { Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Bottom };
        readonly Border inputShield = new Border { Background = Brushes.Transparent, Visibility = Visibility.Collapsed };
        System.Windows.Threading.DispatcherTimer scrollTimer;
        readonly ActionButton apply = new ActionButton { Primary = true, Margin = new Thickness(8, 0, 0, 0), MinWidth = 170, MinHeight = 36 };
        readonly ActionButton save = new ActionButton { Text = L.T("Сохранить выбор", "Save choices"), Margin = new Thickness(8, 0, 0, 0), Visibility = Visibility.Collapsed };
        readonly ActionButton report = new ActionButton { Text = L.T("Итоги", "Summary"), Margin = new Thickness(8, 0, 0, 0), Visibility = Visibility.Collapsed };
        MonitorEditor monitorEditor;
        WallpaperTile currentWallpaperTile;
        string currentLockScreen;
        bool wallpaperRequested, keyboardRequested, languagesRequested;
        StreamWriter log;
        string logPath;
        string runningId;
        readonly HashSet<string> unresolved = new HashSet<string>(); // ended manual, blocked or failed in a run
        RunResult browserDefault;
        int stage = 1;
        int checksInFlight;
        int rechecksInFlight;   // single rows re-checked after an option change
        bool Checking { get { return checksInFlight > 0 || rechecksInFlight > 0; } }
        bool running, cancelRequested, halted, profileDirty, restartRequired, disableRdp, fillingKeyboard, settingCurrent, allowClose, closed;

        internal Wizard(Catalog catalog, bool preview)
        {
            Ui.EnsureApplication();
            System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(Dispatcher));
            this.catalog = catalog;
            this.preview = preview;
            marks = new DoneMarks(preview ? null : Path.Combine(AppFolders.Profile, "done-by-hand.json"), DoneMarks.ThisWindows());
            WindowsTheme.Read();
            Icon = AppLogo.Source;
            Background = WindowsTheme.Background;
            Ui.Prepare(this);
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            var area = SystemParameters.WorkArea;
            Width = Math.Min(1196, area.Width - 40);
            Height = Math.Min(820, area.Height - 40);
            MinWidth = Math.Min(1080, area.Width);
            MinHeight = Math.Min(640, area.Height);

            foreach (var item in catalog.Steps)
            {
                var preference = catalog.Profile.For(item.Id);
                selected[item.Id] = preference.Always || (preference.Selected ?? item.Default);
                // Until the first check a switch without a catalog value stands on "off": it must not claim what nobody has read yet.
                values[item.Id] = preference.Value ?? item.Value ?? (item.Choices == null ? "" : item.Toggle ? item.Choices.LastOrDefault() ?? "" : item.Choices.FirstOrDefault() ?? "");
                // A saved profile wins. Without one, the option starts as Windows has it now (found by the first check).
                // Steps that were one-way actions before keep their old meaning for profiles that ticked them.
                bool legacy = item.Toggle && item.Value != null && (preference.Selected == true || preference.Always);
                if (preference.Value == null && !legacy && FollowsWindows(item)) fromWindows.Add(item.Id);
                if (item.Id == "F10") disableRdp = preference.DisableRdp ?? false;
                if (item.Id == "U16" && (String.IsNullOrEmpty(preference.Value) || preference.Value == "Картинка Windows")) values[item.Id] = "Текущий фон";
                if (item.Id == "E15")
                {
                    if (String.IsNullOrEmpty(preference.Value)) values[item.Id] = DownloadsFolder();
                    if (preference.Selected == null && !preference.Always) selected[item.Id] = false;
                }
                if (item.Id == "D15")
                {
                    if (String.IsNullOrEmpty(preference.Value)) values[item.Id] = Environment.MachineName;
                    if (preference.Selected == null && !preference.Always) selected[item.Id] = false;
                }
                if (item.Id == "D08" && String.IsNullOrEmpty(values[item.Id])) values[item.Id] = TimeZoneInfo.Local.Id;
                if (item.Id == "I23") values[item.Id] = DisplayHardware.Graphics();
                if (item.Fields != null && item.Fields.Count > 0) values[item.Id] = FieldValues(item, preference);
            }

            ReadPins();
            if (!preview) OpenLog();
            WireLayout();
            TitleBar.Extend(this, root);
            BuildLayout();
            ShowStage(1);
            if (!preview && !halted) ContentRendered += async (s, e) => { LookForUpdate(); await CheckAll(catalog.Steps); };
            Closing += ClosingWizard;
            Closed += (s, e) => { closed = true; if (log != null) log.Dispose(); };
            SourceInitialized += (s, e) => {
                WindowsTheme.Frame(this);
                var source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
                if (source != null) source.AddHook(Hook);
            };
            Activated += (s, e) => RefreshTheme();
            if (Application.Current != null) Application.Current.SessionEnding += (s, e) => allowClose = true;
        }

        // Installers an earlier run could not delete because they were still open. Skipped while another copy of the app may be using one.
        void CleanInstallers()
        {
            try
            {
                string folder = Path.Combine(AppFolders.Profile, "Temp");
                var files = Directory.Exists(folder) ? Directory.GetFiles(folder, "installer-*") : new string[0];
                if (files.Length == 0) return;
                using (var self = Process.GetCurrentProcess())
                    for (int wait = 0; Process.GetProcessesByName(self.ProcessName).Length > 1; wait++)
                    {
                        if (wait == 15) return;
                        Thread.Sleep(100);   // the copy that asked for administrator rights is just closing
                    }
                foreach (string file in files)
                {
                    try { File.Delete(file); Write("CLEANUP", L.T("Удалён старый установщик: ", "Deleted an old installer: ") + Path.GetFileName(file)); }
                    catch (Exception error) { Write("CLEANUP", error.Message); }
                }
            }
            catch (Exception error) { Write("CLEANUP", error.Message); }
        }

        void OpenLog()
        {
            try
            {
                logPath = Path.Combine(AppFolders.Of("Logs"), DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Process.GetCurrentProcess().Id + ".log");
                log = new StreamWriter(new FileStream(logPath, FileMode.CreateNew), new UTF8Encoding(false)) { AutoFlush = true };
                Write("SESSION", L.T("Начало Windows Fresh Start", "Windows Fresh Start started"));
                foreach (var error in catalog.Errors) Write("CATALOG", error);
                CleanInstallers();
                if (!catalog.ProfileValid) throw new InvalidDataException(L.T("Проверьте файл Profile\\force-profile.json.", "Check the file Profile\\force-profile.json."));
            }
            catch (Exception error)
            {
                halted = true;
                status.Text = L.T("Запуск остановлен: ", "Start stopped: ") + error.Message;
            }
        }
    }
}
