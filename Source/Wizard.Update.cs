using System;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace WindowsFreshStart
{
    sealed partial class Wizard
    {
        // ───────────────────────────── Updates from GitHub ─────────────────────────────

        Release update;   // a newer version, once GitHub has told about it
        readonly StackPanel versionPanel = new StackPanel { Margin = new Thickness(16, 10, 12, 0) };

        static string UpdateFolder { get { return Path.Combine(AppFolders.Profile, "Temp", "update"); } }
        static string DeclinedFile { get { return Path.Combine(AppFolders.Profile, "update-declined.txt"); } }

        // The version at the bottom left; with a newer one there is a button under it.
        void ShowVersion()
        {
            versionPanel.Children.Clear();
            versionPanel.Children.Add(new TextBlock { Text = L.T("Версия ", "Version ") + Updater.Current, Foreground = WindowsTheme.Muted, FontSize = Styles.Small });
            if (update == null) return;
            var button = new ActionButton { Text = L.T("↓ Обновить до ", "↓ Update to ") + update.Version, Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch };
            button.Click += (s, e) => { if (!running) OfferUpdate(); };
            versionPanel.Children.Add(button);
        }

        // Asks GitHub once per start. No network or no answer is not the user's problem: it only goes to the log.
        async void LookForUpdate()
        {
            try
            {
                await Task.Run(() => { try { Updater.Clean(UpdateFolder); } catch (Exception) { } });
                var found = await Task.Run(() => Updater.Latest());
                if (closed || found == null) return;
                update = found;
                Write("UPDATE", L.T("Есть новая версия: ", "A newer version is available: ") + found.Version);
                ShowVersion();
                string declined = File.Exists(DeclinedFile) ? File.ReadAllText(DeclinedFile).Trim() : "";
                // Never on top of a run or of another question; the button at the bottom left stays.
                if (declined != found.Version && !running && OwnedWindows.Count == 0) OfferUpdate();
            }
            catch (Exception error) { Write("UPDATE", L.T("Не удалось проверить обновления: ", "Could not check for updates: ") + error.GetBaseException().Message); }
        }

        void OfferUpdate()
        {
            var dialog = BuildUpdateOffer(update);
            dialog.ShowDialog();
            if (dialog.Result == "yes") { InstallUpdate(update); return; }
            try { File.WriteAllText(DeclinedFile, update.Version, new UTF8Encoding(false)); } catch (Exception error) { Write("UPDATE", error.Message); }
        }

        Dialog BuildUpdateOffer(Release release)
        {
            var dialog = new Dialog(this, L.T("Обновление", "Update"), 540, 260);
            Grid layout;
            var bar = DialogLayout(dialog, L.T("Доступна версия ", "Version ") + release.Version + L.T("", " is available"),
                L.T("Сейчас у вас ", "You have ") + Updater.Current + L.T(". Мастер скачает новую версию с GitHub, установит её в эту же папку и откроется снова.\n\nСохранённый выбор, журналы, ваши фоны и добавленные вами программы останутся.",
                    ". The app downloads the new version from GitHub, installs it into this same folder and opens again.\n\nYour saved choices, logs, pictures and the programs you added stay."), out layout);
            var accept = dialog.Button(L.T("Обновить", "Update"), "yes", true);
            accept.IsDefault = true;
            var later = dialog.Button(L.T("Позже", "Later"), "later", false);
            later.IsCancel = true;
            later.Margin = new Thickness(0, 0, 8, 0);
            var news = new ActionButton { Text = L.T("↗ Что нового", "↗ What's new"), Margin = new Thickness(0, 0, 8, 0) };
            news.Click += (s, e) => Open(release.Page);
            foreach (var button in new[] { accept, later, news }) button.MinHeight = 36;
            AddButton(bar, accept);
            AddButton(bar, later);
            AddButton(bar, news);
            return dialog;
        }

        void InstallUpdate(Release release)
        {
            bool cancelled = false, replacing = false, finished = false;
            var dialog = new Dialog(this, L.T("Обновление", "Update"), 480, 220);
            Grid layout;
            var bar = DialogLayout(dialog, L.T("Обновляем до ", "Updating to ") + release.Version, "", out layout);
            var text = (TextBlock)layout.Children[1];
            var line = new ThinProgress { VerticalAlignment = VerticalAlignment.Top };
            Place(line, 2, 0);
            layout.Children.Add(line);
            var cancel = dialog.Button(L.T("Отмена", "Cancel"), "cancel", false);
            cancel.IsCancel = true;
            cancel.MinHeight = 36;
            AddButton(bar, cancel);
            Action<string, bool> say = (message, busy) => { text.Text = message; line.Set(0, busy); };
            dialog.Closing += (s, e) => { if (replacing) e.Cancel = true; else if (!finished) cancelled = true; };
            dialog.ContentRendered += async (s, e) => {
                try
                {
                    say(L.T("Скачиваем с GitHub…", "Downloading from GitHub…"), false);
                    string package = await Task.Run(() => Updater.Fetch(release, UpdateFolder,
                        part => Dispatcher.BeginInvoke(new Action(() => { if (!finished) line.Set(part, false); })), () => cancelled));
                    if (cancelled) return;
                    say(L.T("Проверяем новую версию…", "Checking the new version…"), true);
                    await Task.Run(() => Updater.Validate(package));
                    while (Checking && !cancelled) await Task.Delay(200);   // the checks of Windows read the files that are about to change
                    if (cancelled) return;
                    replacing = true;
                    cancel.IsEnabled = false;
                    say(L.T("Заменяем файлы…", "Replacing the files…"), true);
                    if (profileDirty) SaveProfile(true);
                    string exe = System.Windows.Forms.Application.ExecutablePath;
                    var merged = await Task.Run(() => {
                        var kept = Updater.KeepEdits(AppFolders.Root, package, Updater.Shipped);
                        Updater.Install(package, AppFolders.Root, exe, Path.Combine(AppFolders.Profile, "Previous version"));
                        return kept;
                    });
                    Write("UPDATE", L.T("Установлена версия ", "Installed version ") + release.Version + (merged.Count == 0 ? "" : L.T("; ваши правки перенесены: ", "; your edits were carried over: ") + String.Join(", ", merged)));
                    using (Process.Start(new ProcessStartInfo(exe, "--expected-user " + WindowsIdentity.GetCurrent().User.Value) { UseShellExecute = false, WorkingDirectory = AppFolders.Root })) { }
                    replacing = false;
                    finished = allowClose = true;
                    dialog.Close();
                    Close();
                }
                catch (Exception error)
                {
                    replacing = false;
                    if (cancelled) return;
                    finished = true;
                    Write("UPDATE", error.ToString());
                    say(L.T("Обновить не удалось, осталась прежняя версия.\n", "The update failed, the previous version stays.\n") + error.GetBaseException().Message, false);
                    line.Visibility = Visibility.Collapsed;
                    cancel.IsEnabled = true;
                    cancel.Text = L.T("Закрыть", "Close");
                    var page = new ActionButton { Text = L.T("↗ Скачать вручную", "↗ Download by hand"), Margin = new Thickness(0, 0, 8, 0), MinHeight = 36 };
                    page.Click += (x, y) => Open(release.Page);
                    AddButton(bar, page);
                }
            };
            dialog.ShowDialog();
        }
    }
}
