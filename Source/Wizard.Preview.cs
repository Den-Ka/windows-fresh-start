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
        // ───────────────────────────── Preview self-test ─────────────────────────────

        static T FindChild<T>(DependencyObject parent, Func<T, bool> test) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                var match = child as T;
                if (match != null && test(match)) return match;
                var deeper = FindChild(child, test);
                if (deeper != null) return deeper;
            }
            return null;
        }

        // The newer default-app record must win over the older one. Uses a registry key of its own.
        static bool ProgIdTest()
        {
            string path = @"Software\WindowsFreshStartTest-" + Guid.NewGuid().ToString("N");
            try
            {
                using (var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(path))
                {
                    if (AppDefaults.ReadProgId(key) != null) return false;
                    using (var old = key.CreateSubKey("UserChoice")) old.SetValue("ProgId", "MSEdgeHTM");
                    if (AppDefaults.ReadProgId(key) != "MSEdgeHTM") return false;
                    using (var latest = key.CreateSubKey(@"UserChoiceLatest\ProgId")) latest.SetValue("ProgId", "ChromeHTML");
                    return AppDefaults.ReadProgId(key) == "ChromeHTML";
                }
            }
            finally { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(path, false); }
        }

        // "Done by hand" belongs to one Windows only and survives a restart of the app.
        static bool MarksTest()
        {
            string path = Path.Combine(AppFolders.Of("Temp"), "marks-selftest-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                new DoneMarks(path, "one").Set("D19", true);
                if (!new DoneMarks(path, "one").Has("D19") || new DoneMarks(path, "two").Has("D19")) return false;
                new DoneMarks(path, "one").Set("D19", false);
                return !new DoneMarks(path, "one").Has("D19");
            }
            finally { if (File.Exists(path)) File.Delete(path); }
        }

        // The Edge row follows the browser step at once. Returns what is wrong, or null.
        string EdgeRowProblem()
        {
            if (!selected.ContainsKey("A42") || !selected.ContainsKey("I01")) return null;
            bool edge = selected["A42"], browser = selected["I01"];
            string choice = values["I01"];
            var installed = probes["I01"];
            ShowStage(Catalog.InstallStage);
            ShowStage(Catalog.RemoveStage);
            var row = rows["A42"];
            try
            {
                row.Check.Checked = true;
                rows["I01"].Check.Checked = true;
                RefreshRows();
                if (row.Chip.Kind != ChipKind.Pending || !row.Text.Subtitle.StartsWith(values["I01"], StringComparison.Ordinal)) return "Edge row: installed browser";
                probes.Remove("I01");
                foreach (string name in new[] { "Mozilla Firefox", "Google Chrome" })
                {
                    dropdowns["I01"].SelectedItem = dropdowns["I01"].Items.OfType<Choice>().First(x => x.Id == name);
                    if (row.Chip.Kind != ChipKind.Pending || !row.Text.Subtitle.Contains(name) || Ui.TipOf(row.Chip) != row.Text.Subtitle) return "Edge row: " + name + " to be installed";
                }
                rows["I01"].Check.Checked = false;
                if (row.Chip.Kind != ChipKind.Blocked) return "Edge row: no browser";
                return null;
            }
            finally
            {
                dropdowns["I01"].SelectedItem = dropdowns["I01"].Items.OfType<Choice>().First(x => x.Id == choice);
                rows["I01"].Check.Checked = browser;
                row.Check.Checked = edge;
                probes["I01"] = installed;
                RefreshRows();
            }
        }

        // A switch starts as Windows has it, moving it ticks the step, and a step marked as done stops asking.
        string RowProblem()
        {
            if (!selected.ContainsKey("U30") || !selected.ContainsKey("D19")) return null;
            ShowStage(Catalog.StartStage);
            var toggle = toggles["U30"];
            Accept("U30", new Outcome { Code = Runner.Already }, OptionVersion("U30"));

            Detected(catalog.Steps.First(s => s.Id == "U30"), "Откл", OptionVersion("U30"));
            if (selected["U30"] || toggle.On || rows["U30"].Chip.Kind != ChipKind.Done) return "Switch: state of Windows";
            toggle.On = true;
            if (!selected["U30"]) return "Switch: change";
            rows["U30"].Check.Checked = false;
            Detected(catalog.Steps.First(s => s.Id == "U30"), "Откл", OptionVersion("U30"));
            ShowStage(2);
            var step = rows["D19"].Step;
            var manual = probes["D19"];
            MarkDone(step, true);
            if (rows["D19"].Chip.Kind != ChipKind.Done || Pending(step)) return "Done mark: set";
            MarkDone(step, false);
            probes["D19"] = manual;
            RefreshRow("D19");
            return rows["D19"].Chip.Kind == ChipKind.Manual && Pending(step) ? null : "Done mark: removed";
        }

        // A ticked program that is about to be installed makes the pin step wait for it; without the install nothing is left to do.
        string PinProblem()
        {
            if (!selected.ContainsKey(PinStep) || !pins.ContainsKey("I10") || !pins.ContainsKey("I01")) return null;
            var step = catalog.Steps.First(s => s.Id == PinStep);
            bool steam = selected["I10"], browser = pins["I01"];
            Outcome before;
            probes.TryGetValue("I10", out before);
            try
            {
                ShowStage(Catalog.InstallStage);
                ShowStage(Catalog.StartStage);
                probes["I10"] = new Outcome { Code = Runner.Ready };
                rows["I10"].Check.Checked = true;
                SetPin(rows["I10"].Step, true);
                probes[PinStep] = new Outcome { Code = Runner.NoTarget };
                RefreshRow("I10");
                if (!Pending(step) || rows[PinStep].Chip.Kind != ChipKind.Pending || !(Ui.TipOf(rows[PinStep].Chip) ?? "").Contains("Steam")) return "Pins: after an install";
                rows["I10"].Check.Checked = false;
                if (Pending(step) || rows[PinStep].Chip.Kind != ChipKind.Skip) return "Pins: nothing to do";
                SetPin(rows["I01"].Step, true);
                if (!values[PinStep].Contains("\"I01\":\"" + values["I01"] + "\"") || !SavedPins().Contains("I01=1")) return "Pins: value";
                SetPin(rows["I01"].Step, false);
                return values[PinStep].Contains("I01") || !SavedPins().Contains("I01=0") || pins.ContainsKey("I23") ? "Pins: unticked" : null;
            }
            finally
            {
                rows["I10"].Check.Checked = steam;
                pins["I01"] = browser;
                SyncPins();
                if (before == null) probes.Remove("I10"); else probes["I10"] = before;
                probes[PinStep] = new Outcome { Code = Runner.NoTarget };
                RefreshRows();
            }
        }

        // Turning the list of all apps off takes the other lists of Start with it; a Windows too old to pin has no "Pin" ticks.
        string StartListsProblem()
        {
            if (!toggles.ContainsKey("U22") || StartLists.Any(id => !toggles.ContainsKey(id))) return "Start lists: missing";
            var before = StartLists.Concat(new[] { "U22" }).ToDictionary(id => id, id => new KeyValuePair<bool, string>(selected[id], values[id]));
            Outcome pin;
            probes.TryGetValue(PinStep, out pin);
            try
            {
                foreach (string id in before.Keys)
                {
                    var step = rows[id].Step;
                    ShowOption(step, step.Choices[0]);
                    rows[id].Check.Checked = false;
                }
                toggles["U22"].On = false;
                if (before.Keys.Any(id => !selected[id] || values[id] != rows[id].Step.Choices[1])) return "Start lists: not turned off together";
                toggles["U22"].On = true;
                if (StartLists.Any(id => values[id] != rows[id].Step.Choices[1])) return "Start lists: turned back on";
                probes[PinStep] = new Outcome { Code = Runner.TooOld, Output = "24H2" };
                RefreshRow(PinStep);
                if (pinTicks.Count == 0 || pinTicks.Any(t => t.Visibility == Visibility.Visible) || Pending(rows[PinStep].Step) || Ui.TipOf(rows[PinStep].Chip) != "24H2") return "Old Windows: pins";
                probes.Remove(PinStep);
                RefreshRow(PinStep);
                return pinTicks.Any(t => t.Visibility != Visibility.Visible) ? "Pins: ticks gone" : null;
            }
            finally
            {
                foreach (var pair in before)
                {
                    ShowOption(rows[pair.Key].Step, pair.Value.Value);
                    rows[pair.Key].Check.Checked = pair.Value.Key;
                }
                if (pin != null) probes[PinStep] = pin;
                RefreshRows();
            }
        }

        void SnapshotDialog(Dialog dialog, string review, string name)
        {
            dialog.ShowActivated = false;
            dialog.WindowStartupLocation = WindowStartupLocation.Manual;
            dialog.Left = dialog.Top = -30000;
            dialog.Show();
            dialog.UpdateLayout();
            Ui.DoEvents();
            Snapshot(dialog.Root, review, name);
            dialog.Close();
        }

        internal bool InspectPreview()
        {
            if (!preview) return false;
            string review = Environment.GetEnvironmentVariable("FRESHSTART_PREVIEW_REVIEW");
            string theme = Environment.GetEnvironmentVariable("FRESHSTART_PREVIEW_THEME");
            if (theme == "dark" || theme == "light") WindowsTheme.Lock(theme == "dark");
            ShowInTaskbar = false;
            ShowActivated = false;
            if (review != null)
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = -30000;
                Top = -30000;
            }
            Show();
            Ui.DoEvents();
            // Work awaited from the window (list loads, re-checks) must come back on the window's thread, or WPF throws.
            int uiThread = Thread.CurrentThread.ManagedThreadId;
            int? resumedOn = null;
            Func<Task> probe = async () => { await Task.Run(() => Thread.Sleep(50)); resumedOn = Thread.CurrentThread.ManagedThreadId; };
            probe();
            for (int wait = 0; wait < 100 && resumedOn == null; wait++) { Thread.Sleep(20); Ui.DoEvents(); }
            if (resumedOn != uiThread) { Issue(review, "Awaited work resumed off the window thread"); allowClose = true; Close(); return false; }
            var samples = new Dictionary<string, Outcome> {
                { "I02", new Outcome { Code = Runner.Already } }, { "I01", new Outcome { Code = Runner.Already } },
                { "A04", new Outcome { Code = Runner.NoTarget } }, { "A05", new Outcome { Code = Runner.NoTarget } },
                { "E01", new Outcome { Code = Runner.Already } }, { "E02", new Outcome { Code = Runner.Verified } },
                { "D19", new Outcome { Code = Runner.Manual, Output = L.T("notepad.exe\nВыберите «Начать новый сеанс».", "notepad.exe\nChoose “Start new session”.") } },
                { "A42", new Outcome { Code = Runner.Blocked, Output = L.T("Сначала назначьте другой браузер.", "Set another default browser first.") } },
                { "S22", new Outcome { Code = Runner.NoTarget } }, { "U05", new Outcome { Code = 1, Error = L.T("Пример ошибки.", "Sample error.") } },
                { "D15", new Outcome { Code = Runner.Already } }, { "P01", new Outcome { Code = Runner.Already } }
            };
            foreach (var sample in samples) if (selected.ContainsKey(sample.Key)) probes[sample.Key] = sample.Value;
            bool passed = true;
            if (!ProgIdTest()) passed = Issue(review, "Default app record order");
            else if (!MarksTest()) passed = Issue(review, "Done marks");
            else
            {
                string problem = EdgeRowProblem() ?? RowProblem() ?? PinProblem() ?? StartListsProblem();
                if (problem != null) passed = Issue(review, problem);
            }
            if (passed && selected.ContainsKey("A42")) selected["A42"] = true;
            if (catalog.Steps.Any(s => s.Id == "I05")) { runningId = "I05"; }
            for (int number = 1; number <= Stages.Length && passed; number++)
            {
                ShowStage(number);
                RefreshRows();
                UpdateLayout();
                Ui.DoEvents();
                if (viewport.Content == null || viewport.Content != pages[number] || !nav[number - 1].Selected) passed = Issue(review, "Page " + number + " not shown");
                else if (number == 1 && monitorEditor == null) passed = Issue(review, "Monitor editor missing");
                else if (number == Catalog.InstallStage && rows.Values.Count(r => r.Installer) == 0) passed = Issue(review, "Installer rows missing");
                else if (rows.ContainsKey("I02") && rows["I02"].Chip.Kind != ChipKind.Done) passed = Issue(review, "Installed chip missing");
                else if (rows.ContainsKey("A42") && String.IsNullOrEmpty(Ui.TipOf(rows["A42"].Chip))) passed = Issue(review, "Blocked reason tooltip missing");
                else if (review != null)
                {
                    Snapshot(root, review, "freshstart-" + number);
                    if (rows.ContainsKey("U16") && number == 2 && currentWallpaperTile != null)
                    {
                        currentWallpaperTile.BringIntoView();
                        UpdateLayout();
                        Ui.DoEvents();
                        Snapshot(root, review, "freshstart-gallery");
                        viewport.ScrollToVerticalOffset(0);
                    }
                    foreach (string id in new[] { "U30", "D19", PinStep })
                        if (rows.ContainsKey(id) && rows[id].Step.Stage == number)
                        {
                            rows[id].Panel.BringIntoView(new Rect(0, 0, 10, 400));
                            UpdateLayout();
                            Ui.DoEvents();
                            Snapshot(root, review, "freshstart-" + id);
                            viewport.ScrollToVerticalOffset(0);
                        }
                }
            }
            // The language switch rebuilds the window in place: the page, ticks and chips must survive it.
            if (passed)
            {
                bool english = L.En;
                ShowStage(Catalog.InstallStage);
                RefreshRows();
                int before = selected.Count(x => x.Value);
                SwitchLanguage(!english, false);
                RefreshRows();
                UpdateLayout();
                Ui.DoEvents();
                if (L.En == english || viewport.Content == null || !pages.ContainsKey(stage) || selected.Count(x => x.Value) != before ||
                    pageTitle.Text != Stages[stage - 1] || !rows.ContainsKey("I02") || rows["I02"].Chip.Kind != ChipKind.Done)
                    passed = Issue(review, "Language switch broke the window");
                else if (review != null) Snapshot(root, review, "freshstart-switched");
                SwitchLanguage(english, false);
                UpdateLayout();
                Ui.DoEvents();
            }
            runningId = null;
            if (passed && review != null)
            {
                // While the first check runs, only the ticks stay usable.
                ShowStage(2);
                var pendingChecks = catalog.Steps.Where(s => !probes.ContainsKey(s.Id)).Select(s => s.Id).Skip(40).ToList();
                foreach (var id in pendingChecks) checking.Add(id);
                checksInFlight++;
                RefreshRows();
                UpdateFooter();
                UpdateLayout();
                Ui.DoEvents();
                if (settingControls.Count == 0 || settingControls.Any(c => c.IsEnabled)) passed = Issue(review, "Options not locked during the check");
                else Snapshot(root, review, "freshstart-locked");
                checksInFlight--;
                foreach (var id in pendingChecks) checking.Remove(id);
                RefreshRows();
                UpdateFooter();

                // The apply dialog, with its first page unfolded.
                var queue = catalog.Steps.Where(s => selected[s.Id] && s.Id != "S26").Take(40).ToList();
                var confirm = BuildConfirm(queue);
                confirm.ShowActivated = false;
                confirm.WindowStartupLocation = WindowStartupLocation.Manual;
                confirm.Left = -30000;
                confirm.Top = -30000;
                confirm.Show();
                var first = FindChild<Border>(confirm.Root, b => b.Focusable);
                if (first != null) first.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
                confirm.UpdateLayout();
                Ui.DoEvents();
                Snapshot(confirm.Root, review, "freshstart-confirm");
                confirm.Close();

                var wait = BuildBrowserWait("Google Chrome", () => { });
                wait.ShowActivated = false;
                wait.Left = wait.Top = -30000;
                wait.Show();
                wait.UpdateLayout();
                Ui.DoEvents();
                Snapshot(wait.Root, review, "freshstart-browser");
                wait.Close();
                SnapshotDialog(BuildEdgeWait(true, () => { }), review, "freshstart-edge");
                SnapshotDialog(BuildEdgeWait(false, () => { }), review, "freshstart-edge-hide");
                update = new Release { Version = "9.9.0-beta.10", Page = Updater.ReleasesPage };
                SnapshotDialog(BuildUpdateOffer(update), review, "freshstart-update");
                ShowVersion();
                ShowStage(Catalog.StartStage);
                probes[PinStep] = probes["U07"] = new Outcome { Code = Runner.TooOld, Output = "24H2" };
                RefreshRows();
                UpdateLayout();
                Ui.DoEvents();
                Snapshot(root, review, "freshstart-new");
            }
            if (passed && review != null)
            {
                results.Add(new RunResult { Title = L.T("Сделать Google Chrome приложением по умолчанию", "Make Google Chrome your default app"), Kind = ResultKind.Manual, Target = "ms-settings:defaultapps",
                    Text = L.T("Windows разрешает менять приложения по умолчанию только вручную. Нажмите «Открыть» и выберите «Установить по умолчанию».", "Windows lets you change default apps only by hand. Press “Open” and choose “Set default”.") });
                results.Add(new RunResult { Title = L.T("Открывать Блокнот без старых вкладок", "Open Notepad without old tabs"), Kind = ResultKind.Manual, Target = "notepad.exe", Step = catalog.Steps.FirstOrDefault(s => s.Id == "D19"), Text = L.T("В Блокноте → Параметры → «Начать новый сеанс».", "In Notepad → Settings → “Start new session”.") });
                results.Add(new RunResult { Title = L.T("Удалить Microsoft Edge", "Remove Microsoft Edge"), Kind = ResultKind.Blocked, CanHide = true, Text = L.T("Сначала назначьте другой браузер по умолчанию.", "Set another default browser first.") });
                foreach (var item in catalog.Steps.Take(8)) results.Add(new RunResult { Title = item.Title, Kind = ResultKind.Applied });
                restartRequired = true;
                var summary = BuildSummary();
                summary.ShowActivated = false;
                summary.WindowStartupLocation = WindowStartupLocation.Manual;
                summary.Left = -30000;
                summary.Top = -30000;
                summary.Show();
                summary.UpdateLayout();
                Ui.DoEvents();
                Snapshot(summary.Root, review, "freshstart-summary");
                summary.Close();
            }
            allowClose = true;
            Close();
            return passed && WizardProfile.SelfTest();
        }

        static void Snapshot(FrameworkElement element, string directory, string name)
        {
            double scale = Ui.Scale;
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth * scale), (int)Math.Ceiling(element.ActualHeight * scale),
                96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(element);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var file = File.Create(Path.Combine(directory, name + ".png"))) encoder.Save(file);
        }

        static bool Issue(string review, string issue)
        {
            if (review != null) File.WriteAllText(Path.Combine(review, "review-error.txt"), issue);
            return false;
        }
    }
}
