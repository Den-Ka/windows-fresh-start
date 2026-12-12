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
        // ───────────────────────────── Checks ─────────────────────────────

        Task<Outcome> Run(Step item, string action) { return Run(item, action, values[item.Id]); }

        Task<Outcome> Run(Step item, string action, string value)
        {
            if (item.Batched)
            {
                if (item.Id == "D09" || item.Id == "U19") return Task.FromResult(DesktopOptions.Configure(item.Id, action == "apply", value));
            }
            return Runner.Run(item, action, value, catalog.Root);
        }

        static bool InProcess(Step item) { return item.Batched && (item.Id == "D09" || item.Id == "U19"); }

        // Options that start as Windows has them now, unless the profile says otherwise.
        static bool FollowsWindows(Step item)
        {
            return item.Choices != null && item.Choices.Length > 1 && item.Batched && item.Stage != Catalog.InstallStage && item.Stage != Catalog.RemoveStage && item.Id != "U16";
        }

        async Task DetectInProcess(Step item, int version)
        {
            string found = null;
            foreach (var choice in item.Choices)
                if ((await Run(item, "check", choice)).Code == Runner.Already) { found = choice; break; }
            Detected(item, found, version);
        }

        // The option Windows has now becomes the shown value. If it could not be told, the step is not ticked
        // (unless the profile ticked it) and is checked as usual with the catalog's value.
        void Detected(Step item, string choice, int version)
        {
            fromWindows.Remove(item.Id);
            if (OptionVersion(item.Id) != version) return; // the user already picked something
            if (choice == null || !item.Choices.Contains(choice))
            {
                var preference = catalog.Profile.For(item.Id);
                if (preference.Selected == null && !preference.Always) selected[item.Id] = false;
                checking.Remove(item.Id);
                RecheckOption(item);
                return;
            }
            values[item.Id] = choice;
            settingCurrent = true;
            try
            {
                ChoiceBox combo;
                ToggleSwitch toggle;
                if (dropdowns.TryGetValue(item.Id, out combo)) combo.SelectedItem = combo.Items.OfType<Choice>().FirstOrDefault(x => x.Id == choice);
                if (toggles.TryGetValue(item.Id, out toggle)) toggle.On = choice == item.Choices[0];
            }
            finally { settingCurrent = false; }
            Accept(item.Id, new Outcome { Code = Runner.Already }, version);
        }

        int OptionVersion(string id)
        {
            int version;
            return optionVersions.TryGetValue(id, out version) ? version : 0;
        }

        void Accept(string id, Outcome outcome, int version)
        {
            checking.Remove(id);
            if (outcome == null || OptionVersion(id) != version) return;
            probes[id] = outcome;
            RefreshRow(id);
        }

        void OnUi(Action action)
        {
            Dispatcher.BeginInvoke(new Action(() => { if (!closed) action(); }));
        }

        async Task CheckAll(IEnumerable<Step> steps)
        {
            var list = steps.Where(s => s.Id != "D12" && s.Id != "D13" && s.Id != "S26").ToList();
            if (list.Count == 0) return;
            checksInFlight++;
            foreach (var item in list) checking.Add(item.Id);
            checkTotal = checking.Count;
            RefreshRows();
            UpdateFooter();
            var versions = list.ToDictionary(s => s.Id, s => OptionVersion(s.Id));
            var tasks = new List<Task>();
            foreach (var item in list.Where(InProcess))
            {
                if (fromWindows.Contains(item.Id)) await DetectInProcess(item, versions[item.Id]);
                else Accept(item.Id, await Run(item, "check"), versions[item.Id]);
            }
            // Options shown as Windows has them now: one run tries every option and reports the one already in effect.
            foreach (var file in list.Where(s => s.Batched && !InProcess(s) && fromWindows.Contains(s.Id)).GroupBy(s => s.File, StringComparer.OrdinalIgnoreCase))
            {
                var detect = file.ToArray();
                var requests = detect.ToDictionary(s => s.Id, s => String.Join("\n", s.Choices));
                tasks.Add(Runner.Check(file.Key, requests, catalog.Root, "current").ContinueWith(task => {
                    OnUi(() => {
                        foreach (var item in detect)
                        {
                            Outcome found;
                            task.Result.TryGetValue(item.Id, out found);
                            Detected(item, found != null && found.Code == Runner.Ready ? found.Output : null, versions[item.Id]);
                        }
                        UpdateFooter();
                    });
                }));
            }
            foreach (var file in list.Where(s => s.Batched && !InProcess(s) && !fromWindows.Contains(s.Id)).GroupBy(s => s.File, StringComparer.OrdinalIgnoreCase))
            {
                var chunks = new[] {
                    file.Where(s => SlowChecks.Contains(s.Id)),
                    file.Where(s => !SlowChecks.Contains(s.Id) && (s.Stage == Catalog.InstallStage || s.Stage == Catalog.RemoveStage)),
                    file.Where(s => !SlowChecks.Contains(s.Id) && s.Stage != Catalog.InstallStage && s.Stage != Catalog.RemoveStage)
                };
                foreach (var chunk in chunks.Select(c => c.ToArray()).Where(c => c.Length != 0))
                {
                    var requests = chunk.ToDictionary(s => s.Id, s => values[s.Id] ?? "");
                    string path = chunk[0].File;
                    tasks.Add(Runner.Check(path, requests, catalog.Root).ContinueWith(task => {
                        OnUi(() => {
                            foreach (var entry in task.Result)
                                if (versions.ContainsKey(entry.Key)) Accept(entry.Key, entry.Value, versions[entry.Key]);
                            UpdateFooter();
                        });
                    }));
                }
            }
            using (var slots = new SemaphoreSlim(3))
            {
                foreach (var item in list.Where(s => !s.Batched))
                {
                    var step = item;
                    await slots.WaitAsync();
                    tasks.Add(Run(step, "check").ContinueWith(task => {
                        slots.Release();
                        OnUi(() => { Accept(step.Id, task.Result, versions[step.Id]); UpdateFooter(); });
                    }));
                }
                try { await Task.WhenAll(tasks); } catch (Exception error) { Write("CHECK", error.Message); }
            }
            await Task.Yield();
            checksInFlight--;
            foreach (var item in list) checking.Remove(item.Id);
            if (closed) return;
            RefreshRows();
            UpdateFooter();
            if (checksInFlight == 0 && !running && results.Count == 0)
            {
                int pending = catalog.Steps.Count(Pending);
                status.Text = pending == 0 ? L.T("Всё отмеченное уже сделано.", "Everything ticked is already done.") : L.T("Готово к применению: ", "Ready to apply: ") + pending + " " + Plural(pending, L.T("действие", "action"), L.T("действия", "actions"), L.T("действий", "actions")) +
                    L.T(". Проверьте отметки на страницах слева и нажмите «Применить».", ". Check the ticks on the pages on the left and press “Apply”.");
            }
        }

        void OptionChanged(Step item)
        {
            Changed();
            RecheckOption(item);
        }

        async void RecheckOption(Step item)
        {
            if (preview || halted || running) { if (preview) { probes.Remove(item.Id); RefreshRow(item.Id); } return; }
            int version = optionVersions[item.Id] = OptionVersion(item.Id) + 1;
            string value = values[item.Id];
            probes.Remove(item.Id);
            checking.Add(item.Id);
            RefreshRow(item.Id);
            rechecksInFlight++;
            UpdateFooter();
            try
            {
                await Task.Delay(350);
                if (closed || OptionVersion(item.Id) != version) return;
                var result = await Run(item, "check", value);
                if (closed || OptionVersion(item.Id) != version) return;
                Accept(item.Id, result, version);
            }
            finally
            {
                rechecksInFlight--;
                if (!closed) UpdateFooter();
            }
        }

        async void LoadLanguages(Step item)
        {
            var result = await Run(item, "options");
            if (closed || result == null || result.Code != Runner.Ready) return;
            try
            {
                var parsed = catalog.Json.Deserialize<Choice[]>(result.Output);
                if (parsed == null || parsed.Length == 0) return;
                languageChoices.Clear();
                languageChoices.AddRange(parsed);
                ChoiceBox combo;
                if (dropdowns.TryGetValue(item.Id, out combo)) FillLanguage(item, combo);
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
        }

        async void LoadKeyboard(Step item)
        {
            var result = await Run(item, "options");
            if (closed || result == null || result.Code != Runner.Ready) return;
            try
            {
                var parsed = catalog.Json.Deserialize<Choice[]>(result.Output);
                if (parsed == null || parsed.Length == 0) return;
                keyboardChoices.Clear();
                keyboardChoices.AddRange(parsed);
                ChoiceBox combo;
                if (dropdowns.TryGetValue(item.Id, out combo)) FillKeyboard(item, combo);
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
        }

        async void LoadCurrentWallpaper(Step item)
        {
            var result = await Run(item, "inspect");
            if (closed || result == null) return;
            currentLockScreen = result.Code == Runner.Ready ? result.Output : null;
            string path = currentLockScreen;
            var thumbnail = await Task.Run(() => ReadThumbnail(path));
            if (!closed && currentWallpaperTile != null) currentWallpaperTile.SetPreview(thumbnail);
        }

    }
}
