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
            if (catalog.Steps.Any(s => s.Id == "I05")) { runningId = "I05"; }
            bool passed = true;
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
                checkTotal = catalog.Steps.Count;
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
            }
            if (passed && review != null)
            {
                results.Add(new RunResult { Title = L.T("Сделать Google Chrome приложением по умолчанию", "Make Google Chrome your default app"), Kind = ResultKind.Manual, Target = "ms-settings:defaultapps",
                    Text = L.T("Windows разрешает менять приложения по умолчанию только вручную. Нажмите «Открыть» и выберите «Установить по умолчанию».", "Windows lets you change default apps only by hand. Press “Open” and choose “Set default”.") });
                results.Add(new RunResult { Title = L.T("Открывать Блокнот без старых вкладок", "Open Notepad without old tabs"), Kind = ResultKind.Manual, Target = "notepad.exe", Text = L.T("В Блокноте → Параметры → «Начать новый сеанс».", "In Notepad → Settings → “Start new session”.") });
                results.Add(new RunResult { Title = L.T("Удалить Microsoft Edge", "Remove Microsoft Edge"), Kind = ResultKind.Blocked, Text = L.T("Сначала назначьте другой браузер по умолчанию.", "Set another default browser first.") });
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
