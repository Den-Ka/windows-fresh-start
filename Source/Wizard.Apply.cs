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
        // ───────────────────────────── Apply ─────────────────────────────

        static int Phase(Step item)
        {
            if (item.Id == "D16") return 0;
            if (item.Id == "U07" || item.Id == "S22" || item.Id == "S04") return 8;
            if (item.Id == "A42") return 9; // last: it may wait for the user to pick the new browser
            switch (item.Stage)
            {
                case 1: return 1;
                case Catalog.InstallStage: return 2;
                case Catalog.RemoveStage: return 3;
                case 6: return 4;
                case 2: case Catalog.StartStage: return 5;
                default: return 6;
            }
        }

        async Task ApplyAll()
        {
            if (running || preview || halted) return;
            var queue = catalog.Steps.Where(Pending).OrderBy(Phase).ThenBy(s => s.Stage).ThenBy(s => s.Order).ToList();
            if (queue.Count == 0) return;
            if (!Confirm(queue)) return;
            if (profileDirty) SaveProfile(true);

            running = true;
            cancelRequested = false;
            results.Clear();
            browserDefault = null;
            bool explorer = false;
            progress.Visibility = Visibility.Visible;
            progress.Set(0, false);
            UpdateFooter();
            Write("RUN", L.T("Начало: ", "Start: ") + String.Join(", ", queue.Select(s => s.Id)));
            // A restart Windows was already waiting for (an update, say) is not caused by this run: do not ask for it.
            var restart = catalog.Steps.FirstOrDefault(x => x.Id == "S26");
            bool restartBefore = restart != null && (await Run(restart, "check")).Code == Runner.Restart;
            try
            {
                for (int i = 0; i < queue.Count; i++)
                {
                    if (cancelRequested) { Write("RUN", L.T("Остановлено пользователем", "Stopped by the user")); break; }
                    var item = queue[i];
                    runningId = item.Id;
                    status.Text = (i + 1) + L.T(" из ", " of ") + queue.Count + " · " + item.Title;
                    progress.Set(i / (double)queue.Count, false);
                    RefreshRow(item.Id);
                    Follow(item);
                    var result = await Execute(item);
                    results.Add(result);
                    Write(item.Id, L.T("Итог: ", "Result: ") + KindName(result.Kind), result.Text);
                    if (result.Kind == ResultKind.Manual || result.Kind == ResultKind.Blocked || result.Kind == ResultKind.Error) unresolved.Add(item.Id);
                    else unresolved.Remove(item.Id);
                    if (result.Kind == ResultKind.Applied && ExplorerSteps.Contains(item.Id)) explorer = true;
                    runningId = null;
                    RefreshRow(item.Id);
                    UpdateFooter();
                }
                progress.Set(1, true);
                if (explorer)
                {
                    status.Text = L.T("Перезапускаем Проводник, чтобы изменения появились сразу…", "Restarting Explorer so the changes show up right away…");
                    await Task.Run(() => RestartExplorer());
                }
                BroadcastSettings();
                if (restart != null && !restartBefore) restartRequired |= (await Run(restart, "check")).Code == Runner.Restart;
            }
            catch (Exception error)
            {
                Write("RUN", error.ToString());
                results.Add(new RunResult { Title = L.T("Выполнение прервано", "Run interrupted"), Kind = ResultKind.Error, Text = error.Message });
            }
            finally
            {
                running = false;
                runningId = null;
                apply.IsEnabled = true;
            }
            status.Text = L.T("Обновляем состояние…", "Updating status…");
            // Only what this run touched is checked again, plus steps that had nothing to act on: an install or a removal may change that.
            var ran = new HashSet<string>(queue.Select(s => s.Id));
            await CheckAll(catalog.Steps.Where(s => { Outcome probe; return ran.Contains(s.Id) || (s.Stage != Catalog.RemoveStage && probes.TryGetValue(s.Id, out probe) && probe.Code == Runner.NoTarget); }));
            progress.Visibility = Visibility.Collapsed;
            int done = results.Count(r => r.Kind == ResultKind.Applied || r.Kind == ResultKind.Already);
            int manual = results.Count(r => r.Kind == ResultKind.Manual || r.Kind == ResultKind.Info);
            int failed = results.Count(r => r.Kind == ResultKind.Error || r.Kind == ResultKind.Blocked);
            status.Text = (cancelRequested ? L.T("Остановлено. ", "Stopped. ") : "") + L.T("Готово: ", "Done: ") + done + L.T(" · вручную: ", " · manual: ") + manual + L.T(" · не выполнено: ", " · not done: ") + failed +
                (restartRequired ? L.T(" · нужна перезагрузка", " · restart needed") : "");
            UpdateFooter();
            ShowSummary();
        }

        // Shows the page of the running item and scrolls its row to the middle of the view.
        void Follow(Step item)
        {
            bool switched = item.Stage != stage;
            if (switched) ShowStage(item.Stage);
            Row row;
            if (!rows.TryGetValue(item.Id, out row)) return;
            var page = viewport.Content as FrameworkElement;
            if (page == null) return;
            viewport.UpdateLayout();
            if (!row.Panel.IsVisible) return;
            double top = row.Panel.TransformToAncestor(page).Transform(new Point(0, 0)).Y;
            double target = Math.Max(0, Math.Min(viewport.ScrollableHeight, top - (viewport.ViewportHeight - row.Panel.ActualHeight) / 2));
            if (switched) viewport.ScrollToVerticalOffset(target);
            else SmoothScroll(target);
        }

        // A short eased scroll (0.15 s) so the eye can follow to the next row on the same page.
        void SmoothScroll(double target)
        {
            if (scrollTimer != null) scrollTimer.Stop();
            double from = viewport.VerticalOffset;
            if (Math.Abs(target - from) < 1) return;
            var clock = Stopwatch.StartNew();
            scrollTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
            scrollTimer.Tick += (s, e) => {
                double t = Math.Min(1, clock.Elapsed.TotalMilliseconds / 150);
                double eased = 1 - Math.Pow(1 - t, 3);
                viewport.ScrollToVerticalOffset(from + (target - from) * eased);
                if (t >= 1) ((System.Windows.Threading.DispatcherTimer)s).Stop();
            };
            scrollTimer.Start();
        }

        // Edge may only go once another browser handles links. Windows lets only the user pick it, so open that page and wait.
        async Task WaitForDefaultBrowser()
        {
            if (!AppDefaults.EdgeIsDefault()) return;
            AppDefaults target = null;
            try
            {
                bool browserChosen = catalog.Steps.Any(s => s.Id == "I01") && selected["I01"];
                target = (browserChosen ? AppDefaults.Find("I01", values["I01"]) : null) ?? AppDefaults.AnyBrowser();
            }
            catch (Exception error) { Write("A42/DEFAULT", error.Message); }
            if (target == null) return;
            try { Process.Start(new ProcessStartInfo(target.Uri) { UseShellExecute = true }); }
            catch (Exception error) { Write("A42/DEFAULT", error.Message); return; }
            string before = status.Text;
            status.Text = L.T("Сделайте ", "Make ") + target.Name + L.T(" браузером по умолчанию в открывшемся окне. Чтобы пропустить удаление Edge, нажмите «Остановить».", " your default browser in the window that opened. To skip removing Edge, press “Stop”.");
            Write("A42", L.T("Ждём выбор браузера по умолчанию: ", "Waiting for the default browser choice: ") + target.Name);
            var deadline = DateTime.UtcNow.AddMinutes(10);
            while (!cancelRequested && !closed && DateTime.UtcNow < deadline && AppDefaults.EdgeIsDefault())
                await Task.Delay(1000);
            if (!AppDefaults.EdgeIsDefault() && browserDefault != null)
            {
                results.Remove(browserDefault);
                browserDefault = null;
            }
            status.Text = before;
        }

        async Task<RunResult> Execute(Step item)
        {
            var result = new RunResult { Title = item.Title };
            try
            {
                if (item.Id == "D15" && String.Equals(values[item.Id], Environment.MachineName, StringComparison.OrdinalIgnoreCase))
                {
                    result.Kind = ResultKind.Already;
                    return result;
                }
                if (item.Id == "A42" && (await Run(item, "check")).Code == Runner.Blocked) await WaitForDefaultBrowser();
                var check = await Run(item, "check");
                Write(item.Id, L.T("Проверка: ", "Check: ") + CodeName(check.Code), check.Message);
                Outcome final = check;
                if (check.Code == Runner.Ready || check.Code == Runner.Manual)
                {
                    var outcome = await Run(item, "apply");
                    // Automatic sign-in needs the account password: the app asks for it itself instead of sending the user to netplwiz.
                    if (item.Id == "D20" && outcome.Code == Runner.Manual && !preview && PromptAutoSignIn()) outcome = new Outcome { Code = Runner.Ready };
                    Write(item.Id, L.T("Выполнение: ", "Run: ") + CodeName(outcome.Code), outcome.Message);
                    final = outcome;
                    if (outcome.Code == Runner.Ready)
                    {
                        var verify = await Run(item, "check");
                        Write(item.Id, L.T("Проверка после: ", "Check after: ") + CodeName(verify.Code), verify.Message);
                        final = verify.Code == Runner.Ready ? new Outcome { Code = -4,
                            Error = L.T("Действие выполнено, но Windows пока не показывает результат. Возможно, нужна перезагрузка или повторный запуск.", "The action ran, but Windows does not show the result yet. A restart or another run may be needed.") } : verify;
                        if (verify.Code == Runner.Already || verify.Code == Runner.NoTarget)
                        {
                            probes[item.Id] = verify;
                            result.Kind = ResultKind.Applied;
                            await AfterInstall(item);
                            return result;
                        }
                    }
                    else if (outcome.Code == Runner.Verified)
                    {
                        probes[item.Id] = new Outcome { Code = item.Stage == Catalog.RemoveStage ? Runner.NoTarget : Runner.Already };
                        result.Kind = ResultKind.Applied;
                        result.Text = outcome.Output;
                        await AfterInstall(item);
                        return result;
                    }
                }
                probes[item.Id] = final;
                switch (final.Code)
                {
                    case Runner.Already:
                    case Runner.NoTarget:
                        result.Kind = ResultKind.Already;
                        if (final.Code == Runner.Already) await AfterInstall(item);
                        break;
                    case Runner.Manual:
                        result.Kind = ResultKind.Manual;
                        result.Text = String.IsNullOrEmpty(final.Message) ? item.Description : final.Message;
                        result.Target = final.Target;
                        break;
                    case Runner.Blocked:
                        result.Kind = ResultKind.Blocked;
                        result.Text = final.Message;
                        break;
                    case Runner.Restart:
                        restartRequired = true;
                        result.Kind = ResultKind.Restart;
                        result.Text = L.T("Завершится после перезагрузки.", "Finishes after a restart.");
                        break;
                    default:
                        result.Kind = ResultKind.Error;
                        result.Text = String.IsNullOrEmpty(final.Message) ? L.T("Код ", "Code ") + final.Code : final.Message;
                        break;
                }
            }
            catch (Exception error)
            {
                result.Kind = ResultKind.Error;
                result.Text = error.Message;
            }
            return result;
        }

        async Task AfterInstall(Step item)
        {
            if (item.Id == "F10" && disableRdp)
            {
                var rdp = await Run(item, "disable-rdp");
                Write("F10", L.T("Отключение RDP: ", "Turning off RDP: ") + CodeName(rdp.Code), rdp.Message);
                if (rdp.Code == Runner.Verified)
                    results.Add(new RunResult { Title = L.T("Входящий RDP отключён", "Incoming RDP turned off"), Kind = ResultKind.Applied });
                else if (rdp.Code != Runner.Already)
                    results.Add(new RunResult { Title = L.T("Входящий RDP оставлен включённым", "Incoming RDP left on"), Kind = ResultKind.Blocked, Text = rdp.Message });
            }
            if (!item.Batched) return;
            try
            {
                var target = AppDefaults.Find(item.Id, values[item.Id]);
                if (target == null || target.IsCurrent()) return;
                var note = new RunResult {
                    Title = L.T("Сделать ", "Make ") + target.Name + L.T(" приложением по умолчанию", " your default app"), Kind = ResultKind.Manual, Target = target.Uri,
                    Text = L.T("Windows разрешает менять приложения по умолчанию только вручную. Нажмите «Открыть» и выберите «Установить по умолчанию» (", "Windows lets you change default apps only by hand. Press “Open” and choose “Set default” (") +
                        String.Join(", ", target.Associations.Keys) + ")."
                };
                results.Add(note);
                if (item.Id == "I01") browserDefault = note;
            }
            catch (Exception error) { Write(item.Id + "/DEFAULT", error.Message); }
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SendMessageTimeout(IntPtr window, int message, IntPtr wParam, string lParam, int flags, int timeout, out IntPtr result);

        static void BroadcastSettings()
        {
            IntPtr result;
            foreach (var area in new[] { "ImmersiveColorSet", "TraySettings", "Policy" })
                SendMessageTimeout(new IntPtr(0xFFFF), 0x001A, IntPtr.Zero, area, 2, 1000, out result);
        }

        void RestartExplorer()
        {
            try
            {
                int session = Process.GetCurrentProcess().SessionId;
                foreach (var process in Process.GetProcessesByName("explorer"))
                    using (process)
                        if (process.SessionId == session) { try { process.Kill(); process.WaitForExit(3000); } catch (Exception) { } }
                for (int i = 0; i < 30; i++)
                {
                    Thread.Sleep(200);
                    if (Process.GetProcessesByName("explorer").Any(p => p.SessionId == session)) return;
                }
                // Windows normally restarts the shell itself; if not, start it with a normal user token.
                Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "runas.exe"), "/trustlevel:0x20000 explorer.exe")
                    { UseShellExecute = false, CreateNoWindow = true });
            }
            catch (Exception error) { Write("EXPLORER", error.Message); }
        }

    }
}
