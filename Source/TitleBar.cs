using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;

namespace WindowsFreshStart
{
    // The window draws its own title bar: the sidebar reaches the top edge and the app name is not shown twice.
    // The top strip still drags, double-click maximises, and Alt+Space opens the system menu.
    static class TitleBar
    {
        internal const double Height = 32;

        internal static void Extend(Window window, Grid root)
        {
            WindowChrome.SetWindowChrome(window, new WindowChrome
            {
                CaptionHeight = Height,
                ResizeBorderThickness = SystemParameters.WindowResizeBorderThickness,
                GlassFrameThickness = new Thickness(1),   // keeps the Windows shadow and rounded corners
                CornerRadius = new CornerRadius(0),
                UseAeroCaptionButtons = false
            });
            // A maximised window reaches past the screen by its resize border: keep the content on screen.
            window.StateChanged += (s, e) => Fit(window, root);
            Fit(window, root);
        }

        static void Fit(Window window, Grid root)
        {
            var edge = SystemParameters.WindowResizeBorderThickness;
            root.Margin = window.WindowState == WindowState.Maximized ? new Thickness(edge.Left + 4, edge.Top + 4, edge.Right + 4, edge.Bottom + 4) : new Thickness(0);
        }

        // Minimise, maximise/restore and close, placed in the top right corner of the given grid.
        internal static FrameworkElement Buttons(Window window)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
            panel.Children.Add(new CaptionButton(window, "", false, () => window.WindowState = WindowState.Minimized, L.T("Свернуть", "Minimize")));
            var maximize = new CaptionButton(window, "", false, () =>
                window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized, L.T("Развернуть", "Maximize"));
            Action glyph = () => maximize.Glyph = window.WindowState == WindowState.Maximized ? "" : "";
            window.StateChanged += (s, e) => glyph();
            glyph();
            panel.Children.Add(maximize);
            panel.Children.Add(new CaptionButton(window, "", true, window.Close, L.T("Закрыть", "Close")));
            return panel;
        }
    }

    sealed class CaptionButton : Border
    {
        static readonly SolidColorBrush CloseHover = new SolidColorBrush(Color.FromRgb(196, 43, 28));
        static readonly SolidColorBrush ClosePressed = new SolidColorBrush(Color.FromRgb(200, 64, 49));
        readonly Window window;
        readonly bool close;
        readonly Action action;
        readonly TextBlock mark = new TextBlock { FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 10,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        bool pressed;

        internal string Glyph { set { mark.Text = value; } }

        internal CaptionButton(Window window, string glyph, bool close, Action action, string name)
        {
            this.window = window;
            this.close = close;
            this.action = action;
            Width = 46;
            Height = TitleBar.Height;
            Background = Brushes.Transparent;
            mark.Text = glyph;
            Child = mark;
            System.Windows.Automation.AutomationProperties.SetName(this, name);
            WindowChrome.SetIsHitTestVisibleInChrome(this, true);
            window.Activated += (s, e) => Paint();
            window.Deactivated += (s, e) => Paint();
            WindowsTheme.Changed += (s, e) => Paint();
            Paint();
        }

        void Paint()
        {
            bool hot = IsMouseOver;
            if (close && hot) Background = pressed ? ClosePressed : CloseHover;
            else if (hot) Background = pressed ? WindowsTheme.NavSelected : WindowsTheme.NavHover;
            else Background = Brushes.Transparent;
            mark.Foreground = close && hot ? Brushes.White : window.IsActive ? WindowsTheme.Text : WindowsTheme.Muted;
        }

        protected override void OnMouseEnter(MouseEventArgs e) { base.OnMouseEnter(e); Paint(); }
        protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); pressed = false; Paint(); }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { base.OnMouseLeftButtonDown(e); pressed = true; CaptureMouse(); Paint(); e.Handled = true; }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            bool fire = pressed && IsMouseOver;
            pressed = false;
            ReleaseMouseCapture();
            Paint();
            e.Handled = true;
            if (fire) action();
        }
    }
}
