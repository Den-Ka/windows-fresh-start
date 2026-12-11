using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using DPoint = System.Drawing.Point;
using DRect = System.Drawing.Rectangle;

namespace WindowsFreshStart
{
    sealed class MonitorEditor : Grid
    {
        readonly bool preview;
        readonly Action<string> selectedPrimary;
        readonly Action<bool> refreshChanged;
        readonly Action layoutChanged;
        readonly DisplayMap map;
        readonly StackPanel radios = new StackPanel();
        readonly CheckMark refresh = new CheckMark { Text = L.T("Максимальная частота для каждого монитора", "Highest refresh rate for every display"), Margin = new Thickness(0, 10, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left };
        DisplayInfo main;
        List<DisplayInfo> devices = new List<DisplayInfo>();

        internal bool Dirty
        {
            get { return main != null && (!main.Primary || devices.Any(d => map.Positions[d.Device] != d.Bounds.Location)); }
        }

        internal MonitorEditor(bool preview, bool maximum, Action<string> selectedPrimary, Action<bool> refreshChanged, Action layoutChanged)
        {
            this.preview = preview;
            this.selectedPrimary = selectedPrimary;
            this.refreshChanged = refreshChanged;
            this.layoutChanged = layoutChanged;
            Margin = new Thickness(14, 10, 14, 14);
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(54, GridUnitType.Star) });
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46, GridUnitType.Star) });
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Put(new TextBlock { Text = L.T("Перетащите экраны, чтобы изменить расположение", "Drag the screens to change their layout"), Foreground = WindowsTheme.Muted, FontSize = Styles.Small,
                Margin = new Thickness(0, 0, 0, 6), TextWrapping = TextWrapping.Wrap }, 0, 0);
            Put(new TextBlock { Text = L.T("Главный монитор", "Main display"), Foreground = WindowsTheme.Muted, FontSize = Styles.Small, Margin = new Thickness(0, 0, 0, 6) }, 0, 1);
            map = new DisplayMap { Height = 190, Margin = new Thickness(0, 0, 18, 0), VerticalAlignment = VerticalAlignment.Top };
            Ui.Name(map, L.T("Расположение мониторов", "Display layout"));
            Put(map, 1, 0);
            map.LayoutChanged += (sender, args) => this.layoutChanged();
            var options = new StackPanel();
            options.Children.Add(radios);
            refresh.Checked = maximum;
            options.Children.Add(refresh);
            Put(options, 1, 1);
            Ui.Tip(map, L.T("Перетащите экраны. Новое расположение применяется после отпускания мыши.", "Drag the screens. The new layout is applied when you release the mouse."));
            Ui.Tip(refresh, L.T("Выбирает наибольшую доступную частоту для текущего разрешения каждого монитора.", "Picks the highest refresh rate available at each display's current resolution."));
            RefreshDevices();
            refresh.CheckedChanged += (sender, args) => this.refreshChanged(refresh.Checked);
        }

        void Put(UIElement element, int row, int column)
        {
            SetRow(element, row);
            SetColumn(element, column);
            Children.Add(element);
        }

        static string Identity(DisplayInfo item) { return item.Device + "|" + item.Name; }

        void RefreshDevices()
        {
            devices = DisplayHardware.Read();
            map.SetDevices(devices);
            radios.Children.Clear();
            main = devices.FirstOrDefault(d => d.Primary) ?? devices.FirstOrDefault();
            map.Primary = main == null ? null : main.Device;
            refresh.IsEnabled = devices.Count != 0;
            if (main == null)
                radios.Children.Add(new TextBlock { Text = L.T("Мониторы не обнаружены.", "No displays found.") });
            string group = "Primary" + GetHashCode().ToString(CultureInfo.InvariantCulture);
            foreach (var device in devices)
            {
                var item = device;
                var radio = new RadioButton { GroupName = group, Margin = new Thickness(0, 2, 0, 2), IsChecked = item == main,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Content = item + "   " + item.Bounds.Width + " × " + item.Bounds.Height + (item.Refresh > 1 ? " · " + item.Refresh + L.T(" Гц", " Hz") : "") };
                radios.Children.Add(radio);
                radio.Checked += (sender, args) => {
                    if (main == item) return;
                    main = item;
                    map.Primary = item.Device;
                    map.InvalidateVisual();
                    selectedPrimary(Identity(item));
                };
            }
            map.InvalidateVisual();
        }

        internal string ApplyPending(Window owner, bool maximumRefresh)
        {
            if (!Dirty && !maximumRefresh) return L.T("настройки мониторов без изменений", "display settings unchanged");
            if (preview) return L.T("изменения мониторов показаны в просмотре", "display changes are shown in preview only");
            var primary = main;
            if (primary == null) return L.T("Windows не сообщила о мониторах", "Windows reported no displays");
            var positions = new Dictionary<string, DPoint>(map.Positions);
            var requested = devices.Select(d => new DRect(positions[d.Device], d.Bounds.Size));
            if (!DisplayHardware.ValidLayout(requested))
                throw new InvalidOperationException(L.T("Соедините мониторы сторонами без наложения.", "Place the displays edge to edge without overlapping."));
            var original = DisplayHardware.Read();
            if (original.Count != devices.Count || original.Any(o => !devices.Any(d => d.Device == o.Device &&
                d.Bounds == o.Bounds && d.Primary == o.Primary)))
                throw new InvalidOperationException(L.T("Состав или настройки мониторов изменились. Откройте мастер заново.", "Displays or their settings changed. Open the app again."));
            var oldPositions = original.ToDictionary(d => d.Device, d => d.Bounds.Location);
            string oldMain = original.First(d => d.Primary).Device;
            var rates = new Dictionary<string, int>();
            var oldRates = new Dictionary<string, int>();
            if (maximumRefresh)
                foreach (var display in original)
                {
                    int maximum = DisplayHardware.MaximumRefresh(display);
                    if (maximum <= display.Refresh) continue;
                    rates.Add(display.Device, maximum);
                    oldRates.Add(display.Device, display.Refresh);
                }
            if (!Dirty && rates.Count == 0) return L.T("мониторы уже работают на максимальной доступной частоте", "displays already run at their highest refresh rate");
            try
            {
                DisplayHardware.ApplyLayout(original, positions, primary.Device, rates);
                var actual = DisplayHardware.Read();
                if (!actual.Any(d => d.Device == primary.Device && d.Primary) ||
                    actual.Count != devices.Count || actual.Any(d => !positions.ContainsKey(d.Device) ||
                        d.Bounds.Location != new DPoint(positions[d.Device].X - positions[primary.Device].X,
                            positions[d.Device].Y - positions[primary.Device].Y) ||
                        (rates.ContainsKey(d.Device) && d.Refresh != rates[d.Device])))
                    throw new InvalidOperationException(L.T("Не удалось подтвердить новые настройки мониторов.", "Could not confirm the new display settings."));
                if (KeepChanges(owner))
                {
                    RefreshDevices();
                    return rates.Count == 0 ? L.T("расположение и главный монитор сохранены", "layout and main display saved") :
                        L.T("сохранена частота: ", "refresh rate saved: ") + String.Join(", ", actual.Select(d => d.Name + " — " + d.Refresh + L.T(" Гц", " Hz")));
                }
            }
            catch (DisplayModeRejectedException) { throw; }
            catch (Exception error)
            {
                try { DisplayHardware.ApplyLayout(original, oldPositions, oldMain, oldRates); }
                catch (Exception rollback)
                {
                    throw new InvalidOperationException(error.Message + L.T(" Не удалось вернуть исходное расположение: ", " Could not restore the previous layout: ") + rollback.Message);
                }
                throw;
            }
            DisplayHardware.ApplyLayout(original, oldPositions, oldMain, oldRates);
            RefreshDevices();
            return L.T("исходное расположение восстановлено", "previous layout restored");
        }

        static bool KeepChanges(Window owner)
        {
            var dialog = new Dialog(owner, L.T("Проверка экрана", "Check your screen"), 440, 150);
            var message = new TextBlock { Margin = new Thickness(20, 18, 20, 0), TextWrapping = TextWrapping.Wrap,
                Text = L.T("Сохранить настройки мониторов? Возврат через 15 с.", "Keep these display settings? Reverting in 15 s.") };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(14, 10, 14, 12) };
            var revert = dialog.Button(L.T("Вернуть", "Revert"), null, false);
            revert.Margin = new Thickness(0, 0, 8, 0);
            revert.IsCancel = true;
            var keep = dialog.Button(L.T("Сохранить", "Save"), "ok", true);
            keep.IsDefault = true;
            buttons.Children.Add(revert);
            buttons.Children.Add(keep);
            dialog.Root.Children.Add(message);
            dialog.Root.Children.Add(buttons);
            int remaining = 15;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            timer.Tick += (s, e) => {
                remaining--;
                message.Text = L.T("Сохранить настройки мониторов? Возврат через ", "Keep these display settings? Reverting in ") + remaining + L.T(" с.", " s.");
                if (remaining <= 0) { timer.Stop(); dialog.Close(); }
            };
            timer.Start();
            dialog.ShowDialog();
            timer.Stop();
            return dialog.Result == "ok";
        }
    }

    // The displays as tiles in their real arrangement; a tile is dragged to a new place and snaps to a neighbour's edge.
    sealed class DisplayMap : FrameworkElement
    {
        internal readonly Dictionary<string, DPoint> Positions = new Dictionary<string, DPoint>();
        internal string Primary;
        List<DisplayInfo> devices = new List<DisplayInfo>();
        DisplayInfo dragged;
        internal event EventHandler LayoutChanged;
        Point click;
        DPoint initial;
        DRect initialBounds;
        double scale;

        internal void SetDevices(List<DisplayInfo> value)
        {
            devices = value;
            Positions.Clear();
            foreach (var d in devices) Positions.Add(d.Device, d.Bounds.Location);
            InvalidateVisual();
        }

        DRect Desktop(DisplayInfo d) { return new DRect(Positions[d.Device], d.Bounds.Size); }

        Rect Canvas(DisplayInfo d)
        {
            double width = ActualWidth, height = ActualHeight;
            DRect bounds = dragged == null ? devices.Select(Desktop).Aggregate(DRect.Union) : initialBounds;
            if (dragged == null) scale = Math.Max(0.01, Math.Min((width - 28d) / bounds.Width, (height - 24d) / bounds.Height));
            var actual = Desktop(d);
            return new Rect(
                (width - bounds.Width * scale) / 2 + (actual.Left - bounds.Left) * scale,
                (height - bounds.Height * scale) / 2 + (actual.Top - bounds.Top) * scale,
                actual.Width * scale, actual.Height * scale);
        }

        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawGeometry(WindowsTheme.Background, null, Ui.Rounded(new Rect(0, 0, ActualWidth, ActualHeight), 6));
            if (devices.Count == 0) return;
            foreach (var device in devices)
            {
                var rect = Canvas(device);
                bool main = Primary == device.Device;
                var tile = new Rect(rect.X + 2, rect.Y + 2, Math.Max(1, rect.Width - 4), Math.Max(1, rect.Height - 4));
                dc.DrawGeometry(main ? WindowsTheme.Accent : WindowsTheme.ButtonFace, new Pen(device == dragged ? WindowsTheme.Accent : WindowsTheme.ButtonBorder, 1),
                    Ui.Rounded(tile, 4));
                var label = Ui.Text(this, device.Number + (main && rect.Width > 95 ? L.T(" · главный", " · main") : ""), Styles.Body,
                    main ? WindowsTheme.OnAccent : WindowsTheme.Text, true, Math.Max(10, rect.Width - 4));
                label.TextAlignment = TextAlignment.Center;
                dc.DrawText(label, new Point(rect.X + 2, rect.Y + (rect.Height - label.Height) / 2));
            }
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            if (devices.Count < 2) return;
            var point = e.GetPosition(this);
            var hit = devices.LastOrDefault(d => Canvas(d).Contains(point));
            if (hit == null) return;
            initialBounds = devices.Select(Desktop).Aggregate(DRect.Union);
            dragged = hit;
            click = point;
            initial = Positions[hit.Device];
            Cursor = Cursors.SizeAll;
            CaptureMouse();
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragged == null) return;
            var point = e.GetPosition(this);
            Positions[dragged.Device] = new DPoint(initial.X + (int)((point.X - click.X) / scale), initial.Y + (int)((point.Y - click.Y) / scale));
            InvalidateVisual();
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (dragged == null) return;
            var rect = Desktop(dragged);
            if (rect.Location == initial) { EndDrag(); return; }
            var candidates = new List<DPoint>();
            foreach (var other in devices.Where(d => d != dragged).Select(Desktop))
            {
                int y = Math.Max(other.Top - rect.Height + 1, Math.Min(other.Bottom - 1, rect.Top));
                int x = Math.Max(other.Left - rect.Width + 1, Math.Min(other.Right - 1, rect.Left));
                candidates.Add(new DPoint(other.Left - rect.Width, y));
                candidates.Add(new DPoint(other.Right, y));
                candidates.Add(new DPoint(x, other.Top - rect.Height));
                candidates.Add(new DPoint(x, other.Bottom));
            }
            var moving = dragged;
            Positions[moving.Device] = candidates.OrderBy(p => Math.Abs(p.X - rect.X) + Math.Abs(p.Y - rect.Y))
                .Where(p => devices.Where(d => d != moving).All(d => !Desktop(d).IntersectsWith(new DRect(p, rect.Size))))
                .DefaultIfEmpty(initial).First();
            bool changed = Positions[moving.Device] != initial;
            EndDrag();
            var handler = LayoutChanged;
            if (changed && handler != null) handler(this, EventArgs.Empty);
        }

        void EndDrag()
        {
            dragged = null;
            if (IsMouseCaptured) ReleaseMouseCapture();
            Cursor = null;
            InvalidateVisual();
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            base.OnLostMouseCapture(e);
            if (dragged == null) return;
            Positions[dragged.Device] = initial;
            EndDrag();
        }
    }
}
