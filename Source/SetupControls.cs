using System;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace WindowsFreshStart
{
    enum ChipKind { None, Checking, Running, Pending, Done, Manual, Skip, Blocked, Restart, Error }

    sealed class StatusChip : FrameworkElement
    {
        ChipKind kind;
        string text = "";

        internal StatusChip()
        {
            Visibility = Visibility.Collapsed;
            HorizontalAlignment = HorizontalAlignment.Right;
            VerticalAlignment = VerticalAlignment.Center;
        }

        internal ChipKind Kind { get { return kind; } }

        internal void Show(ChipKind value, string label)
        {
            label = label ?? "";
            if (kind == value && text == label) return;
            kind = value;
            text = label;
            Visibility = value == ChipKind.None ? Visibility.Collapsed : Visibility.Visible;
            InvalidateMeasure();
            InvalidateVisual();
        }

        internal static Brush Ink(ChipKind kind)
        {
            switch (kind)
            {
                case ChipKind.Done: return WindowsTheme.Success;
                case ChipKind.Manual: case ChipKind.Restart: return WindowsTheme.Warning;
                case ChipKind.Error: return WindowsTheme.Danger;
                case ChipKind.Running: case ChipKind.Pending: return WindowsTheme.AccentText;
                default: return WindowsTheme.Muted;
            }
        }

        static Brush Soft(ChipKind kind)
        {
            switch (kind)
            {
                case ChipKind.Done: return WindowsTheme.SuccessSoft;
                case ChipKind.Manual: case ChipKind.Restart: return WindowsTheme.WarningSoft;
                case ChipKind.Error: return WindowsTheme.DangerSoft;
                case ChipKind.Running: case ChipKind.Pending: return WindowsTheme.AccentSoft;
                default: return WindowsTheme.MutedSoft;
            }
        }

        bool Quiet { get { return kind == ChipKind.Checking || kind == ChipKind.Running; } }

        protected override Size MeasureOverride(Size available)
        {
            if (kind == ChipKind.None) return new Size(0, 0);
            return new Size(Math.Ceiling(Ui.Text(this, text, Styles.Small, Ink(kind)).WidthIncludingTrailingWhitespace) + (Quiet ? 18 : 30), 24);
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (kind == ChipKind.None) return;
            var ink = Ink(kind);
            var label = Ui.Text(this, text, Styles.Small, Quiet ? WindowsTheme.Muted : ink);
            double top = Math.Round((ActualHeight - label.Height) / 2);
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
            if (Quiet) { dc.DrawText(label, new Point(ActualWidth - 9 - label.WidthIncludingTrailingWhitespace, top)); return; }
            var pill = new Rect(0, 0, ActualWidth, ActualHeight);
            dc.DrawGeometry(Soft(kind), null, Ui.Rounded(pill, pill.Height / 2));
            dc.DrawEllipse(ink, null, new Point(13, ActualHeight / 2), 3, 3);
            dc.DrawText(label, new Point(21, top));
        }
    }

    // The title and up to two lines of description of a row; the full description stays in the tooltip.
    sealed class RowText : FrameworkElement
    {
        string title = "", subtitle = "";
        bool dim;

        internal RowText() { Cursor = Cursors.Hand; VerticalAlignment = VerticalAlignment.Center; }

        internal string Text { get { return title; } set { title = value ?? ""; InvalidateMeasure(); InvalidateVisual(); } }
        internal string Subtitle { get { return subtitle; } set { subtitle = value ?? ""; InvalidateMeasure(); InvalidateVisual(); } }
        internal bool Dim { get { return dim; } set { if (dim != value) { dim = value; InvalidateVisual(); } } }

        FormattedText Sub(double width) { return Ui.Text(this, subtitle, Styles.Small, WindowsTheme.Muted, false, Math.Max(10, width), 50); }

        protected override Size MeasureOverride(Size available)
        {
            double width = Double.IsInfinity(available.Width) ? 100000 : available.Width;
            double titleHeight = Ui.Text(this, "Ag", Styles.Body, WindowsTheme.Text).Height;
            double sub = subtitle.Length == 0 ? 0 : Sub(width).Height + 2;
            return new Size(0, Math.Max(56, Math.Ceiling(titleHeight + sub + 24)));
        }

        protected override void OnRender(DrawingContext dc)
        {
            double width = ActualWidth;
            if (width <= 0) return;
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, width, ActualHeight));
            var head = Ui.Text(this, title, Styles.Body, dim ? WindowsTheme.Muted : WindowsTheme.Text, false, width, 1);
            var sub = subtitle.Length == 0 ? null : Sub(width);
            double subHeight = sub == null ? 0 : sub.Height + 2;
            double top = Math.Round((ActualHeight - head.Height - subHeight) / 2);
            dc.DrawText(head, new Point(0, top));
            if (sub != null) dc.DrawText(sub, new Point(0, top + head.Height + 2));
        }
    }

    sealed class ThinProgress : FrameworkElement
    {
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        double value, phase;
        bool indeterminate;

        internal ThinProgress()
        {
            Height = 3;
            timer.Tick += (s, e) => { phase = (phase + 0.012) % 1.4; InvalidateVisual(); };
            IsVisibleChanged += (s, e) => timer.IsEnabled = indeterminate && IsVisible;
        }

        internal void Set(double progress, bool busy)
        {
            value = Math.Max(0, Math.Min(1, progress));
            indeterminate = busy;
            timer.IsEnabled = busy && IsVisible;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double width = ActualWidth, height = ActualHeight, radius = height / 2;
            dc.DrawGeometry(WindowsTheme.Track, null, Ui.Rounded(new Rect(0, 0, width, height), radius));
            double start = 0, length = width * value;
            if (indeterminate) { length = width * 0.28; start = (phase - 0.3) * width; }
            double left = Math.Max(0, start), right = Math.Min(width, start + length);
            if (right - left <= 0) return;
            dc.DrawGeometry(WindowsTheme.Accent, null, Ui.Rounded(new Rect(left, 0, right - left, height), radius));
        }
    }

    // A page of the wizard in the sidebar: number badge, title and the page's state.
    sealed class NavItem : FrameworkElement
    {
        bool selected, complete, attention;
        string subtitle = "";
        internal int Number;
        internal string Text = "";
        internal event EventHandler Click;

        internal NavItem()
        {
            Height = 58;
            Cursor = Cursors.Hand;
            Focusable = true;
            SetResourceReference(FocusVisualStyleProperty, "Focus");
        }

        internal bool Selected { get { return selected; } set { if (selected != value) { selected = value; InvalidateVisual(); } } }

        internal void Status(string text, bool done, bool warn = false)
        {
            if (subtitle == text && complete == done && attention == (warn && !done)) return;
            subtitle = text ?? "";
            complete = done;
            attention = warn && !done;
            System.Windows.Automation.AutomationProperties.SetHelpText(this, subtitle);
            InvalidateVisual();
        }

        protected override void OnMouseEnter(MouseEventArgs e) { base.OnMouseEnter(e); InvalidateVisual(); }
        protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); InvalidateVisual(); }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { base.OnMouseLeftButtonDown(e); Focus(); e.Handled = true; }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { base.OnMouseLeftButtonUp(e); Raise(); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Key == Key.Enter || e.Key == Key.Space) { e.Handled = true; Raise(); }
        }
        void Raise() { var handler = Click; if (handler != null) handler(this, EventArgs.Empty); }

        // Font metrics leave extra room above digits, so text-box centring sits low; centre the digit's own outline instead.
        void DrawCentered(DrawingContext dc, string text, Rect circle, Brush brush)
        {
            var shape = Ui.Text(this, text, circle.Height * 0.5, brush, true).BuildGeometry(new Point(0, 0));
            var bounds = shape.Bounds;
            dc.PushTransform(new TranslateTransform(circle.X + (circle.Width - bounds.Width) / 2 - bounds.X, circle.Y + (circle.Height - bounds.Height) / 2 - bounds.Y));
            dc.DrawGeometry(brush, null, shape);
            dc.Pop();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double width = ActualWidth, height = ActualHeight;
            dc.DrawRectangle(WindowsTheme.Sidebar, null, new Rect(0, 0, width, height));
            var card = new Rect(8, 3, Math.Max(1, width - 16), height - 6);
            if (selected || IsMouseOver) dc.DrawGeometry(selected ? WindowsTheme.NavSelected : WindowsTheme.NavHover, null, Ui.Rounded(card, 6));
            if (selected) dc.DrawGeometry(WindowsTheme.Accent, null, Ui.Rounded(new Rect(card.X, card.Y + card.Height * 0.3, 3, card.Height * 0.4), 1.5));
            const double size = 26;
            var circle = new Rect(card.X + 14, (height - size) / 2, size, size);
            var center = new Point(circle.X + size / 2, circle.Y + size / 2);
            Brush badge = complete ? WindowsTheme.Success : selected ? WindowsTheme.Accent : attention ? WindowsTheme.Warning : WindowsTheme.Muted;
            if (selected || complete) dc.DrawEllipse(badge, null, center, size / 2, size / 2);
            else dc.DrawEllipse(null, new Pen(badge, 1.2), center, size / 2 - 0.6, size / 2 - 0.6);
            if (complete && !selected && !IsMouseOver)
                Glyphs.Draw(dc, '✓', new Rect(circle.X + size * 0.2, circle.Y + size * 0.2, size * 0.6, size * 0.6), WindowsTheme.OnAccent);
            else DrawCentered(dc, Number.ToString(CultureInfo.InvariantCulture), circle, selected || complete ? WindowsTheme.OnAccent : WindowsTheme.Text);
            double left = circle.Right + 12, room = Math.Max(10, width - left - 14);
            var head = Ui.Text(this, Text, Styles.Body, WindowsTheme.Text, true, room);
            var sub = Ui.Text(this, subtitle, Styles.Small, complete ? WindowsTheme.Success : attention ? WindowsTheme.Warning : WindowsTheme.Muted, false, room);
            double top = Math.Round((height - head.Height - sub.Height) / 2);
            dc.DrawText(head, new Point(left, top));
            dc.DrawText(sub, new Point(left, top + head.Height));
        }
    }

    // A card with rounded corners holding rows.
    sealed class CardPanel : Border
    {
        internal readonly StackPanel Items = new StackPanel();
        internal CardPanel()
        {
            Background = WindowsTheme.Surface;
            BorderBrush = WindowsTheme.CardBorder;
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(8);
            Padding = new Thickness(4);
            Child = Items;
        }
        internal void Add(UIElement element) { Items.Children.Add(element); }
        internal int Count { get { return Items.Children.Count; } }
    }

    // A row inside a card. Draws a hairline separator above itself and highlights on hover.
    sealed class RowPanel : Border
    {
        internal bool Separator;
        internal readonly Grid Grid = new Grid();
        bool active;

        // The row being run: a soft accent tint that fades in, with a short accent mark on the left.
        internal bool Active
        {
            get { return active; }
            set
            {
                if (active == value) return;
                active = value;
                if (active)
                {
                    var tint = new SolidColorBrush(Color.FromArgb(0, WindowsTheme.AccentSoft.Color.R, WindowsTheme.AccentSoft.Color.G, WindowsTheme.AccentSoft.Color.B));
                    Background = tint;
                    tint.BeginAnimation(SolidColorBrush.ColorProperty, new System.Windows.Media.Animation.ColorAnimation(WindowsTheme.AccentSoft.Color, TimeSpan.FromMilliseconds(250)));
                }
                else Background = IsMouseOver ? WindowsTheme.RowHover : Brushes.Transparent;
                InvalidateVisual();
            }
        }

        internal RowPanel()
        {
            Background = Brushes.Transparent;
            CornerRadius = new CornerRadius(5);
            Child = Grid;
        }

        protected override void OnMouseEnter(MouseEventArgs e) { base.OnMouseEnter(e); if (!active) Background = WindowsTheme.RowHover; InvalidateVisual(); }
        protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); if (!active) Background = Brushes.Transparent; InvalidateVisual(); }

        internal void Put(UIElement element, int column)
        {
            Grid.SetColumn(element, column);
            Grid.Children.Add(element);
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            if (Separator && !IsMouseOver && !active && ActualWidth > 24)
                dc.DrawLine(new Pen(WindowsTheme.Divider, 1), new Point(12, 0.5), new Point(ActualWidth - 12, 0.5));
            if (active && ActualHeight > 12)
                dc.DrawRoundedRectangle(WindowsTheme.Accent, null, new Rect(0, ActualHeight * 0.3, 3, ActualHeight * 0.4), 1.5, 1.5);
        }
    }

    // A drop-down list. While it is closed the mouse wheel scrolls the page instead of changing the choice.
    sealed class ChoiceBox : ComboBox
    {
        internal double DropDownWidth;

        internal ChoiceBox()
        {
            SetResourceReference(StyleProperty, typeof(ComboBox));
            VerticalAlignment = VerticalAlignment.Center;
        }

        protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
        {
            if (IsDropDownOpen) { base.OnPreviewMouseWheel(e); return; }
            e.Handled = true;
            var parent = VisualTreeHelper.GetParent(this) as UIElement;
            if (parent != null) parent.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent, Source = parent });
        }

        protected override void OnDropDownOpened(EventArgs e)
        {
            base.OnDropDownOpened(e);
            var popup = Template.FindName("PART_Popup", this) as Popup;
            var frame = popup == null ? null : popup.Child as FrameworkElement;
            if (frame != null) frame.MinWidth = Math.Max(ActualWidth, DropDownWidth);
        }
    }

    sealed class TextField : TextBox
    {
        internal TextField()
        {
            SetResourceReference(StyleProperty, typeof(TextBox));
            VerticalAlignment = VerticalAlignment.Center;
            VerticalContentAlignment = VerticalAlignment.Center;
        }
    }

    // A whole-number field with small up and down arrows; the arrow keys step the value as well.
    sealed class NumberField : Grid
    {
        readonly TextField box = new TextField { Padding = new Thickness(8, 0, 30, 0) };
        int value;
        internal int Minimum = 0, Maximum = 9999;
        internal event EventHandler ValueChanged;

        internal NumberField()
        {
            box.Text = "0";
            Children.Add(box);
            var arrows = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 3, 0) };
            arrows.Children.Add(Arrow(true));
            arrows.Children.Add(Arrow(false));
            Children.Add(arrows);
            box.PreviewTextInput += (s, e) => { foreach (char c in e.Text) if (!Char.IsDigit(c)) { e.Handled = true; return; } };
            DataObject.AddPastingHandler(box, (s, e) => {
                var pasted = e.DataObject.GetData(typeof(string)) as string;
                int parsed;
                if (pasted == null || !Int32.TryParse(pasted, out parsed)) e.CancelCommand();
            });
            box.PreviewKeyDown += (s, e) => {
                if (e.Key == Key.Up || e.Key == Key.Down) { e.Handled = true; Step(e.Key == Key.Up ? 1 : -1); }
            };
            box.TextChanged += (s, e) => {
                int parsed;
                if (Int32.TryParse(box.Text, out parsed) && parsed >= Minimum && parsed <= Maximum) Set(parsed, false);
            };
            box.LostKeyboardFocus += (s, e) => box.Text = value.ToString(CultureInfo.InvariantCulture);
        }

        internal string Caption { set { Ui.Name(box, value); } }

        Border Arrow(bool up)
        {
            var face = new Border { Width = 24, Height = 13, CornerRadius = new CornerRadius(3), Background = Brushes.Transparent, Cursor = Cursors.Hand };
            var chevron = new System.Windows.Shapes.Path {
                Data = Geometry.Parse(up ? "M0,3.5 L3.5,0 L7,3.5" : "M0,0 L3.5,3.5 L7,0"), Stroke = WindowsTheme.Muted, StrokeThickness = 1.3,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
            face.Child = chevron;
            face.MouseEnter += (s, e) => { face.Background = WindowsTheme.RowHover; chevron.Stroke = WindowsTheme.Text; };
            face.MouseLeave += (s, e) => { face.Background = Brushes.Transparent; chevron.Stroke = WindowsTheme.Muted; };
            face.MouseLeftButtonDown += (s, e) => { e.Handled = true; Step(up ? 1 : -1); };
            return face;
        }

        internal int Value { get { return value; } set { Set(value, true); } }

        void Set(int number, bool text)
        {
            number = Math.Max(Minimum, Math.Min(Maximum, number));
            string shown = number.ToString(CultureInfo.InvariantCulture);
            if (text && box.Text != shown) box.Text = shown;
            if (number == value) return;
            value = number;
            if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
        }

        void Step(int direction) { Set(value + direction, true); box.CaretIndex = box.Text.Length; }
    }

    sealed class WallpaperTile : FrameworkElement
    {
        ImageSource preview;
        bool selected, pressed;
        readonly bool random;
        internal readonly string Title;
        internal event EventHandler Click;

        internal WallpaperTile(string title, bool random)
        {
            this.random = random;
            Title = title;
            Ui.Name(this, title);
            Height = 138;
            Margin = new Thickness(4);
            Focusable = true;
            Cursor = Cursors.Hand;
            SetResourceReference(FocusVisualStyleProperty, "Focus");
        }

        internal bool IsSelected { get { return selected; } set { selected = value; InvalidateVisual(); } }
        internal void SetPreview(ImageSource image) { preview = image; InvalidateVisual(); }

        protected override void OnMouseEnter(MouseEventArgs e) { base.OnMouseEnter(e); InvalidateVisual(); }
        protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); pressed = false; InvalidateVisual(); }
        protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) { base.OnGotKeyboardFocus(e); InvalidateVisual(); }
        protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) { base.OnLostKeyboardFocus(e); InvalidateVisual(); }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { base.OnMouseLeftButtonDown(e); Focus(); pressed = true; e.Handled = true; }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (pressed) Raise();
            pressed = false;
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Key == Key.Enter || e.Key == Key.Space) { e.Handled = true; Raise(); }
        }
        void Raise() { var handler = Click; if (handler != null) handler(this, EventArgs.Empty); }

        protected override void OnRender(DrawingContext dc)
        {
            double width = ActualWidth, height = ActualHeight;
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, width, height));
            var caption = Ui.Text(this, Title, 12, selected ? WindowsTheme.Text : WindowsTheme.Muted, false, Math.Max(10, width - 4));
            caption.TextAlignment = TextAlignment.Center;
            double captionHeight = caption.Height + 12;
            var frame = new Rect(1.5, 1.5, Math.Max(1, width - 3), Math.Max(1, height - captionHeight - 2));
            var shape = Ui.Rounded(frame, 6);
            dc.DrawGeometry(WindowsTheme.Field, null, shape);
            if (preview != null)
            {
                dc.PushClip(shape);
                Ui.Cover(dc, preview, frame);
                dc.Pop();
            }
            else
            {
                var box = new Rect(frame.X + frame.Width / 2 - 12, frame.Y + frame.Height / 2 - 12, 24, 24);
                if (random) Glyphs.Draw(dc, '↻', box, WindowsTheme.Muted);
                else
                {
                    var pen = Ui.Line(WindowsTheme.Muted, 1.3);
                    dc.DrawRectangle(null, pen, new Rect(box.X, box.Y + 3, box.Width, box.Height - 6));
                    var hills = new StreamGeometry();
                    using (var g = hills.Open())
                    {
                        g.BeginFigure(new Point(box.X + 3, box.Bottom - 6), false, false);
                        g.LineTo(new Point(box.X + 10, box.Y + 12), true, true);
                        g.LineTo(new Point(box.X + 15, box.Y + 16), true, true);
                        g.LineTo(new Point(box.Right - 3, box.Bottom - 6), true, true);
                    }
                    dc.DrawGeometry(null, pen, hills);
                }
            }
            Brush edge = selected ? WindowsTheme.Accent : IsMouseOver || IsKeyboardFocused ? WindowsTheme.Muted : WindowsTheme.CardBorder;
            dc.DrawGeometry(null, new Pen(edge, selected ? 2.5 : 1), shape);
            if (selected)
            {
                const double size = 22;
                var badge = new Rect(frame.Right - size - 6, frame.Y + 6, size, size);
                dc.DrawEllipse(WindowsTheme.Accent, null, new Point(badge.X + size / 2, badge.Y + size / 2), size / 2, size / 2);
                Glyphs.Draw(dc, '✓', new Rect(badge.X + size * 0.2, badge.Y + size * 0.2, size * 0.6, size * 0.6), WindowsTheme.OnAccent);
            }
            dc.DrawText(caption, new Point(2, height - captionHeight + 6));
        }
    }

    // A program's logo from App\Assets\Apps; logos too dark for the dark theme have a "<name>.dark.png" twin.
    sealed class BrandIcon : FrameworkElement
    {
        readonly string root;
        ImageSource logo;
        string key;
        bool darkLogo;

        internal BrandIcon(string root)
        {
            this.root = root;
            Width = Height = 34;
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
            WindowsTheme.Changed += (s, e) => { if (darkLogo != WindowsTheme.Dark && key != null) Select(key); };
        }

        internal void Select(string value)
        {
            key = value;
            darkLogo = WindowsTheme.Dark;
            logo = null;
            if (!String.IsNullOrEmpty(key))
            {
                string folder = Path.Combine(root, "Assets", "Apps");
                if (darkLogo) logo = Read(Path.Combine(folder, key + ".dark.png"));
                if (logo == null) logo = Read(Path.Combine(folder, key + ".png"));
            }
            InvalidateVisual();
        }

        static ImageSource Read(string path)
        {
            if (!File.Exists(path)) return null;
            try { using (var data = File.OpenRead(path)) return Ui.Picture(data, (int)Math.Round(68 * Ui.Scale)); }
            catch (Exception) { return null; } // a broken or locked file shows the placeholder
        }

        protected override void OnRender(DrawingContext dc)
        {
            double width = ActualWidth, height = ActualHeight;
            if (logo == null)
            {
                var pen = new Pen(WindowsTheme.Muted, 1.5);
                double x = width * 0.28, y = height * 0.3, w = width * 0.44, h = height * 0.32;
                dc.DrawRectangle(null, pen, new Rect(x, y, w, h));
                dc.DrawLine(pen, new Point(width * 0.4, y + h + height * 0.1), new Point(width * 0.6, y + h + height * 0.1));
                return;
            }
            // The logo alone, without a tile; keep its proportions inside the square.
            double inset = width * 0.06, box = width - inset * 2;
            double scale = Math.Min(box / logo.Width, box / logo.Height);
            double logoWidth = logo.Width * scale, logoHeight = logo.Height * scale;
            dc.DrawImage(logo, new Rect((width - logoWidth) / 2, (height - logoHeight) / 2, logoWidth, logoHeight));
        }
    }
}
