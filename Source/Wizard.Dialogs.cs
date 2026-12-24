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
    sealed partial class Wizard
    {
        // ───────────────────────────── Dialogs ─────────────────────────────

        // Heading, lead text, a stretching content row, a notes row and the button bar (buttons are added right to left).
        static StackPanel DialogLayout(Dialog dialog, string heading, string lead, out Grid layout)
        {
            layout = new Grid { Margin = new Thickness(28, 22, 28, 18) };
            foreach (var height in new[] { GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto })
                layout.RowDefinitions.Add(new RowDefinition { Height = height });
            layout.Children.Add(new TextBlock { Text = heading, FontSize = Styles.DialogTitle, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            var leadText = new TextBlock { Text = lead, Foreground = WindowsTheme.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 14) };
            Place(leadText, 1, 0);
            layout.Children.Add(leadText);
            var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            Place(bar, 4, 0);
            layout.Children.Add(bar);
            dialog.Root.Children.Add(layout);
            return bar;
        }

        static void AddButton(StackPanel bar, ActionButton button) { bar.Children.Insert(0, button); }

        void Message(string heading, string text)
        {
            var dialog = new Dialog(this, heading, 520, 240);
            Grid layout;
            var bar = DialogLayout(dialog, heading, text, out layout);
            var close = dialog.Button(L.T("Понятно", "Got it"), "ok", true);
            close.IsDefault = close.IsCancel = true;
            AddButton(bar, close);
            dialog.ShowDialog();
        }

        // Themed replacement for a Yes / No (/ Cancel) message box: "yes", "no", or null when the window is closed.
        string Ask(string heading, string text, string yes, string no, bool yesIsDefault)
        {
            var dialog = new Dialog(this, heading, 520, 230);
            Grid layout;
            var bar = DialogLayout(dialog, heading, text, out layout);
            var accept = dialog.Button(yes, "yes", yesIsDefault);
            accept.MinWidth = 120;
            accept.MinHeight = 36;
            var decline = dialog.Button(no, "no", !yesIsDefault);
            decline.Margin = new Thickness(0, 0, 8, 0);
            (yesIsDefault ? accept : decline).IsDefault = true;
            AddButton(bar, accept);
            AddButton(bar, decline);
            dialog.ShowDialog();
            return dialog.Result;
        }

        // Asks for the account password for automatic sign-in and sets it up; a wrong password can be typed again right here.
        bool PromptAutoSignIn()
        {
            var account = AutoSignIn.Account();
            bool microsoft = account[1] == "MicrosoftAccount";
            string heading = L.T("Вход без PIN-кода", "Sign in without a PIN");
            string lead = microsoft
                ? L.T("Введите пароль от учётной записи Microsoft ", "Type the password of the Microsoft account ") + account[0] +
                  L.T(", тот, что для account.microsoft.com. Не PIN-код. Windows сначала проверит пароль, а потом сохранит его в своё защищённое хранилище; мастер его не запоминает.",
                      ", the one for account.microsoft.com. Not the PIN. Windows checks the password first and then keeps it in its protected store; the app does not keep it.")
                : L.T("Введите пароль учётной записи ", "Type the password of the account ") + account[0] +
                  L.T(". Не PIN-код. Windows сначала проверит пароль, а потом сохранит его в своё защищённое хранилище; мастер его не запоминает.",
                      ". Not the PIN. Windows checks the password first and then keeps it in its protected store; the app does not keep it.");
            var dialog = new Dialog(this, heading, 520, 270);
            Grid layout;
            var bar = DialogLayout(dialog, heading, lead, out layout);
            var content = new StackPanel();
            var box = new PasswordBox { Height = 34, Padding = new Thickness(8, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center };
            Ui.Name(box, L.T("Пароль", "Password"));
            var error = new TextBlock { Foreground = WindowsTheme.Danger, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
            content.Children.Add(box);
            content.Children.Add(error);
            Place(content, 2, 0);
            layout.Children.Add(content);
            var accept = new ActionButton { Text = L.T("Сохранить", "Save"), Primary = true, MinWidth = 120, MinHeight = 36, IsDefault = true };
            var cancel = dialog.Button(L.T("Отмена", "Cancel"), "cancel", false);
            cancel.Margin = new Thickness(0, 0, 8, 0);
            cancel.IsCancel = true;
            accept.Click += (s, e) => {
                string problem = box.SecurePassword.Length == 0 ? L.T("Введите пароль.", "Type the password.") : AutoSignIn.Apply(box.Password);
                if (problem == null) { dialog.Result = "ok"; dialog.Close(); return; }
                error.Text = problem;
                error.Visibility = Visibility.Visible;
                box.Clear();
                box.Focus();
            };
            AddButton(bar, accept);
            AddButton(bar, cancel);
            dialog.ContentRendered += (s, e) => box.Focus();
            dialog.ShowDialog();
            return dialog.Result == "ok";
        }

        // Stays open while the user picks the default browser in Windows Settings, and closes by itself once Edge is no longer it.
        // Returns false when the user skipped the choice or never made it.
        bool AskDefaultBrowser(AppDefaults target)
        {
            var dialog = BuildBrowserWait(target.Name, () => Open(target.Uri));
            var deadline = DateTime.UtcNow.AddMinutes(10);
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            timer.Tick += (s, e) => { if (!AppDefaults.EdgeIsDefault() || DateTime.UtcNow > deadline) dialog.Close(); };
            dialog.ContentRendered += (s, e) => { Open(target.Uri); timer.Start(); };
            dialog.ShowDialog();
            timer.Stop();
            return !AppDefaults.EdgeIsDefault();
        }

        Dialog BuildBrowserWait(string browser, Action open)
        {
            var dialog = new Dialog(this, L.T("Выберите браузер", "Choose your browser"), 480, 360) { Topmost = true };
            Grid layout;
            var bar = DialogLayout(dialog, L.T("Сделайте ", "Make ") + browser + L.T(" браузером по умолчанию", " your default browser"),
                L.T("Edge можно удалить, только когда ссылки открывает другой браузер. Выбрать его Windows разрешает только вам.\n\n1. В открывшихся «Параметрах» нажмите «По умолчанию» (или «Установить по умолчанию») рядом с ",
                    "Edge can be removed only when another browser opens links, and Windows lets only you choose it.\n\n1. In the Settings window that opened, press “Set default” next to ") + browser +
                L.T(".\n2. Больше ничего нажимать не нужно: мастер заметит выбор и продолжит сам.\n\n«Пропустить» оставит Edge на месте.",
                    ".\n2. Nothing else to press: the app notices the choice and goes on by itself.\n\n“Skip” leaves Edge in place."), out layout);
            var settings = new ActionButton { Text = L.T("↗ Открыть «Параметры»", "↗ Open Settings"), MinHeight = 36 };
            settings.Click += (s, e) => open();
            var skip = dialog.Button(L.T("Пропустить", "Skip"), "skip", false);
            skip.MinHeight = 36;
            skip.Margin = new Thickness(0, 0, 8, 0);
            skip.IsCancel = true;
            AddButton(bar, settings);
            AddButton(bar, skip);
            // In the corner, so that it does not cover the Settings window.
            dialog.WindowStartupLocation = WindowStartupLocation.Manual;
            dialog.Left = SystemParameters.WorkArea.Right - 480 - 40;
            dialog.Top = SystemParameters.WorkArea.Bottom - 360 - 70;
            return dialog;
        }

        // Closes by itself once Edge is gone. Returns "hide", "skip" or null.
        string AskEdge()
        {
            bool removable;
            AppDefaults.EdgeInstalled(out removable);
            const string settings = "ms-settings:appsfeatures";
            var dialog = BuildEdgeWait(removable, () => Open(settings));
            var deadline = DateTime.UtcNow.AddMinutes(10);
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            timer.Tick += (s, e) => { bool any; if (!AppDefaults.EdgeInstalled(out any) || DateTime.UtcNow > deadline) dialog.Close(); };
            dialog.ContentRendered += (s, e) => { if (removable) Open(settings); timer.Start(); };
            dialog.ShowDialog();
            timer.Stop();
            return dialog.Result;
        }

        Dialog BuildEdgeWait(bool removable, Action open)
        {
            var dialog = new Dialog(this, "Microsoft Edge", 500, removable ? 340 : 240) { Topmost = true };
            Grid layout;
            string hide = L.T("«Скрыть» уберёт ярлыки Edge и его строку из списка приложений, но файлы останутся.", "“Hide” removes the Edge shortcuts and its line in the list of apps, but the files stay.");
            var bar = DialogLayout(dialog, removable ? L.T("Удалите Edge в «Параметрах»", "Remove Edge in Settings") : L.T("Windows не даёт удалить Edge", "Windows does not let Edge be removed"),
                (removable ? L.T("Установщик Edge не принял запрос от мастера: он удаляет браузер, когда его просят сами «Параметры» Windows. Поэтому эту кнопку нажимаете вы.\n\n1. В открывшемся списке найдите Microsoft Edge и нажмите «⋯» → «Удалить».\n2. Подтвердите удаление. Мастер заметит это и продолжит сам.\n\nЕсли кнопка не работает или Edge нужно только убрать с глаз: ",
                    "The Edge uninstaller turned the app down: it removes the browser when Windows Settings itself asks. So this button is yours to press.\n\n1. In the list that opened, find Microsoft Edge and press “⋯” → “Uninstall”.\n2. Confirm. The app notices it and goes on by itself.\n\nIf the button does not work, or you only want Edge out of sight: ") :
                    L.T("На этом компьютере кнопка удаления Edge отключена и в «Параметрах». Его можно только скрыть.\n\n", "On this PC the button that removes Edge is turned off in Settings too. It can only be hidden.\n\n")) + hide, out layout);
            var skip = dialog.Button(L.T("Оставить Edge", "Keep Edge"), "skip", false);
            skip.IsCancel = true;
            var conceal = dialog.Button(L.T("Скрыть", "Hide"), "hide", false);
            conceal.Margin = new Thickness(0, 0, 8, 0);
            skip.MinHeight = conceal.MinHeight = 36;
            skip.Margin = new Thickness(0, 0, removable ? 8 : 0, 0);
            if (removable)
            {
                var settings = new ActionButton { Text = L.T("↗ Открыть «Параметры»", "↗ Open Settings"), MinHeight = 36 };
                settings.Click += (s, e) => open();
                AddButton(bar, settings);
            }
            AddButton(bar, skip);
            AddButton(bar, conceal);
            // In the corner, so that it does not cover the Settings window.
            dialog.WindowStartupLocation = WindowStartupLocation.Manual;
            dialog.Left = SystemParameters.WorkArea.Right - 500 - 40;
            dialog.Top = SystemParameters.WorkArea.Bottom - 340 - 70;
            return dialog;
        }

        bool Confirm(List<Step> queue)
        {
            var dialog = BuildConfirm(queue);
            dialog.ShowDialog();
            return dialog.Result == "ok";
        }

        Dialog BuildConfirm(List<Step> queue)
        {
            var dialog = new Dialog(this, L.T("Применить изменения", "Apply changes"), 560, 470);
            Grid layout;
            var bar = DialogLayout(dialog, L.T("Применить ", "Apply ") + queue.Count + " " + Plural(queue.Count, L.T("действие", "action"), L.T("действия", "actions"), L.T("действий", "actions")) + "?",
                L.T("Мастер выполнит всё сам: установит программы, удалит лишнее и изменит настройки. Если Windows разрешает что-то только вручную, это появится в итогах в самом конце.", "The app does everything itself: installs programs, removes clutter and changes settings. Anything Windows allows only by hand will be listed in the summary at the end."),
                out layout);
            // One line per page; a click unfolds the steps that will change there. All start folded.
            var list = new StackPanel();
            foreach (var group in queue.GroupBy(s => s.Stage).OrderBy(g => g.Key))
                list.Children.Add(ConfirmGroup(Stages[group.Key - 1], group.ToList()));
            var scroll = new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
            Place(scroll, 2, 0);
            layout.Children.Add(scroll);
            var notes = new List<string>();
            if (queue.Any(s => s.Stage == Catalog.InstallStage)) notes.Add(L.T("Установка программ займёт от нескольких минут до получаса — зависит от интернета.", "Installing programs takes from a few minutes to half an hour, depending on your internet."));
            if (queue.Any(s => ExplorerSteps.Contains(s.Id))) notes.Add(L.T("В конце Проводник перезапустится: открытые папки закроются.", "At the end File Explorer restarts: open folders will close."));
            if (queue.Any(s => s.Id == "D16")) notes.Add(L.T("Сначала будет создана точка восстановления.", "A restore point is created first."));
            if (notes.Count != 0)
            {
                var note = new TextBlock { Text = String.Join("\n", notes.Select(n => "•  " + n)), Foreground = WindowsTheme.Warning, FontSize = Styles.Small,
                    TextWrapping = TextWrapping.Wrap, MaxWidth = 500, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) };
                Place(note, 3, 0);
                layout.Children.Add(note);
            }
            var start = dialog.Button(L.T("Начать", "Start"), "ok", true);
            start.MinWidth = 120;
            start.MinHeight = 36;
            start.IsDefault = true;
            var cancel = dialog.Button(L.T("Отмена", "Cancel"), null, false);
            cancel.Margin = new Thickness(0, 0, 8, 0);
            cancel.IsCancel = true;
            AddButton(bar, start);
            AddButton(bar, cancel);
            return dialog;
        }

        // A page in the apply dialog: a header that folds and unfolds the list of its steps.
        FrameworkElement ConfirmGroup(string stageName, List<Step> steps)
        {
            var panel = new StackPanel();
            var header = new Border { Background = Brushes.Transparent, Cursor = Cursors.Hand, Focusable = true, CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 5, 6, 5), FocusVisualStyle = null };
            var line = new Grid();
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
            line.ColumnDefinitions.Add(new ColumnDefinition());
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var chevron = new TextBlock { Text = "›", FontSize = 15, Foreground = WindowsTheme.Muted, VerticalAlignment = VerticalAlignment.Center,
                RenderTransformOrigin = new Point(0.3, 0.5), RenderTransform = new RotateTransform(0) };
            var name = new TextBlock { Text = stageName, VerticalAlignment = VerticalAlignment.Center };
            var count = new TextBlock { Text = steps.Count.ToString(), Foreground = WindowsTheme.Muted, VerticalAlignment = VerticalAlignment.Center };
            line.Children.Add(chevron);
            Place(name, 0, 1);
            line.Children.Add(name);
            Place(count, 0, 2);
            line.Children.Add(count);
            header.Child = line;
            Ui.Name(header, stageName + ": " + steps.Count);
            var details = new TextBlock { Foreground = WindowsTheme.Muted, FontSize = Styles.Small, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(26, 0, 6, 8), Visibility = Visibility.Collapsed,
                Text = String.Join("\n", steps.Select(step => "•  " + ConfirmLine(step))) };
            Action toggle = () => {
                bool open = details.Visibility != Visibility.Visible;
                details.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                ((RotateTransform)chevron.RenderTransform).Angle = open ? 90 : 0;
            };
            header.MouseLeftButtonUp += (s, e) => toggle();
            header.KeyDown += (s, e) => { if (e.Key == Key.Enter || e.Key == Key.Space) { toggle(); e.Handled = true; } };
            header.MouseEnter += (s, e) => header.Background = WindowsTheme.NavHover;
            header.MouseLeave += (s, e) => header.Background = Brushes.Transparent;
            panel.Children.Add(header);
            panel.Children.Add(details);
            return panel;
        }

        // "Title → option" for steps with a choice, the program name for installs.
        string ConfirmLine(Step step)
        {
            if (IsInstaller(step))
            {
                string name = InstallerName(step);
                return step.Choices != null ? name + " → " + catalog.ChoiceLabel(values[step.Id]) : name;
            }
            if (step.Choices != null && step.Choices.Contains(values[step.Id])) return step.Title + " → " + catalog.ChoiceLabel(values[step.Id]);
            return step.Title;
        }

        static bool SafeTarget(string target)
        {
            return target == "notepad.exe" || target == "netplwiz" || Regex.IsMatch(target ?? "", @"\Ams-settings:[A-Za-z0-9-]+(\?[A-Za-z0-9=%._-]*)?\z") ||
                Regex.IsMatch(target ?? "", @"\Ahttps://[A-Za-z0-9.-]+(/[^\s""]*)?\z");
        }

        void Open(string target)
        {
            try
            {
                string launch = target == "notepad.exe" || target == "netplwiz" ? Path.Combine(Environment.SystemDirectory, Path.ChangeExtension(target, ".exe")) : target;
                Process.Start(new ProcessStartInfo(launch) { UseShellExecute = true });
            }
            catch (Exception error) { Message(L.T("Не удалось открыть", "Could not open"), error.Message); }
        }

        internal Dialog BuildSummary()
        {
            var dialog = new Dialog(this, L.T("Итоги", "Summary"), 680, 600);
            int done = results.Count(r => r.Kind == ResultKind.Applied);
            int already = results.Count(r => r.Kind == ResultKind.Already);
            var manual = results.Where(r => r.Kind == ResultKind.Manual || r.Kind == ResultKind.Info).ToList();
            var failed = results.Where(r => r.Kind == ResultKind.Error || r.Kind == ResultKind.Blocked).ToList();
            var restarts = results.Where(r => r.Kind == ResultKind.Restart).ToList();
            string heading = manual.Count == 0 && failed.Count == 0 ? L.T("Всё готово", "All done") : manual.Count != 0 ? L.T("Почти готово", "Almost done") : L.T("Готово, но не всё", "Done, but not everything");
            Grid layout;
            var bar = DialogLayout(dialog, heading, L.T("Выполнено: ", "Done: ") + done + L.T(" · уже было настроено: ", " · already set: ") + already +
                (manual.Count != 0 ? L.T(" · осталось сделать вам: ", " · left for you: ") + manual.Count : "") + (failed.Count != 0 ? L.T(" · не выполнено: ", " · not done: ") + failed.Count : "") +
                (restartRequired ? L.T(". Чтобы всё вступило в силу, перезагрузите компьютер.", ". Restart the computer for everything to take effect.") : "."), out layout);
            var list = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
            var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                CanContentScroll = false, Focusable = false, Content = list };
            Place(scroll, 2, 0);
            layout.Children.Add(scroll);
            Action<string, IEnumerable<RunResult>, ChipKind> section = (title, items, kind) => {
                var entries = items.ToList();
                if (entries.Count == 0) return;
                list.Children.Add(new TextBlock { Text = title, FontSize = Styles.Heading, FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(0, list.Children.Count == 0 ? 0 : 16, 0, 8) });
                var card = new CardPanel();
                foreach (var entry in entries)
                {
                    var row = new RowPanel { Padding = new Thickness(14, 10, 12, 10), Separator = card.Count != 0 };
                    row.Grid.ColumnDefinitions.Add(new ColumnDefinition());
                    row.Grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                    text.Children.Add(new TextBlock { Text = entry.Title, TextWrapping = TextWrapping.Wrap,
                        Foreground = kind == ChipKind.Error ? WindowsTheme.Danger : WindowsTheme.Text });
                    if (!String.IsNullOrWhiteSpace(entry.Text))
                        text.Children.Add(new TextBlock { Text = entry.Text, Foreground = WindowsTheme.Muted, FontSize = Styles.Small,
                            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
                    row.Put(text, 0);
                    var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                    if (!String.IsNullOrEmpty(entry.Target) && SafeTarget(entry.Target))
                    {
                        string target = entry.Target;
                        var open = new ActionButton { Text = L.T("↗ Открыть", "↗ Open"), Margin = new Thickness(12, 0, 0, 0) };
                        open.Click += (s, e) => Open(target);
                        buttons.Children.Add(open);
                    }
                    if (entry.Step != null && entry.Step.ManualDone && !IsDone(entry.Step))
                    {
                        var finished = entry;
                        var mark = new ActionButton { Text = L.T("Сделано", "Done"), Margin = new Thickness(8, 0, 0, 0) };
                        mark.Click += (s, e) => {
                            MarkDone(finished.Step, true);
                            if (!IsDone(finished.Step)) return;
                            finished.Kind = ResultKind.Applied;
                            mark.Text = L.T("✓ Отмечено", "✓ Marked");
                            mark.IsEnabled = false;
                        };
                        buttons.Children.Add(mark);
                    }
                    if (entry.CanHide)
                    {
                        var refused = entry;
                        var hide = new ActionButton { Text = L.T("Скрыть", "Hide"), Margin = new Thickness(8, 0, 0, 0) };
                        Ui.Tip(hide, L.T("Убрать ярлыки Edge и его строку из списка приложений. Файлы останутся.", "Remove the Edge shortcuts and its line in the list of apps. The files stay."));
                        hide.Click += async (s, e) => {
                            hide.IsEnabled = false;
                            var outcome = await HideEdge(refused.Step);
                            if (outcome.Code != Runner.Verified) { hide.IsEnabled = true; Message(L.T("Скрыть не удалось", "Could not hide it"), outcome.Message); return; }
                            refused.Kind = ResultKind.Applied;
                            refused.Text = outcome.Output;
                            refused.CanHide = false;
                            hide.Text = L.T("✓ Скрыт", "✓ Hidden");
                            unresolved.Remove(refused.Step.Id);
                            probes[refused.Step.Id] = new Outcome { Code = Runner.Already };
                            RefreshRow(refused.Step.Id);
                            UpdateFooter();
                        };
                        buttons.Children.Add(hide);
                    }
                    if (buttons.Children.Count != 0) row.Put(buttons, 1);
                    card.Add(row);
                }
                list.Children.Add(card);
            };
            section(L.T("Осталось сделать вам", "Left for you"), manual, ChipKind.Manual);
            section(L.T("Не выполнено", "Not done"), failed, ChipKind.Error);
            section(L.T("После перезагрузки", "After a restart"), restarts, ChipKind.Restart);
            var applied = results.Where(r => r.Kind == ResultKind.Applied).ToList();
            if (applied.Count != 0)
            {
                list.Children.Add(new TextBlock { Text = L.T("Выполнено", "Done"), FontSize = Styles.Heading, FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(0, list.Children.Count == 0 ? 0 : 16, 0, 8) });
                list.Children.Add(new TextBlock { Text = String.Join("\n", applied.Select(r => "✓  " + r.Title)), Foreground = WindowsTheme.Success,
                    TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 0, 0, 0) });
            }
            var close = dialog.Button(L.T("Закрыть", "Close"), null, !restartRequired);
            close.IsCancel = true;
            AddButton(bar, close);
            if (restartRequired && !preview)
            {
                var reboot = new ActionButton { Text = L.T("↻ Перезагрузить", "↻ Restart"), Primary = true, Margin = new Thickness(0, 0, 8, 0) };
                reboot.Click += (s, e) => { dialog.Result = "ok"; dialog.Close(); Reboot(); };
                AddButton(bar, reboot);
            }
            if (logPath != null)
            {
                var journal = new ActionButton { Text = L.T("Журнал", "Log"), Margin = new Thickness(0, 0, 8, 0) };
                journal.Click += (s, e) => { try { Process.Start(new ProcessStartInfo(logPath) { UseShellExecute = true }); } catch (Exception) { } };
                AddButton(bar, journal);
            }
            return dialog;
        }

        void ShowSummary()
        {
            if (results.Count == 0) return;
            BuildSummary().ShowDialog();
        }

        void Reboot()
        {
            if (profileDirty) SaveProfile(true);
            try
            {
                Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), "/r /t 5")
                    { UseShellExecute = false, CreateNoWindow = true });
                allowClose = true;
                Dispatcher.BeginInvoke(new Action(Close));
            }
            catch (Exception error) { Message(L.T("Не удалось перезагрузить Windows", "Could not restart Windows"), error.Message); }
        }

        void ClosingWizard(object sender, CancelEventArgs e)
        {
            if (allowClose) return;
            if (running)
            {
                e.Cancel = true;
                status.Text = L.T("Дождитесь окончания текущего шага или нажмите «Остановить».", "Wait for the current step to finish or press “Stop”.");
                return;
            }
            if (profileDirty && !preview)
            {
                var response = Ask(L.T("Сохранить выбор?", "Save your choices?"), L.T("Отметки и параметры будут выбраны так же при следующем запуске.", "Ticks and options will be the same next time."),
                    L.T("Сохранить", "Save"), L.T("Не сохранять", "Don't save"), true);
                if (response == null || (response == "yes" && !SaveProfile(false))) { e.Cancel = true; return; }
            }
            if (restartRequired && !preview &&
                Ask(L.T("Перезагрузить компьютер?", "Restart the computer?"), L.T("Часть изменений вступит в силу только после перезагрузки.", "Some changes take effect only after a restart."), L.T("Перезагрузить", "Restart"), L.T("Позже", "Later"), false) == "yes")
            {
                try
                {
                    Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), "/r /t 5")
                        { UseShellExecute = false, CreateNoWindow = true });
                }
                catch (Exception error) { Message(L.T("Не удалось перезагрузить Windows", "Could not restart Windows"), error.Message); }
            }
            Write("SESSION", L.T("Мастер закрыт", "App closed"));
        }

    }
}
