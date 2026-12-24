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
    static class Ui
    {
        internal static float Scale = 1f; // screen pixels per DIP, for decoding pictures at the size they are shown
        internal static readonly FontFamily Family = new FontFamily("Segoe UI");
        static readonly Typeface regular = new Typeface(Family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        static readonly Typeface semibold = new Typeface(Family, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

        // The WPF application with the wizard's styles; created on first use.
        internal static void EnsureApplication()
        {
            if (Application.Current == null) new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var resources = Application.Current.Resources;
            if (resources.Contains("Primary")) return;
            WindowsTheme.Read();
            Styles.Install(resources);
        }

        internal static void Prepare(FrameworkElement root)
        {
            TextOptions.SetTextFormattingMode(root, TextFormattingMode.Display);
            root.UseLayoutRounding = true;
            root.SnapsToDevicePixels = true;
            TextElement.SetFontFamily(root, Family);
            TextElement.SetFontSize(root, Styles.Body);
            TextElement.SetForeground(root, WindowsTheme.Text);
        }

        internal static FormattedText Text(Visual owner, string text, double size, Brush brush, bool bold = false, double width = 0, int lines = 1)
        {
            var formatted = new FormattedText(text ?? "", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, bold ? semibold : regular, size, brush,
                null, TextFormattingMode.Display, Scale); // the process is system-DPI aware: one scale for every window
            if (width > 0)
            {
                formatted.MaxTextWidth = width;
                formatted.MaxLineCount = lines;
                formatted.Trimming = TextTrimming.CharacterEllipsis;
            }
            return formatted;
        }

        internal static TextBlock Label(string text, double size = Styles.Body, Brush brush = null, bool bold = false)
        {
            var label = new TextBlock { Text = text ?? "", FontSize = size, TextWrapping = TextWrapping.Wrap };
            if (brush != null) label.Foreground = brush;
            if (bold) label.FontWeight = FontWeights.SemiBold;
            return label;
        }

        internal static void Tip(DependencyObject element, string text)
        {
            if (String.IsNullOrEmpty(text)) { element.ClearValue(FrameworkElement.ToolTipProperty); return; }
            element.SetValue(FrameworkElement.ToolTipProperty, text);
            ToolTipService.SetInitialShowDelay(element, 400);
            ToolTipService.SetShowDuration(element, 20000);
            ToolTipService.SetShowOnDisabled(element, true);
        }

        internal static string TipOf(DependencyObject element) { return element.GetValue(FrameworkElement.ToolTipProperty) as string; }

        internal static StreamGeometry Rounded(Rect r, double radius)
        {
            var geometry = new StreamGeometry();
            radius = Math.Max(0, Math.Min(radius, Math.Min(r.Width, r.Height) / 2));
            using (var g = geometry.Open())
            {
                var corner = new Size(radius, radius);
                g.BeginFigure(new Point(r.Left + radius, r.Top), true, true);
                g.LineTo(new Point(r.Right - radius, r.Top), true, false);
                g.ArcTo(new Point(r.Right, r.Top + radius), corner, 0, false, SweepDirection.Clockwise, true, false);
                g.LineTo(new Point(r.Right, r.Bottom - radius), true, false);
                g.ArcTo(new Point(r.Right - radius, r.Bottom), corner, 0, false, SweepDirection.Clockwise, true, false);
                g.LineTo(new Point(r.Left + radius, r.Bottom), true, false);
                g.ArcTo(new Point(r.Left, r.Bottom - radius), corner, 0, false, SweepDirection.Clockwise, true, false);
                g.LineTo(new Point(r.Left, r.Top + radius), true, false);
                g.ArcTo(new Point(r.Left + radius, r.Top), corner, 0, false, SweepDirection.Clockwise, true, false);
            }
            geometry.Freeze();
            return geometry;
        }

        internal static Pen Line(Brush brush, double thickness)
        {
            return new Pen(brush, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        }

        // Runs queued work (layout, rendering, loaded pictures) before the preview takes a picture.
        internal static void DoEvents()
        {
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background, new Action(delegate { }));
        }

        // Pictures decoded on any thread, frozen so the window can show them.
        internal static BitmapSource Picture(Stream data, int width)
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            if (width > 0) image.DecodePixelWidth = width;
            image.StreamSource = data;
            image.EndInit();
            image.Freeze();
            return image;
        }

        internal static void Cover(DrawingContext dc, ImageSource image, Rect frame)
        {
            double scale = Math.Max(frame.Width / image.Width, frame.Height / image.Height);
            double w = image.Width * scale, h = image.Height * scale;
            dc.DrawImage(image, new Rect(frame.X + (frame.Width - w) / 2, frame.Y + (frame.Height - h) / 2, w, h));
        }

        internal static void Name(DependencyObject element, string name) { System.Windows.Automation.AutomationProperties.SetName(element, name ?? ""); }
    }

    // Line glyphs drawn on a 16-unit grid, the same in buttons, badges and tiles.
    static class Glyphs
    {
        internal static bool Has(string text) { return text.Length > 0 && "←→↗↓✓↻".IndexOf(text[0]) >= 0; }

        internal static void Draw(DrawingContext dc, char mark, Rect box, Brush brush)
        {
            dc.PushTransform(new TranslateTransform(box.X, box.Y));
            dc.PushTransform(new ScaleTransform(box.Width / 16, box.Height / 16));
            var pen = Ui.Line(brush, 1.6);
            if (mark == '↓')
            {
                dc.DrawLine(pen, new Point(8, 2), new Point(8, 10));
                Lines(dc, pen, 5, 7, 8, 10, 11, 7);
                Lines(dc, pen, 3, 11, 3, 14, 13, 14, 13, 11);
            }
            else if (mark == '↗')
            {
                dc.DrawLine(pen, new Point(4, 12), new Point(12, 4));
                Lines(dc, pen, 7, 4, 12, 4, 12, 9);
            }
            else if (mark == '✓') Lines(dc, pen, 3, 8.5, 6.5, 12, 13, 4.5);
            else if (mark == '↻')
            {
                // Clockwise arc with a gap at the upper right; the filled head sits on the arc's end along its tangent.
                const double radius = 5.3, cx = 8, cy = 8.4, start = -10, sweep = 280;
                double a = start * Math.PI / 180, end = (start + sweep) * Math.PI / 180;
                var arc = new StreamGeometry();
                using (var g = arc.Open())
                {
                    g.BeginFigure(new Point(cx + radius * Math.Cos(a), cy + radius * Math.Sin(a)), false, false);
                    g.ArcTo(new Point(cx + radius * Math.Cos(end), cy + radius * Math.Sin(end)), new Size(radius, radius), 0, true, SweepDirection.Clockwise, true, false);
                }
                dc.DrawGeometry(null, pen, arc);
                double px = cx + radius * Math.Cos(end), py = cy + radius * Math.Sin(end);
                double dx = -Math.Sin(end), dy = Math.Cos(end), nx = -dy, ny = dx;
                const double length = 3.6, half = 2.6, back = 0.8;
                var head = new StreamGeometry();
                using (var g = head.Open())
                {
                    g.BeginFigure(new Point(px + dx * (length - back), py + dy * (length - back)), true, true);
                    g.LineTo(new Point(px - dx * back + nx * half, py - dy * back + ny * half), true, false);
                    g.LineTo(new Point(px - dx * back - nx * half, py - dy * back - ny * half), true, false);
                }
                dc.DrawGeometry(brush, null, head);
            }
            else
            {
                double tip = mark == '←' ? 3 : 13;
                dc.DrawLine(pen, new Point(3, 8), new Point(13, 8));
                Lines(dc, pen, 8, 3, tip, 8, 8, 13);
            }
            dc.Pop();
            dc.Pop();
        }

        static void Lines(DrawingContext dc, Pen pen, params double[] xy)
        {
            var path = new StreamGeometry();
            using (var g = path.Open())
            {
                g.BeginFigure(new Point(xy[0], xy[1]), false, false);
                for (int i = 2; i < xy.Length; i += 2) g.LineTo(new Point(xy[i], xy[i + 1]), true, true);
            }
            dc.DrawGeometry(null, pen, path);
        }
    }

    // A glyph in the text colour of whatever holds it (a button turns it grey when disabled).
    sealed class GlyphView : FrameworkElement
    {
        internal static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(typeof(GlyphView),
            new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));
        readonly char mark;
        internal GlyphView(char mark, double size) { this.mark = mark; Width = Height = size; }
        protected override void OnRender(DrawingContext dc)
        {
            Glyphs.Draw(dc, mark, new Rect(0, 0, ActualWidth, ActualHeight), (Brush)GetValue(ForegroundProperty));
        }
    }

    sealed class ActionButton : Button
    {
        string text = "";
        bool primary;

        internal ActionButton()
        {
            SetResourceReference(StyleProperty, typeof(Button));
            VerticalAlignment = VerticalAlignment.Center;
        }

        internal string Text
        {
            get { return text; }
            set
            {
                text = value ?? "";
                bool glyph = Glyphs.Has(text);
                string label = glyph ? text.Substring(1).TrimStart() : text;
                Ui.Name(this, label);
                if (!glyph) { Content = new TextBlock { Text = label }; return; }
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                row.Children.Add(new GlyphView(text[0], 16) { VerticalAlignment = VerticalAlignment.Center });
                if (label.Length != 0) row.Children.Add(new TextBlock { Text = label, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
                Content = row;
            }
        }

        internal bool Primary
        {
            get { return primary; }
            set
            {
                primary = value;
                if (value) SetResourceReference(StyleProperty, "Primary");
                else SetResourceReference(StyleProperty, typeof(Button));
            }
        }
    }

    // On/off switch in the Windows 11 look; its Content is the word beside it ("Сейчас вкл.", "Станет откл.").
    sealed class ToggleSwitch : CheckBox
    {
        internal event EventHandler Toggled;
        internal ToggleSwitch()
        {
            SetResourceReference(StyleProperty, "Toggle");
            VerticalAlignment = VerticalAlignment.Center;
        }
        internal bool On { get { return IsChecked == true; } set { IsChecked = value; } }
        protected override void OnChecked(RoutedEventArgs e) { base.OnChecked(e); Raise(); }
        protected override void OnUnchecked(RoutedEventArgs e) { base.OnUnchecked(e); Raise(); }
        void Raise() { var handler = Toggled; if (handler != null) handler(this, EventArgs.Empty); }
    }

    sealed class CheckMark : CheckBox
    {
        internal event EventHandler CheckedChanged;
        internal CheckMark()
        {
            SetResourceReference(StyleProperty, typeof(CheckBox));
            VerticalAlignment = VerticalAlignment.Center;
        }
        internal new bool Checked { get { return IsChecked == true; } set { IsChecked = value; } }
        internal string Text { set { Content = value; } }
        protected override void OnChecked(RoutedEventArgs e) { base.OnChecked(e); Raise(); }
        protected override void OnUnchecked(RoutedEventArgs e) { base.OnUnchecked(e); Raise(); }
        void Raise() { var handler = CheckedChanged; if (handler != null) handler(this, EventArgs.Empty); }
    }

}
