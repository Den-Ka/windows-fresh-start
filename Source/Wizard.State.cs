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
        // ───────────────────────────── State ─────────────────────────────

        void Changed()
        {
            profileDirty = true;
            UpdateFooter();
        }

        static bool Finished(Outcome outcome)
        {
            return outcome.Code == Runner.Already || outcome.Code == Runner.NoTarget || outcome.Code == Runner.Verified || outcome.Code == Runner.Restart ||
                outcome.Code == Runner.TooOld;   // nothing to run until Windows itself is updated
        }

        bool Pending(Step item)
        {
            if (item.Id == "D12" || item.Id == "D13" || item.Id == "S26" || !selected[item.Id]) return false;
            Outcome outcome;
            if (item.Id == PinStep) return (outcome = Shown(PinStep)) == null || !Finished(outcome);
            return !probes.TryGetValue(item.Id, out outcome) || !Finished(outcome);
        }

        // ── Pins in Start: a tick beside every program, carried out by one step after the installs ──

        const string PinStep = "U39";

        bool CanPin(Step item) { return IsInstaller(item) && item.Pin != false && selected.ContainsKey(PinStep); }

        // The profile keeps only the ticks, as "I10=1;I11=0"; programs it does not name follow the catalog.
        void ReadPins()
        {
            var saved = new Dictionary<string, bool>();
            foreach (string part in (catalog.Profile.For(PinStep).Value ?? "").Split(';'))
            {
                var pair = part.Split('=');
                if (pair.Length == 2) saved[pair[0]] = pair[1] == "1";
            }
            foreach (var item in catalog.Steps.Where(CanPin)) pins[item.Id] = saved.ContainsKey(item.Id) ? saved[item.Id] : item.Pin == true;
            SyncPins();
        }

        string SavedPins() { return String.Join(";", pins.Select(x => x.Key + (x.Value ? "=1" : "=0"))); }

        // What the handler gets: { "I10": "", "I01": "Google Chrome" }.
        void SyncPins()
        {
            if (!selected.ContainsKey(PinStep)) return;
            values[PinStep] = catalog.Json.Serialize(catalog.Steps.Where(s => pins.ContainsKey(s.Id) && pins[s.Id])
                .ToDictionary(s => s.Id, s => s.Choices == null ? "" : values[s.Id]));
        }

        void SetPin(Step item, bool pin)
        {
            pins[item.Id] = pin;
            var step = catalog.Steps.First(s => s.Id == PinStep);
            if (pin) selected[PinStep] = true;
            PinsChanged(step);
        }

        void PinsChanged(Step step)
        {
            SyncPins();
            OptionChanged(step);
        }

        // Ticked programs this run is still going to install: they can be pinned only afterwards.
        string[] ComingPins()
        {
            Outcome outcome;
            if (running) return new string[0];
            return catalog.Steps.Where(s => pins.ContainsKey(s.Id) && pins[s.Id] && selected[s.Id] && probes.TryGetValue(s.Id, out outcome) && !Finished(outcome))
                .Select(s => s.Choices == null ? InstallerName(s) : values[s.Id]).ToArray();
        }

        Outcome PinPlan(Outcome outcome)
        {
            if (outcome.Code != Runner.Ready && outcome.Code != Runner.Already && outcome.Code != Runner.NoTarget) return outcome;
            var coming = ComingPins();
            if (coming.Length == 0) return outcome;
            return new Outcome { Code = Runner.Ready, Output = ((outcome.Code == Runner.Ready ? outcome.Output + "\n" : "") +
                L.T("Закрепить после установки: ", "Pin after installing: ") + String.Join(", ", coming) + ".").Trim() };
        }

        bool NeedsAttention(Step item)
        {
            if (!Pending(item)) return false;
            var outcome = Shown(item.Id);
            return unresolved.Contains(item.Id) || outcome != null && outcome.Code != Runner.Ready;
        }

        // The check result as the row shows it. Only Edge differs: its handler sees Windows as it is now, while the row
        // speaks about the coming run, where a ticked browser is installed first and the user is asked to pick it.
        Outcome Shown(string id)
        {
            Outcome outcome, browser;
            if (!probes.TryGetValue(id, out outcome)) return null;
            if (id == PinStep) return PinPlan(outcome);
            if (id != "A42" || outcome.Code != Runner.Blocked || !(preview || AppDefaults.EdgeIsDefault())) return outcome;
            bool ticked = selected.ContainsKey("I01") && selected["I01"];
            bool installed = probes.TryGetValue("I01", out browser) && Finished(browser);
            string present = ticked && installed ? values["I01"] : null;
            if (present == null && !preview)
            {
                var other = AppDefaults.AnyBrowser();
                if (other != null) present = other.Name;
            }
            return EdgePlan(ticked && !installed ? values["I01"] : null, present);
        }

        // Links still open in Edge. "coming" is the browser ticked for installation, "present" another one already here.
        internal static Outcome EdgePlan(string coming, string present)
        {
            if (!String.IsNullOrEmpty(coming)) return new Outcome { Code = Runner.Ready,
                Output = L.T("Edge будет удалён после установки ", "Edge will be removed after installing ") + coming + L.T(". Мастер попросит сделать его браузером по умолчанию.", ". The app will ask you to make it the default browser.") };
            if (!String.IsNullOrEmpty(present)) return new Outcome { Code = Runner.Ready,
                Output = present + L.T(" уже установлен, но ссылки пока открывает Edge. Во время применения мастер попросит выбрать браузер по умолчанию и затем удалит Edge.", " is already installed, but Edge still opens links. While applying, the app asks you to pick the default browser and then removes Edge.") };
            return new Outcome { Code = Runner.Blocked,
                Output = L.T("Другого браузера нет, поэтому Edge удалить нельзя. Отметьте браузер в разделе «Установка программ».", "There is no other browser, so Edge cannot be removed. Tick a browser on the “Install programs” page.") };
        }


        static string Plural(int count, string one, string few, string many)
        {
            if (L.En) return count == 1 ? one : many;   // the English forms are "action" / "actions"
            int mod10 = count % 10, mod100 = count % 100;
            return mod10 == 1 && mod100 != 11 ? one : mod10 >= 2 && mod10 <= 4 && (mod100 < 10 || mod100 >= 20) ? few : many;
        }

        void UpdateNav()
        {
            for (int i = 0; i < nav.Count; i++)
            {
                int number = i + 1;
                var steps = catalog.Steps.Where(s => s.Stage == number && s.Id != "S26" && s.Id != "D12" && s.Id != "D13").ToArray();
                // Items that already ended as manual, blocked or failed are not "to do": they need the user instead.
                int attention = steps.Count(NeedsAttention);
                int pending = steps.Count(Pending) - attention;
                bool busy = steps.Any(s => checking.Contains(s.Id) && !probes.ContainsKey(s.Id));
                string text = busy ? L.T("Проверка…", "Checking…") : pending > 0 ? pending + " " + Plural(pending, L.T("действие", "action"), L.T("действия", "actions"), L.T("действий", "actions")) :
                    attention > 0 ? attention + " " + Plural(attention, L.T("требует", "needs"), L.T("требуют", "need"), L.T("требуют", "need")) + L.T(" внимания", " attention") :
                    steps.Any(s => selected[s.Id]) ? L.T("Всё сделано", "All done") : L.T("Ничего не выбрано", "Nothing selected");
                nav[i].Status(text, !busy && pending == 0 && attention == 0 && steps.Any(s => selected[s.Id]) && !preview,
                    !busy && pending == 0 && attention > 0);
            }
        }

        void UpdateFooter()
        {
            inputShield.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
            // Until the first check is over the options do not show Windows yet: only the ticks on the left stay usable.
            bool locked = checksInFlight > 0;
            foreach (var control in settingControls)
                if (control.IsEnabled == locked) { control.IsEnabled = !locked; control.Opacity = locked ? 0.45 : 1; }
            if ((sidebarProgress.Visibility == Visibility.Visible) != locked)
            {
                sidebarProgress.Visibility = locked ? Visibility.Visible : Visibility.Collapsed;
                sidebarProgress.Set(0, locked);
            }
            int pending = catalog.Steps.Count(Pending);
            if (running)
            {
                apply.Text = L.T("Остановить", "Stop");
                apply.Primary = false;
            }
            else
            {
                // While Windows is being checked the list of pending items is not final yet, so applying waits.
                apply.Text = Checking ? L.T("Проверка пунктов…", "Checking steps…") : pending == 0 ? L.T("Всё применено", "All applied") : L.T("↓ Применить · ", "↓ Apply · ") + pending;
                apply.Primary = true;
                apply.IsEnabled = !preview && !halted && !Checking && pending > 0;
            }
            save.Visibility = profileDirty && !running ? Visibility.Visible : Visibility.Collapsed;
            report.Visibility = results.Count != 0 && !running ? Visibility.Visible : Visibility.Collapsed;
            if (preview) Ui.Tip(apply, L.T("В режиме просмотра изменения не выполняются.", "Nothing changes in preview mode."));
            UpdateNav();
            string note;
            if (halted) note = L.T("Выполнение недоступно — см. строку состояния.", "Running is unavailable — see the status line.");
            else if (Checking) note = L.T("Проверяем текущее состояние Windows…", "Checking how Windows is set up now…");
            else if (preview) note = L.T("Просмотр: Windows не изменяется.", "Preview: Windows is not changed.");
            else note = L.T("Отмеченные пункты выполняются автоматически. Если Windows что-то разрешает только вручную, это будет в итогах.", "Ticked steps run automatically. Anything Windows allows only by hand will be in the summary.");
            sidebarNote.Text = note;
        }

        // Main sentence first, details on their own paragraph: easier to read than one long line.
        static string Lines(string main, string detail)
        {
            return String.IsNullOrEmpty(detail) ? main : main + "\n\n" + detail.Trim();
        }

        // The "Pin" ticks go away where Windows is too old to pin.
        void ShowPinTicks()
        {
            Outcome outcome;
            bool tooOld = probes.TryGetValue(PinStep, out outcome) && outcome.Code == Runner.TooOld;
            foreach (var tick in pinTicks) tick.Visibility = tooOld ? Visibility.Collapsed : Visibility.Visible;
        }

        // Without the list of all apps only the pins are left in Start, so the other lists go off with it. Each stays a switch of its own.
        static readonly string[] StartLists = { "U10", "U11", "U40" };

        void HideStartLists()
        {
            foreach (string id in StartLists)
            {
                ToggleSwitch toggle;
                Outcome outcome;
                if (!toggles.TryGetValue(id, out toggle)) continue;
                if (toggle.On) toggle.On = false;   // ticks the step as well
                else if (!selected[id] && !(probes.TryGetValue(id, out outcome) && Finished(outcome))) rows[id].Check.Checked = true;
            }
        }

        void RefreshRow(string id)
        {
            if (id == PinStep) ShowPinTicks();
            if (id == "I01") RefreshRow("A42");   // what the Edge row promises depends on the browser choice
            Row row;
            if (!rows.TryGetValue(id, out row)) return;
            if (row.Installer) RefreshRow(PinStep);
            if (row.Check.Checked != selected[id]) row.Check.Checked = selected[id];
            ToggleSwitch toggle;
            if (toggles.TryGetValue(id, out toggle))
            {
                toggle.Tag = selected[id] ? "armed" : null;   // blue only when it will be applied

            }
            ActionButton doneButton;
            if (doneButtons.TryGetValue(id, out doneButton)) doneButton.Text = IsDone(row.Step) ? L.T("Снять отметку", "Remove mark") : L.T("Уже сделано", "Already done");
            row.Panel.Active = runningId == id;
            var outcome = Shown(id);
            Outcome raw;
            bool plan = id == "A42" && selected[id] && probes.TryGetValue(id, out raw) && raw != outcome;   // the row speaks about the coming run
            if (id == "A42") row.Text.Subtitle = plan ? outcome.Message : row.Step.Description;
            ChipKind kind = ChipKind.None;
            string text = null, tip = null;
            if (runningId == id)
            {
                kind = ChipKind.Running; text = row.Installer ? L.T("Устанавливается…", "Installing…") : L.T("Выполняется…", "Running…");
                tip = row.Installer ? L.T("Программа скачивается и устанавливается.", "The program is downloading and installing.") : L.T("Пункт выполняется прямо сейчас.", "This step is running right now.");
            }
            else if (outcome == null)
            {
                if (checking.Contains(id)) { kind = ChipKind.Checking; text = L.T("Проверка…", "Checking…"); }
            }
            else
            {
                // Chips that mean "nothing left to do" carry no tooltip; every other one explains itself.
                string reason = outcome.Message;
                switch (outcome.Code)
                {
                    case Runner.Ready:
                        // Will change on «Применить»: says what, no tooltip needed.
                        if (selected[id]) { kind = ChipKind.Pending; text = row.Installer ? L.T("Будет установлено", "Will be installed") : row.Step.Stage == Catalog.RemoveStage ? L.T("Будет удалено", "Will be removed") : L.T("Будет изменено", "Will change"); }
                        if (plan || (selected[id] && (id == PinStep || id == "U07"))) tip = reason;   // names what will change
                        break;
                    case Runner.Already:
                        kind = ChipKind.Done; text = row.Installer ? L.T("Установлено", "Installed") : IsDone(row.Step) ? L.T("Сделано вручную", "Done by hand") :
                            id == "A42" ? L.T("Скрыт", "Hidden") : L.T("Настроено", "Set"); break;
                    case Runner.Verified:
                        kind = ChipKind.Done; text = L.T("Готово", "Done"); break;
                    case Runner.NoTarget:
                        if (row.Step.Stage == Catalog.RemoveStage) { kind = ChipKind.Done; text = L.T("Нет в системе", "Not on this PC"); }
                        else { kind = ChipKind.Skip; text = L.T("Не требуется", "Not needed"); }
                        break;
                    case Runner.Manual:
                        kind = ChipKind.Manual; text = L.T("Настроить вручную", "Set up by hand");
                        tip = Lines(L.T("Windows разрешает изменить это только вручную. После «Применить» в итогах будет кнопка «Открыть».", "Windows allows changing this only by hand. After “Apply”, the summary will have an “Open” button."), reason);
                        break;
                    case Runner.Blocked:
                        kind = ChipKind.Blocked; text = L.T("Недоступно", "Unavailable");
                        tip = String.IsNullOrEmpty(reason) ? L.T("Windows не разрешает это изменение на этом компьютере.", "Windows does not allow this change on this computer.") : reason;
                        break;
                    case Runner.TooOld:
                        kind = ChipKind.Blocked; text = L.T("Нужно обновление", "Update needed"); tip = reason; break;
                    case Runner.Restart:
                        kind = ChipKind.Restart; text = L.T("Перезагрузка", "Restart");
                        tip = L.T("Изменение сделано и заработает после перезагрузки.", "Changed; takes effect after a restart."); break;
                    default:
                        kind = ChipKind.Error; text = L.T("Ошибка", "Error");
                        tip = Lines(String.IsNullOrEmpty(reason) ? L.T("Не удалось ", "Could not ") + (unresolved.Contains(id) ? L.T("выполнить", "run") : L.T("проверить", "check")) + L.T(" пункт (код ", " this step (code ") + outcome.Code + ")." : reason,
                            L.T("Подробности — в журнале, он открывается из итогов.", "Details are in the log, which opens from the summary."));
                        break;
                }
            }
            row.Chip.Show(kind, text);
            Ui.Tip(row.Chip, tip);
            row.Chip.Cursor = String.IsNullOrEmpty(tip) ? Cursors.Arrow : Cursors.Help;
            row.Text.Dim = outcome != null && outcome.Code == Runner.NoTarget && row.Step.Stage != Catalog.RemoveStage;
        }

        void RefreshRows()
        {
            foreach (var id in rows.Keys.ToArray()) RefreshRow(id);
            UpdateFooter();
        }

        bool SaveProfile(bool silent)
        {
            try
            {
                foreach (var item in catalog.Steps.Where(step => step.Id != "D12"))
                {
                    var preference = catalog.Profile.For(item.Id);
                    preference.Selected = selected[item.Id];
                    preference.Always = preference.Always && selected[item.Id];
                    if (item.Input != null || item.Choices != null || item.Id == "S20" || item.Id == "D07" || item.Id == "D08" || item.Id == "D21" || item.Id == "U16")
                        preference.Value = values[item.Id];
                    if (item.Id == PinStep) preference.Value = SavedPins();
                }
                catalog.Save();
                profileDirty = false;
                UpdateFooter();
                if (!silent) status.Text = L.T("Выбор сохранён в профиль.", "Choices saved to the profile.");
                return true;
            }
            catch (Exception error)
            {
                if (!silent) Message(L.T("Не удалось сохранить профиль", "Could not save the profile"), error.Message);
                Write("PROFILE", error.Message);
                return false;
            }
        }

        readonly Dictionary<string, string> loggedDetails = new Dictionary<string, string>();

        void Write(string item, string message)
        {
            int split = (message ?? "").IndexOf('\n');
            if (split < 0) Write(item, message, null);
            else Write(item, message.Substring(0, split).TrimEnd(), message.Substring(split + 1));
        }

        // One record per line: time, item, what happened. A handler's text goes on its own indented lines below,
        // and only once: when the same item reports the same text again, the record says so instead of repeating it.
        void Write(string item, string label, string detail)
        {
            if (log == null) return;
            try
            {
                string body = Runner.Clean(detail ?? "").Trim();
                string previous;
                bool repeat = body.Length != 0 && loggedDetails.TryGetValue(item, out previous) && previous == body;
                if (body.Length != 0) loggedDetails[item] = body;
                var line = new StringBuilder(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + item.PadRight(6) + " " + Runner.Clean(label ?? ""));
                if (repeat) line.Append(L.T(" (текст тот же, что выше)", " (same text as above)"));
                else if (body.Length != 0)
                    foreach (var text in body.Split('\n')) line.Append("\r\n" + new string(' ', 29) + text.TrimEnd());
                log.WriteLine(line.ToString());
            }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
        }

        static string CodeName(int code)
        {
            switch (code)
            {
                case Runner.Ready: return L.T("можно выполнить", "can run");
                case Runner.Already: return L.T("уже так", "already set");
                case Runner.NoTarget: return L.T("не требуется", "not needed");
                case Runner.Manual: return L.T("только вручную", "by hand only");
                case Runner.Verified: return L.T("выполнено", "done");
                case Runner.Blocked: return L.T("недоступно", "unavailable");
                case Runner.TooOld: return L.T("нужно обновление Windows", "needs a newer Windows");
                case Runner.Restart: return L.T("нужна перезагрузка", "restart needed");
                default: return L.T("ошибка, код ", "error, code ") + code;
            }
        }

        static string KindName(ResultKind kind)
        {
            switch (kind)
            {
                case ResultKind.Applied: return L.T("выполнено", "done");
                case ResultKind.Already: return L.T("уже было так", "already was so");
                case ResultKind.Manual: return L.T("нужно сделать вручную", "must be done by hand");
                case ResultKind.Blocked: return L.T("недоступно", "unavailable");
                case ResultKind.Restart: return L.T("нужна перезагрузка", "restart needed");
                case ResultKind.Error: return L.T("ошибка", "error");
                default: return L.T("сведения", "info");
            }
        }

    }
}
