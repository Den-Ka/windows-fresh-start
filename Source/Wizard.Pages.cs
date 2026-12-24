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
        // ───────────────────────────── Layout ─────────────────────────────

        static void Place(UIElement element, int row, int column)
        {
            Grid.SetRow(element, row);
            Grid.SetColumn(element, column);
        }

        // Events of the parts that stay when the layout is rebuilt for another language.
        void WireLayout()
        {
            progress.IsVisibleChanged += (s, e) => status.VerticalAlignment = progress.IsVisible ? VerticalAlignment.Top : VerticalAlignment.Center;
            viewport.SizeChanged += (s, e) => PlacePage();
            viewport.ScrollChanged += (s, e) => { if (e.ViewportWidthChange != 0) PlacePage(); };
            // A wheel notch moves the page by a fixed step, also when the pointer is over a closed drop-down list.
            viewport.PreviewMouseWheel += (s, e) => {
                e.Handled = true;
                viewport.ScrollToVerticalOffset(viewport.VerticalOffset - e.Delta * 100.0 / 120);
            };
            save.Click += (s, e) => SaveProfile(false);
            report.Click += (s, e) => ShowSummary();
            apply.Click += async (s, e) => {
                if (running) { cancelRequested = true; apply.IsEnabled = false; status.Text = L.T("Остановка после текущего шага…", "Stopping after the current step…"); return; }
                await ApplyAll();
            };
        }

        void BuildLayout()
        {
            Title = "Windows Fresh Start" + (preview ? L.T(" — просмотр", " — preview") : "");
            save.Text = L.T("Сохранить выбор", "Save choices");
            report.Text = L.T("Итоги", "Summary");
            Application.Current.Resources["ToggleOn"] = L.T("Вкл.", "On");
            Application.Current.Resources["ToggleOff"] = L.T("Откл.", "Off");
            root.Background = WindowsTheme.Background;
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(276) });
            root.ColumnDefinitions.Add(new ColumnDefinition());
            Content = root;

            var sidebar = new Grid { Background = WindowsTheme.Sidebar };
            var sidebarInner = new Grid { Margin = new Thickness(6, 22, 6, 18) };
            sidebar.Children.Add(sidebarInner);
            foreach (var height in new[] { GridLength.Auto, GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto })
                sidebarInner.RowDefinitions.Add(new RowDefinition { Height = height });
            root.Children.Add(sidebar);

            var brand = new Grid { Margin = new Thickness(14, 0, 8, 22) };
            brand.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            brand.ColumnDefinitions.Add(new ColumnDefinition());
            brand.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            brand.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var logo = new Image { Source = AppLogo.Picture(36), Width = 36, Height = 36, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
            Grid.SetRowSpan(logo, 2);
            brand.Children.Add(logo);
            var name = new TextBlock { Text = "Windows Fresh Start", FontSize = 16.667, FontWeight = FontWeights.SemiBold };
            Place(name, 0, 1);
            brand.Children.Add(name);
            var tagline = new TextBlock { Text = preview ? L.T("Режим просмотра", "Preview mode") : L.T("Настройка после установки", "Set up after installing"), Foreground = WindowsTheme.Muted,
                FontSize = Styles.Small, Margin = new Thickness(1, 1, 0, 0) };
            Place(tagline, 1, 1);
            brand.Children.Add(tagline);
            sidebarInner.Children.Add(brand);

            // Interface language, between the app name and the list of pages.
            var language = new ChoiceBox { Margin = new Thickness(14, 0, 14, 18) };
            Ui.Name(language, "Language · Язык");
            language.Items.Add(new Choice { Id = "ru", Name = "Русский" });
            language.Items.Add(new Choice { Id = "en", Name = "English" });
            language.SelectedIndex = L.En ? 1 : 0;
            language.SelectionChanged += (s, e) => {
                bool english = language.SelectedIndex == 1;
                if (english == L.En) return;
                if (running) { language.SelectedIndex = L.En ? 1 : 0; return; }
                Dispatcher.BeginInvoke(new Action(() => SwitchLanguage(english)));
            };
            Place(language, 1, 0);
            sidebarInner.Children.Add(language);

            var list = new StackPanel();
            for (int i = 0; i < Stages.Length; i++)
            {
                int number = i + 1;
                var item = new NavItem { Number = number, Text = Stages[i] };
                Ui.Name(item, Stages[i]);
                item.Click += (s, e) => { if (!running && stage != number) ShowStage(number); };
                nav.Add(item);
                list.Children.Add(item);
            }
            Place(list, 2, 0);
            sidebarInner.Children.Add(list);
            var footNote = new StackPanel();
            footNote.Children.Add(sidebarNote);
            footNote.Children.Add(sidebarProgress);
            footNote.Children.Add(versionPanel);
            ShowVersion();
            Place(footNote, 4, 0);
            sidebarInner.Children.Add(footNote);

            var main = new Grid();
            main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            main.RowDefinitions.Add(new RowDefinition());
            main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Place(main, 0, 1);
            root.Children.Add(main);

            header.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            header.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            header.Children.Add(pageTitle);
            Place(pageSubtitle, 1, 0);
            header.Children.Add(pageSubtitle);
            main.Children.Add(header);

            Place(viewport, 1, 0);
            main.Children.Add(viewport);
            // While steps run, the page takes no mouse input: no scrolling, no clicks.
            Place(inputShield, 1, 0);
            main.Children.Add(inputShield);

            var footer = new Border { BorderBrush = WindowsTheme.Divider, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(40, 14, 40, 16) };
            var bar = new Grid();
            bar.ColumnDefinitions.Add(new ColumnDefinition());
            for (int i = 0; i < 3; i++) bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            // The status text and its bar fill exactly the buttons' height: text level with their top, bar with their bottom.
            bar.RowDefinitions.Add(new RowDefinition { Height = new GridLength(36) });
            footer.Child = bar;
            bar.Children.Add(status);
            bar.Children.Add(progress);
            Place(save, 0, 1);
            Place(report, 0, 2);
            Place(apply, 0, 3);
            foreach (var button in new[] { save, report, apply }) { button.MinHeight = 36; button.VerticalAlignment = VerticalAlignment.Stretch; }
            bar.Children.Add(save);
            bar.Children.Add(report);
            bar.Children.Add(apply);
            Place(footer, 2, 0);
            main.Children.Add(footer);
            var caption = TitleBar.Buttons(this);
            Place(caption, 0, 1);
            root.Children.Add(caption);
            Ui.Tip(save, L.T("Запомнить отметки и параметры в Profile\\force-profile.json для следующего запуска.", "Remember ticks and options in Profile\\force-profile.json for the next run."));
        }

        // Builds the whole window again in the other language; ticks, options and check results stay.
        void SwitchLanguage(bool english, bool remember = true)
        {
            if (running || english == L.En) return;
            L.Pick(english, remember);
            catalog.Localize();
            if (values.ContainsKey("I23")) values["I23"] = DisplayHardware.Graphics();
            viewport.Content = null;
            foreach (var element in new FrameworkElement[] { status, progress, save, report, apply, sidebarNote, sidebarProgress, versionPanel, inputShield, pageTitle, pageSubtitle, header, viewport })
            {
                var parent = element.Parent as Panel;
                if (parent != null) parent.Children.Remove(element);
            }
            root.Children.Clear();
            root.ColumnDefinitions.Clear();
            header.Children.Clear();
            header.RowDefinitions.Clear();
            rows.Clear(); pages.Clear(); dropdowns.Clear(); toggles.Clear(); doneButtons.Clear(); pinTicks.Clear(); versionPanel.Children.Clear(); nav.Clear(); settingControls.Clear();
            currentWallpaperTile = null;
            wallpaperRequested = keyboardRequested = languagesRequested = false;
            BuildLayout();
            ShowStage(stage);
            Write("SESSION", L.T("Язык интерфейса: русский", "Interface language: English"));
        }

        IntPtr Hook(
IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message == 0x001A || message == 0x031A) Dispatcher.BeginInvoke(new Action(RefreshTheme));
            return IntPtr.Zero;
        }

        void RefreshTheme()
        {
            if (!WindowsTheme.Read()) return;
            WindowsTheme.Frame(this);
            foreach (Window owned in OwnedWindows) WindowsTheme.Frame(owned);
        }

        void PlacePage()
        {
            var page = viewport.Content as FrameworkElement;
            if (page == null) return;
            double available = viewport.ViewportWidth > 0 ? viewport.ViewportWidth : viewport.ActualWidth;
            if (available <= 0) return;
            double width = Math.Max(520, Math.Min(available - 80, 1040));
            double left = Math.Max(40, Math.Floor((available - width) / 2));
            page.Width = width;
            page.HorizontalAlignment = HorizontalAlignment.Left;
            page.Margin = new Thickness(left, 0, 0, 28);
            var margin = header.Margin;
            header.Margin = new Thickness(left, margin.Top, Math.Max(40, available - left - width), margin.Bottom);
        }

        void ShowStage(int number)
        {
            stage = number;
            foreach (var item in nav) item.Selected = item.Number == stage;
            pageTitle.Text = Stages[stage - 1];
            pageSubtitle.Text = Subtitles[stage - 1];
            FrameworkElement page;
            if (!pages.TryGetValue(stage, out page))
            {
                page = BuildPage(stage);
                pages.Add(stage, page);
            }
            viewport.Content = page;
            PlacePage();
            viewport.ScrollToVerticalOffset(0);
            if (!preview && !halted)
            {
                if (rows.ContainsKey("U16") && !wallpaperRequested) { wallpaperRequested = true; LoadCurrentWallpaper(rows["U16"].Step); }
                if (rows.ContainsKey("D07") && !keyboardRequested) { keyboardRequested = true; LoadKeyboard(rows["D07"].Step); }
                if (rows.ContainsKey("D21") && !languagesRequested) { languagesRequested = true; LoadLanguages(rows["D21"].Step); }
            }
            UpdateFooter();
        }

        IEnumerable<Row> Rows(int number) { return rows.Values.Where(r => r.Step.Stage == number); }

        FrameworkElement BuildPage(int number)
        {
            var page = new StackPanel();
            if (number == 1 && catalog.Errors.Count != 0)
            {
                AddHeading(page, L.T("Ошибки каталога", "Catalog errors"));
                var card = new CardPanel();
                foreach (string error in catalog.Errors)
                    card.Add(new TextBlock { Text = error, Foreground = WindowsTheme.Danger, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14, 8, 14, 8) });
                page.Children.Add(card);
            }
            var items = catalog.Steps.Where(s => s.Stage == number && s.Id != "S26").ToArray();
            if (items.Any(s => s.Toggle))
                page.Children.Add(new TextBlock { Foreground = WindowsTheme.Muted, FontSize = Styles.Small, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 0, 0, 10),
                    Text = L.T("Галочка слева — менять ли пункт. Переключатель или список справа — каким он станет. Без галочки Windows остаётся как сейчас.",
                        "The tick on the left: change this step or not. The switch or list on the right: what it becomes. Without a tick, Windows stays as it is now.") });
            foreach (var group in items.GroupBy(x => String.IsNullOrEmpty(x.Group) ? L.T("Настройки", "Settings") : x.Group))
            {
                AddHeading(page, group.Key);
                var card = new CardPanel();
                if (group.Any(s => s.Id == "D12")) AddMonitors(card, group.FirstOrDefault(x => x.Id == "D13"));
                foreach (Step item in group.Where(s => s.Id != "D12" && s.Id != "D13"))
                {
                    if (IsInstaller(item)) AddInstaller(card, item);
                    else AddRow(card, item);
                }
                if (card.Count != 0) page.Children.Add(card);
            }
            return page;
        }

        static void AddHeading(StackPanel page, string text)
        {
            page.Children.Add(new TextBlock { Text = text, FontSize = Styles.Heading, FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(2, page.Children.Count == 0 ? 4 : 22, 0, 8) });
        }

        static bool IsInstaller(Step item) { return item.Stage == Catalog.InstallStage && (item.Icon != null || item.ChoiceIcons != null || item.Id == "I23"); }

        RowPanel NewRow(CardPanel card, Step item, bool icon)
        {
            var row = new RowPanel { Padding = new Thickness(12, 2, 12, 2), Separator = card.Items.Children.OfType<RowPanel>().Any() };
            foreach (var width in new[] { new GridLength(38), new GridLength(icon ? 48 : 0), new GridLength(1, GridUnitType.Star), GridLength.Auto, new GridLength(icon && selected.ContainsKey(PinStep) ? 116 : 0), new GridLength(176) })
                row.Grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
            card.Add(row);

            var check = new CheckMark { Checked = selected[item.Id], HorizontalAlignment = HorizontalAlignment.Left };
            Ui.Name(check, item.Title);
            System.Windows.Automation.AutomationProperties.SetHelpText(check, item.Description ?? "");
            Ui.Tip(check, item.Stage == Catalog.InstallStage && icon ? L.T("Установить при «Применить»", "Install on “Apply”") : item.Stage == Catalog.RemoveStage ? L.T("Удалить при «Применить»", "Remove on “Apply”") :
                L.T("Менять этот пункт при «Применить»", "Change this step on “Apply”"));
            var text = new RowText { Text = item.Title, Subtitle = item.Description, Margin = new Thickness(0, 0, 12, 0) };
            var chip = new StatusChip();
            check.CheckedChanged += (s, e) => {
                if (selected[item.Id] == check.Checked) return;
                selected[item.Id] = check.Checked;
                Changed();
                UpdateNav();
                RefreshRow(item.Id);
                if (!check.Checked) ShowWindowsNow(item);
                else if (item.Id == "U22" && checksInFlight == 0 && values[item.Id] == item.Choices[1]) HideStartLists();
            };
            text.MouseLeftButtonUp += (s, e) => { if (check.IsEnabled) check.Checked = !check.Checked; };
            row.Put(check, 0);
            row.Put(text, 2);
            row.Put(chip, 5);
            rows[item.Id] = new Row { Step = item, Panel = row, Check = check, Text = text, Chip = chip, Installer = icon };
            return row;
        }

        void PutExtra(RowPanel row, FrameworkElement control, double width)
        {
            settingControls.Add(control);
            control.Width = width;
            control.HorizontalAlignment = HorizontalAlignment.Right;
            control.VerticalAlignment = VerticalAlignment.Center;
            control.Margin = new Thickness(8, 0, 4, 0);
            row.Put(control, 3);
        }

        void AddRow(CardPanel card, Step item)
        {
            var row = NewRow(card, item, false);
            if (item.Id == "D07" || item.Id == "D21") PutExtra(row, WithSettingsButton(MakeSystemChoice(item), item.Id == "D07" ?
                L.T("Параметры клавиатуры", "Keyboard settings") : L.T("Добавить язык", "Add a language"),
                item.Id == "D07" ? "ms-settings:keyboard" : "ms-settings:regionlanguage-adddisplaylanguage"), 300);
            else if (item.Id == "D08") PutExtra(row, MakeSystemChoice(item), 300);
            else if (item.Toggle && item.Choices != null && item.Choices.Length == 2) PutExtra(row, MakeToggle(item), 220);
            else if (item.Choices != null) PutExtra(row, MakeChoices(item), 220);
            else if (item.ManualDone)
            {
                var button = new ActionButton { Text = L.T("Уже сделано", "Already done") };
                button.Click += (s, e) => MarkDone(item, !IsDone(item));
                Ui.Tip(button, L.T("Windows не показывает, сделан ли этот пункт. Отметка действует только для этой Windows.", "Windows does not tell whether this step is done. The mark is only for this Windows."));
                doneButtons[item.Id] = button;
                PutExtra(row, button, 150);
            }
            else if (item.Id == "D15")
            {
                var box = new TextField { Text = values[item.Id], MaxLength = 15 };
                Ui.Name(box, L.T("Имя ПК", "PC name"));
                box.TextChanged += (s, e) => {
                    values[item.Id] = box.Text.Trim();
                    if (!selected[item.Id] && !String.Equals(values[item.Id], Environment.MachineName, StringComparison.OrdinalIgnoreCase))
                        rows[item.Id].Check.Checked = true;
                    OptionChanged(item);
                };
                PutExtra(row, box, 220);
            }
            RefreshRow(item.Id);

            if (item.Id == "S20") AddPowerFields(card, item);
            else if (item.Id == "U16") AddBackgroundPicker(card, item);
            else if (!String.IsNullOrWhiteSpace(item.Input) && item.Id != "D15")
                AddField(card, item.Input, values[item.Id], item.Browse, text => { values[item.Id] = text; if (item.Id == "E15") Pick(item); else OptionChanged(item); });
        }

        void AddInstaller(CardPanel card, Step item)
        {
            var row = NewRow(card, item, true);
            var entry = rows[item.Id];
            entry.Text.Text = InstallerName(item);
            if (item.Id == "I23") entry.Text.Subtitle = values[item.Id];
            var badge = new BrandIcon(catalog.Root) { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            Ui.Name(badge, L.T("Логотип ", "Logo ") + InstallerName(item));
            badge.Select(BrandKey(item));
            row.Put(badge, 1);
            if (item.Choices != null)
            {
                var combo = MakeChoices(item);
                combo.SelectionChanged += (s, e) => badge.Select(BrandKey(item));
                PutExtra(row, combo, 220);
            }
            if (CanPin(item))
            {
                var pin = new CheckMark { Text = L.T("Закрепить", "Pin"), Checked = pins[item.Id], HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(8, 0, 0, 0) };
                Ui.Name(pin, L.T("Закрепить в «Пуске»: ", "Pin to Start: ") + InstallerName(item));
                Ui.Tip(pin, L.T("Закрепить в «Пуске» при «Применить», даже если программа уже установлена. Снятая галочка ничего не открепляет.", "Pin to Start on “Apply”, even if the program is already installed. Without the tick nothing is unpinned."));
                pin.CheckedChanged += (s, e) => SetPin(item, pin.Checked);
                row.Put(pin, 4);
                pinTicks.Add(pin);
                settingControls.Add(pin);
            }
            AttachProgramMenu(row, item);
            RefreshRow(item.Id);

            if (!String.IsNullOrWhiteSpace(item.Input))
                AddField(card, item.Input, values[item.Id], item.Browse, text => { values[item.Id] = text; OptionChanged(item); });
            var preference = catalog.Profile.For(item.Id);
            if (item.Fields != null)
            {
                if (preference.Fields == null) preference.Fields = new Dictionary<string, string>();
                foreach (var definition in item.Fields)
                {
                    var field = definition;
                    // Each folder is optional: "<Key>.Off" in the profile leaves it as the program has it.
                    AddField(card, field.Label, GetField(preference, field.Key, ExpandDefault(field.Default)), field.Browse,
                        text => { preference.Fields[field.Key] = text; values[item.Id] = FieldValues(item, preference); OptionChanged(item); },
                        !preference.Fields.ContainsKey(field.Key + ".Off"), on => {
                            if (on) preference.Fields.Remove(field.Key + ".Off"); else preference.Fields[field.Key + ".Off"] = "1";
                            values[item.Id] = FieldValues(item, preference);
                            OptionChanged(item);
                        });
                }
            }
            if (item.Id == "F10")
            {
                var rdp = new CheckMark { Text = L.T("После установки отключить входящий RDP (только если вы сейчас за этим компьютером)", "After installing, turn off incoming RDP (only if you are sitting at this computer now)"),
                    Checked = disableRdp, Margin = new Thickness(98, 0, 12, 12), HorizontalAlignment = HorizontalAlignment.Left };
                rdp.CheckedChanged += (s, e) => { disableRdp = rdp.Checked; preference.DisableRdp = disableRdp; Changed(); };
                card.Add(rdp);
                settingControls.Add(rdp);
            }
        }

        // With "enabled" given, the label is a tick: an unticked folder is left as the program has it.
        void AddField(CardPanel card, string label, string initial, bool browse, Action<string> changed, bool? enabled = null, Action<bool> toggled = null)
        {
            var field = new Grid { Margin = new Thickness(enabled == null ? 98 : 92, 0, 200, 10) };
            field.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(enabled == null ? 150 : 176) });
            field.ColumnDefinitions.Add(new ColumnDefinition());
            field.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            FrameworkElement caption = new TextBlock { Text = label, Foreground = WindowsTheme.Muted, FontSize = Styles.Small, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0), TextWrapping = TextWrapping.Wrap };
            var box = new TextField { Text = initial };
            Ui.Name(box, label);
            box.TextChanged += (s, e) => changed(box.Text);
            ActionButton button = null;
            if (enabled != null)
            {
                var tick = new CheckMark { Text = label, Checked = enabled.Value, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
                box.IsEnabled = enabled.Value;
                tick.CheckedChanged += (s, e) => {
                    box.IsEnabled = tick.Checked;
                    if (button != null) button.IsEnabled = tick.Checked;
                    if (toggled != null) toggled(tick.Checked);
                };
                caption = tick;
            }
            field.Children.Add(caption);
            Place(box, 0, 1);
            field.Children.Add(box);
            if (browse)
            {
                button = new ActionButton { Text = L.T("Обзор…", "Browse…"), Margin = new Thickness(8, 0, 0, 0), IsEnabled = enabled != false };
                button.Click += (s, e) => {
                    using (var dialog = new System.Windows.Forms.FolderBrowserDialog { SelectedPath = Directory.Exists(box.Text) ? box.Text : "",
                        Description = label, ShowNewFolderButton = !preview })
                        if (dialog.ShowDialog(new Owner32(new WindowInteropHelper(this).Handle)) == System.Windows.Forms.DialogResult.OK)
                            box.Text = dialog.SelectedPath;
                };
                Place(button, 0, 2);
                field.Children.Add(button);
            }
            card.Add(field);
            settingControls.Add(field);
        }

        // A step's extra fields go to the handler as one JSON object: { "Key": "text", ... }.
        string FieldValues(Step item, StepPreference preference)
        {
            var result = new Dictionary<string, string>();
            foreach (var field in item.Fields)
                if (preference.Fields == null || !preference.Fields.ContainsKey(field.Key + ".Off")) result[field.Key] = GetField(preference, field.Key, ExpandDefault(field.Default)).Trim();
            return catalog.Json.Serialize(result);
        }
        // Defaults in the catalog may name %DOWNLOADS% (the Windows Downloads folder) and environment variables.
        static string ExpandDefault(string text)
        {
            if (String.IsNullOrEmpty(text)) return "";
            return Environment.ExpandEnvironmentVariables(text.Replace("%DOWNLOADS%", DownloadsFolder()));
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);

        internal static string DownloadsFolder()
        {
            var id = new Guid("374DE290-123F-4565-9164-39C4925E467B");
            IntPtr pointer;
            if (SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out pointer) == 0)
            {
                try { return Marshal.PtrToStringUni(pointer); }
                finally { Marshal.FreeCoTaskMem(pointer); }
            }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        }

        static string GetField(StepPreference preference, string key, string whenMissing)
        {
            string value;
            return preference.Fields != null && preference.Fields.TryGetValue(key, out value) ? value : whenMissing;
        }

        void AddMonitors(CardPanel card, Step refresh)
        {
            var preference = catalog.Profile.For("D12");
            if (preference.Fields == null) preference.Fields = new Dictionary<string, string>();
            bool maximum = refresh != null && selected[refresh.Id];
            monitorEditor = new MonitorEditor(preview, maximum, choice => {
                preference.Fields["MainDisplay"] = choice;
                Changed();
                ApplyMonitors(false);
            }, choice => {
                if (refresh == null) return;
                selected[refresh.Id] = choice;
                Changed();
                if (choice) ApplyMonitors(true);
            }, () => ApplyMonitors(false));
            card.Add(monitorEditor);
            settingControls.Add(monitorEditor);
        }

        void ApplyMonitors(bool maximum)
        {
            if (preview || halted || running || monitorEditor == null) return;
            try
            {
                string result = monitorEditor.ApplyPending(this, maximum);
                Write(maximum ? "D13" : "D12", result);
                status.Text = L.T("Мониторы: ", "Displays: ") + result;
            }
            catch (Exception error)
            {
                status.Text = error.Message;
                Write(maximum ? "D13" : "D12", error.Message);
                Message(L.T("Настройки мониторов", "Display settings"), error.Message);
            }
        }

        void AddPowerFields(CardPanel card, Step item)
        {
            var grid = new Grid { Margin = new Thickness(62, 0, 200, 12) };
            for (int pair = 0; pair < 2; pair++)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }
            var times = WizardProfile.PowerMinutes(values[item.Id]);
            values[item.Id] = String.Join(" ", times);
            var names = new[] { L.T("Экран от сети", "Screen on mains"), L.T("Сон от сети", "Sleep on mains"), L.T("Экран от батареи", "Screen on battery"), L.T("Сон от батареи", "Sleep on battery") };
            for (int i = 0; i < times.Length; i++)
            {
                int index = i;
                var label = new TextBlock { Text = names[i] + L.T(", мин", ", min"), Foreground = WindowsTheme.Muted, FontSize = Styles.Small,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 10, 4) };
                var field = new NumberField { Value = times[i], Width = 96, Margin = new Thickness(0, 4, 24, 4), HorizontalAlignment = HorizontalAlignment.Left };
                field.Caption = label.Text;
                field.ValueChanged += (s, e) => {
                    times[index] = field.Value;
                    values[item.Id] = String.Join(" ", times);
                    OptionChanged(item);
                };
                Ui.Tip(field, L.T("Минуты бездействия. 0 — никогда.", "Minutes of inactivity. 0 means never."));
                Place(label, i / 2, i % 2 * 2);
                Place(field, i / 2, i % 2 * 2 + 1);
                grid.Children.Add(label);
                grid.Children.Add(field);
            }
            card.Add(grid);
            settingControls.Add(grid);
        }

        void AddBackgroundPicker(CardPanel card, Step item)
        {
            const string currentKey = "Текущий фон", randomKey = "Случайно";
            string folder = Path.Combine(catalog.Root, Catalog.BackgroundsFolder);
            var pictures = Directory.Exists(folder) ? Directory.GetFiles(folder).Where(p =>
                Regex.IsMatch(p, @"\.(jpg|jpeg|png|bmp)$", RegexOptions.IgnoreCase))
                .OrderBy(Path.GetFileName, StringComparer.CurrentCultureIgnoreCase).ToArray() : new string[0];
            var ordered = new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>(currentKey, null) };
            if (pictures.Length != 0) ordered.Add(new KeyValuePair<string, string>(randomKey, null));
            foreach (var path in pictures) ordered.Add(new KeyValuePair<string, string>(Path.GetFileName(path), path));
            if (!ordered.Any(x => String.Equals(x.Key, values[item.Id], StringComparison.OrdinalIgnoreCase))) values[item.Id] = currentKey;

            var grid = new UniformGrid { Columns = 4, Margin = new Thickness(56, 0, 16, 14) };
            settingControls.Add(grid);
            var tiles = new List<KeyValuePair<string, WallpaperTile>>();
            var thumbnails = new List<KeyValuePair<WallpaperTile, string>>();
            for (int i = 0; i < ordered.Count; i++)
            {
                string key = ordered[i].Key;
                string name = key == randomKey ? L.T("Выбрать случайно", "Pick at random") : key == currentKey ? L.T("Оставить текущий", "Keep current") : Path.GetFileNameWithoutExtension(key);
                name = Regex.Replace(name, @"^\d+\s+", "");
                var tile = new WallpaperTile(name, key == randomKey) { IsSelected = String.Equals(key, values[item.Id], StringComparison.OrdinalIgnoreCase) };
                if (key == currentKey) currentWallpaperTile = tile;
                else if (key != randomKey) thumbnails.Add(new KeyValuePair<WallpaperTile, string>(tile, ordered[i].Value));
                tiles.Add(new KeyValuePair<string, WallpaperTile>(key, tile));
                tile.Click += (s, e) => {
                    values[item.Id] = key;
                    rows[item.Id].Check.Checked = key != currentKey;
                    foreach (var pair in tiles) pair.Value.IsSelected = pair.Key == key;
                    OptionChanged(item);
                };
                Ui.Tip(tile, name);
                grid.Children.Add(tile);
            }
            card.Add(grid);
            if (Environment.GetEnvironmentVariable("FRESHSTART_PREVIEW_REVIEW") != null)
                foreach (var entry in thumbnails) entry.Key.SetPreview(ReadThumbnail(entry.Value));
            else BeginThumbnailLoad(thumbnails);
        }

        async void BeginThumbnailLoad(List<KeyValuePair<WallpaperTile, string>> thumbnails)
        {
            foreach (var entry in thumbnails)
            {
                if (closed) return;
                string path = entry.Value;
                var image = await Task.Run(() => ReadThumbnail(path));
                if (!closed) entry.Key.SetPreview(image);
            }
        }

        // A small copy of a picture for a tile (320 × 180 shown), decoded on a worker thread.
        static ImageSource ReadThumbnail(string path)
        {
            if (String.IsNullOrEmpty(path)) return null;
            try
            {
                using (var data = path.StartsWith("jpeg:", StringComparison.Ordinal) ?
                    (Stream)new MemoryStream(Convert.FromBase64String(path.Substring(5))) :
                    File.Exists(path) ? File.OpenRead(path) : null)
                {
                    if (data == null) return null;
                    return Ui.Picture(data, (int)Math.Round(320 * Ui.Scale));
                }
            }
            catch (Exception) { return null; } // any unreadable picture leaves the tile empty
        }

        ToggleSwitch MakeToggle(Step item)
        {
            var preference = catalog.Profile.For(item.Id);
            var toggle = new ToggleSwitch { On = values[item.Id] == item.Choices[0], HorizontalAlignment = HorizontalAlignment.Right };
            Ui.Name(toggle, item.Title);
            values[item.Id] = item.Choices[toggle.On ? 0 : 1];
            toggle.Toggled += (s, e) => {
                values[item.Id] = item.Choices[toggle.On ? 0 : 1];
                if (settingCurrent) return;
                preference.Value = values[item.Id];
                Pick(item);
                if (item.Id == "U22" && !toggle.On) HideStartLists();
            };
            toggles[item.Id] = toggle;
            return toggle;
        }

        // Changing an option means the user wants it applied: tick the step.
        void Pick(Step item)
        {
            fromWindows.Remove(item.Id);
            Row row;
            if (!selected[item.Id] && rows.TryGetValue(item.Id, out row) && row.Check.IsEnabled) row.Check.Checked = true;
            OptionChanged(item);
        }

        static string SelectedId(ChoiceBox combo) { var choice = combo.SelectedItem as Choice; return choice == null ? "" : choice.Id; }

        ChoiceBox MakeChoices(Step item)
        {
            var preference = catalog.Profile.For(item.Id);
            var combo = new ChoiceBox();
            Ui.Name(combo, item.Title);
            // The option itself (Id) goes to the handler; the list shows it in the interface language.
            var options = item.Choices.Select(choice => new Choice { Id = choice, Name = catalog.ChoiceLabel(choice) }).ToArray();
            foreach (var option in options) combo.Items.Add(option);
            combo.SelectedItem = options.FirstOrDefault(x => x.Id == values[item.Id]) ?? options.FirstOrDefault();
            values[item.Id] = SelectedId(combo);
            combo.SelectionChanged += (s, e) => {
                values[item.Id] = SelectedId(combo);
                if (settingCurrent) return;
                preference.Value = values[item.Id];
                Pick(item);
            };
            dropdowns[item.Id] = combo;
            return combo;
        }

        // A list with a small button beside it that opens the matching page of Windows Settings.
        FrameworkElement WithSettingsButton(ChoiceBox combo, string tip, string page)
        {
            var panel = new Grid();
            panel.ColumnDefinitions.Add(new ColumnDefinition());
            panel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var button = new ActionButton { Text = "↗", MinWidth = 36, Margin = new Thickness(6, 0, 0, 0) };
            Ui.Name(button, tip);
            Ui.Tip(button, tip);
            button.Click += (s, e) => {
                try { using (Process.Start(new ProcessStartInfo(page) { UseShellExecute = true })) { } }
                catch (Exception error) { Message(L.T("Не удалось открыть", "Could not open"), error.Message); }
            };
            panel.Children.Add(combo);
            Place(button, 0, 1);
            panel.Children.Add(button);
            return panel;
        }

        ChoiceBox MakeSystemChoice(Step item)
        {
            var combo = new ChoiceBox { DropDownWidth = 460 };
            Ui.Name(combo, item.Title);
            if (item.Id == "D07") FillKeyboard(item, combo);
            else if (item.Id == "D21") FillLanguage(item, combo);
            else
            {
                var zones = TimeZoneInfo.GetSystemTimeZones().Select(zone => new Choice { Id = zone.Id, Name = zone.DisplayName }).ToArray();
                foreach (var zone in zones) combo.Items.Add(zone);
                combo.SelectedItem = zones.FirstOrDefault(zone => zone.Id == values[item.Id]) ?? zones.FirstOrDefault();
            }
            combo.SelectionChanged += (s, e) => {
                var current = combo.SelectedItem as Choice;
                if (fillingKeyboard || current == null) return;
                values[item.Id] = current.Id;
                catalog.Profile.For(item.Id).Value = current.Id;
                OptionChanged(item);
            };
            dropdowns[item.Id] = combo;
            return combo;
        }

        // Display languages installed on this PC; the profile's choice wins, otherwise the one Windows shows now.
        void FillLanguage(Step item, ChoiceBox combo)
        {
            var options = languageChoices.ToList();
            if (options.Count == 0)
            {
                if (!preview) return;
                var culture = System.Globalization.CultureInfo.CurrentUICulture;
                options.Add(new Choice { Id = culture.Name, Name = culture.NativeName, Current = true });
            }
            string saved = catalog.Profile.For(item.Id).Value;
            Choice choice = options.FirstOrDefault(x => x.Id == saved) ?? options.FirstOrDefault(x => x.Current) ?? options.First();
            bool changed = values[item.Id] != choice.Id;
            values[item.Id] = choice.Id;
            fillingKeyboard = true;
            try
            {
                combo.Items.Clear();
                foreach (var option in options) combo.Items.Add(option);
                combo.SelectedItem = choice;
            }
            finally { fillingKeyboard = false; }
            if (changed && !preview) RecheckOption(item);
        }

        void FillKeyboard(Step item, ChoiceBox combo)
        {
            var options = keyboardChoices.GroupBy(x => x.Id).Select(x => x.First()).ToList();
            if (!options.Any(x => x.Id == "0409:00000409"))
                options.Insert(0, new Choice { Id = "0409:00000409", Name = L.T("Английский (США)", "English (United States)"), English = true });
            string wanted = values[item.Id];
            if (String.IsNullOrEmpty(catalog.Profile.For(item.Id).Value))
            {
                var english = options.FirstOrDefault(x => x.English && x.Id == "0409:00000409") ?? options.FirstOrDefault(x => x.English);
                wanted = english == null ? "0409:00000409" : english.Id;
            }
            if (!String.IsNullOrEmpty(wanted) && !options.Any(x => x.Id == wanted)) options.Add(new Choice { Id = wanted, Name = wanted });
            Choice choice = options.FirstOrDefault(x => x.Id == wanted) ?? options.First();
            bool changed = values[item.Id] != choice.Id;
            values[item.Id] = choice.Id;
            fillingKeyboard = true;
            try
            {
                combo.Items.Clear();
                foreach (var option in options) combo.Items.Add(option);
                combo.SelectedItem = choice;
            }
            finally { fillingKeyboard = false; }
            if (changed && !preview) RecheckOption(item);
        }

        // Right-click on an installed program: start it or open its folder. The place is looked up once, on first use.
        void AttachProgramMenu(RowPanel row, Step item)
        {
            var menu = new ContextMenu();
            var launch = new MenuItem { Header = L.T("Запустить программу", "Start the program") };
            var folder = new MenuItem { Header = L.T("Открыть расположение", "Open file location") };
            menu.Items.Add(launch);
            menu.Items.Add(folder);
            string cachedFor = null;
            Dictionary<string, string> place = null;
            bool looking = false;
            Action enable = () => {
                launch.IsEnabled = place != null && !String.IsNullOrEmpty(place["Launch"]);
                folder.IsEnabled = place != null && !String.IsNullOrEmpty(place["Folder"]);
            };
            row.ContextMenuOpening += async (s, e) => {
                Outcome outcome;
                bool installed = probes.TryGetValue(item.Id, out outcome) && outcome.Code == Runner.Already;
                string key = values[item.Id] ?? "";
                if (!installed || looking) { e.Handled = true; return; }
                if (cachedFor == key)
                {
                    enable();
                    if (!launch.IsEnabled && !folder.IsEnabled) e.Handled = true;
                    return;
                }
                e.Handled = true;
                looking = true;
                var found = await Run(item, "locate");
                looking = false;
                cachedFor = key;
                place = null;
                if (found != null && found.Code == Runner.Ready)
                    try { place = catalog.Json.Deserialize<Dictionary<string, string>>(found.Output); } catch (ArgumentException) { }
                if (place == null || !place.ContainsKey("Launch") || !place.ContainsKey("Folder"))
                {
                    place = null;
                    status.Text = L.T("Не удалось найти, где установлена программа.", "Could not find where the program is installed.");
                    return;
                }
                if (closed) return;
                enable();
                if (!launch.IsEnabled && !folder.IsEnabled) return;
                menu.PlacementTarget = row;
                menu.Placement = PlacementMode.MousePoint;
                menu.IsOpen = true;
            };
            launch.Click += (s, e) => OpenAsUser(place["Launch"]);
            folder.Click += (s, e) => OpenAsUser(place["Folder"]);
            row.ContextMenu = menu;
        }

        // explorer.exe hands the file to the running shell, so the program starts with the user's normal rights, not the wizard's.
        void OpenAsUser(string target)
        {
            try { Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "\"" + target + "\"")); }
            catch (Exception error) { Message(L.T("Не удалось открыть", "Could not open"), error.Message); }
        }

        string InstallerName(Step item)
        {
            if (item.Id == "I01") return L.T("Браузер", "Browser");
            if (item.Id == "I04") return L.T("Архиватор", "Archiver");
            if (item.Id == "I23")
            {
                switch (BrandKey(item))
                {
                    case "nvidia": return "NVIDIA App";
                    case "amd": return "AMD Software";
                    case "intel": return "Intel Driver & Support Assistant";
                    default: return L.T("Драйвер видеокарты", "Graphics driver");
                }
            }
            foreach (var prefix in new[] { "Установить ", "Install " })
                if (item.Title.StartsWith(prefix, StringComparison.Ordinal)) return item.Title.Substring(prefix.Length);
            return item.Title;
        }

        // Logo file name in App\Assets\Apps. Comes from the catalog ("Icon", or "ChoiceIcons" per dropdown option),
        // so a new program needs no code change. Only the graphics driver is picked from the detected hardware.
        string BrandKey(Step item)
        {
            string value = values[item.Id] ?? "";
            if (item.Id == "I23")
                return value.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0 ? "nvidia" :
                    value.IndexOf("AMD", StringComparison.OrdinalIgnoreCase) >= 0 || value.IndexOf("Radeon", StringComparison.OrdinalIgnoreCase) >= 0 ?
                    "amd" : value.IndexOf("Intel", StringComparison.OrdinalIgnoreCase) >= 0 ? "intel" : "";
            string icon;
            if (item.ChoiceIcons != null && item.ChoiceIcons.TryGetValue(value, out icon)) return icon;
            return item.Icon ?? "";
        }

    }
}
