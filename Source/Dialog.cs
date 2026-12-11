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
    sealed class Dialog : Window
    {
        internal string Result;
        internal readonly Grid Root = new Grid();

        internal Dialog(Window owner, string title, double width, double height)
        {
            Title = title;
            if (owner != null && owner.IsLoaded) { Owner = owner; WindowStartupLocation = WindowStartupLocation.CenterOwner; }
            else WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.CanResize;
            MinWidth = 420;
            MinHeight = 260;
            Icon = AppLogo.Source;
            Background = WindowsTheme.Background;
            Ui.Prepare(this);
            // The size is the content's; afterwards the window may be resized freely.
            Root.Width = width;
            Root.Height = height;
            Root.Background = WindowsTheme.Background;
            Content = Root;
            SizeToContent = SizeToContent.WidthAndHeight;
            ContentRendered += (s, e) => {
                if (SizeToContent == SizeToContent.Manual) return;
                SizeToContent = SizeToContent.Manual;
                Root.Width = Double.NaN;
                Root.Height = Double.NaN;
            };
            SourceInitialized += (s, e) => WindowsTheme.Frame(this);
        }

        internal ActionButton Button(string text, string result, bool primary)
        {
            var button = new ActionButton { Text = text, Primary = primary };
            button.Click += (s, e) => { Result = result; Close(); };
            return button;
        }
    }

}
