using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace WindowsFreshStart
{
    // Colours of the interface. Every brush is one shared, unfrozen object: a theme change only updates its colour,
    // so everything that paints with it (templates and custom drawing alike) follows without being rebuilt.
    static class WindowsTheme
    {
        internal static bool Dark;
        internal static bool HighContrast;
        internal static bool Locked; // preview screenshots pin a theme
        internal static event EventHandler Changed;
        static void Raise() { var handler = Changed; if (handler != null) handler(null, EventArgs.Empty); }
        // Brand blue shared by the buttons and the app icon; the same in both themes, white text on it.
        internal static readonly Color Brand = Color.FromRgb(56, 144, 235);

        static readonly Dictionary<string, SolidColorBrush> brushes = new Dictionary<string, SolidColorBrush>();
        static SolidColorBrush Make(string key) { var brush = new SolidColorBrush(); brushes.Add(key, brush); return brush; }

        internal static readonly SolidColorBrush Background = Make("Background"), Sidebar = Make("Sidebar"), Surface = Make("Surface"),
            CardBorder = Make("CardBorder"), Divider = Make("Divider"), RowHover = Make("RowHover"), NavHover = Make("NavHover"),
            NavSelected = Make("NavSelected"), Field = Make("Field"), FieldHover = Make("FieldHover"), FieldBorder = Make("FieldBorder"),
            Text = Make("Text"), Muted = Make("Muted"), Track = Make("Track"), ButtonFace = Make("ButtonFace"), ButtonHover = Make("ButtonHover"),
            ButtonPressed = Make("ButtonPressed"), ButtonDisabled = Make("ButtonDisabled"), ButtonBorder = Make("ButtonBorder"),
            Success = Make("Success"), Warning = Make("Warning"), Danger = Make("Danger"), Accent = Make("Accent"), AccentHover = Make("AccentHover"),
            AccentPressed = Make("AccentPressed"), AccentText = Make("AccentText"), OnAccent = Make("OnAccent"),
            SuccessSoft = Make("SuccessSoft"), WarningSoft = Make("WarningSoft"), DangerSoft = Make("DangerSoft"), AccentSoft = Make("AccentSoft"),
            MutedSoft = Make("MutedSoft");

        static Color Rgb(int r, int g, int b) { return Color.FromRgb((byte)r, (byte)g, (byte)b); }
        static Color Pick(Color light, Color dark, Color contrast) { return HighContrast ? contrast : Dark ? dark : light; }

        internal static void Update()
        {
            Background.Color = Pick(Rgb(243, 243, 243), Rgb(32, 32, 32), SystemColors.WindowColor);
            Sidebar.Color = Pick(Rgb(235, 238, 242), Rgb(26, 26, 26), SystemColors.WindowColor);
            Surface.Color = Pick(Rgb(252, 252, 252), Rgb(43, 43, 43), SystemColors.WindowColor);
            CardBorder.Color = Pick(Rgb(226, 226, 226), Rgb(58, 58, 58), SystemColors.WindowTextColor);
            Divider.Color = Pick(Rgb(236, 236, 236), Rgb(52, 52, 52), SystemColors.GrayTextColor);
            RowHover.Color = Pick(Rgb(244, 246, 249), Rgb(52, 52, 52), SystemColors.ControlColor);
            NavHover.Color = Pick(Rgb(225, 229, 235), Rgb(40, 40, 40), SystemColors.ControlColor);
            NavSelected.Color = Pick(Rgb(218, 224, 232), Rgb(48, 48, 48), SystemColors.HighlightColor);
            Field.Color = Pick(Colors.White, Rgb(50, 50, 50), SystemColors.WindowColor);
            FieldHover.Color = Pick(Rgb(246, 246, 246), Rgb(58, 58, 58), SystemColors.WindowColor);
            FieldBorder.Color = Pick(Rgb(200, 200, 200), Rgb(80, 80, 80), SystemColors.WindowTextColor);
            Text.Color = Pick(Rgb(27, 27, 27), Rgb(242, 242, 242), SystemColors.WindowTextColor);
            Muted.Color = Pick(Rgb(98, 98, 98), Rgb(170, 170, 170), SystemColors.GrayTextColor);
            Track.Color = Pick(Rgb(222, 222, 222), Rgb(64, 64, 64), SystemColors.ControlColor);
            ButtonFace.Color = Pick(Rgb(251, 251, 251), Rgb(55, 55, 55), SystemColors.ControlColor);
            ButtonHover.Color = Pick(Rgb(244, 244, 244), Rgb(62, 62, 62), SystemColors.ControlColor);
            ButtonPressed.Color = Pick(Rgb(236, 236, 236), Rgb(48, 48, 48), SystemColors.ControlColor);
            ButtonDisabled.Color = Pick(Rgb(240, 240, 240), Rgb(46, 46, 46), SystemColors.ControlColor);
            ButtonBorder.Color = Pick(Rgb(216, 216, 216), Rgb(72, 72, 72), SystemColors.WindowTextColor);
            Success.Color = Pick(Rgb(15, 123, 15), Rgb(108, 203, 95), SystemColors.WindowTextColor);
            Warning.Color = Pick(Rgb(157, 93, 0), Rgb(252, 206, 80), SystemColors.WindowTextColor);
            Danger.Color = Pick(Rgb(196, 43, 28), Rgb(255, 153, 164), SystemColors.WindowTextColor);
            Accent.Color = HighContrast ? SystemColors.HighlightColor : Brand;
            AccentHover.Color = HighContrast ? SystemColors.HighlightColor : Dark ? Blend(Colors.White, Brand, 0.14f) : Blend(Colors.Black, Brand, 0.14f);
            AccentPressed.Color = HighContrast ? SystemColors.HighlightColor : Blend(Colors.Black, Brand, 0.2f);
            // Blue for text and thin lines on the dark background, where the brand blue itself is too dim to read.
            AccentText.Color = HighContrast ? SystemColors.HighlightColor : Dark ? Blend(Colors.White, Brand, 0.3f) : Blend(Colors.Black, Brand, 0.12f);
            OnAccent.Color = HighContrast ? SystemColors.HighlightTextColor : Colors.White;
            // Tinted backgrounds of the status chips.
            float tint = Dark ? 0.18f : 0.12f;
            SuccessSoft.Color = Blend(Success.Color, Surface.Color, tint);
            WarningSoft.Color = Blend(Warning.Color, Surface.Color, tint);
            DangerSoft.Color = Blend(Danger.Color, Surface.Color, tint);
            AccentSoft.Color = Blend(AccentText.Color, Surface.Color, tint);
            MutedSoft.Color = Blend(Muted.Color, Surface.Color, tint);
            Publish();
        }

        static ResourceDictionary published;

        // WPF freezes brushes kept in a resource dictionary, so the templates get frozen copies, replaced on every theme change
        // ({DynamicResource} follows the replacement). Code paints with the live brushes above.
        static void Publish()
        {
            if (published == null) return;
            foreach (var pair in brushes)
            {
                var copy = new SolidColorBrush(pair.Value.Color);
                copy.Freeze();
                published[pair.Key] = copy;
            }
        }

        internal static Color Blend(Color top, Color bottom, float amount)
        {
            return Color.FromRgb(
                (byte)Math.Round(bottom.R + (top.R - bottom.R) * amount),
                (byte)Math.Round(bottom.G + (top.G - bottom.G) * amount),
                (byte)Math.Round(bottom.B + (top.B - bottom.B) * amount));
        }

        // The brushes under their names, for {DynamicResource Name} in the control templates.
        internal static void Install(ResourceDictionary resources)
        {
            published = resources;
            Publish();
        }

        // Returns true when anything changed since the last read.
        internal static bool Read()
        {
            if (Locked) return false;
            bool dark = Dark, contrast = HighContrast;
            HighContrast = SystemParameters.HighContrast;
            Dark = false;
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    Dark = !HighContrast && key != null && Object.Equals(key.GetValue("AppsUseLightTheme", 1), 0);
            }
            catch (System.Security.SecurityException) { }
            catch (UnauthorizedAccessException) { }
            bool changed = dark != Dark || contrast != HighContrast || Background.Color.A == 0;
            if (changed) { Update(); Raise(); }
            return changed;
        }

        // Pins a theme for preview screenshots.
        internal static void Lock(bool dark)
        {
            Locked = true;
            HighContrast = false;
            Dark = dark;
            Update();
            Raise();
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        static int Win32(Color color) { return color.R | color.G << 8 | color.B << 16; }

        // Title bar in the theme's colours, rounded corners (Windows 11).
        internal static void Frame(Window window)
        {
            var handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero) return;
            try
            {
                int enabled = Dark ? 1 : 0;
                DwmSetWindowAttribute(handle, 20, ref enabled, sizeof(int));
                int caption = HighContrast ? -1 : Win32(Background.Color);
                DwmSetWindowAttribute(handle, 35, ref caption, sizeof(int));
                int text = HighContrast ? -1 : Win32(Text.Color);
                DwmSetWindowAttribute(handle, 36, ref text, sizeof(int));
                int corners = 2;
                DwmSetWindowAttribute(handle, 33, ref corners, sizeof(int));
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
        }
    }
}
