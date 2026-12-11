using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;


namespace WindowsFreshStart
{
    static class DesktopOptions
    {
        const uint PersistAndNotify = 3;
        const uint StickyShortcut = 4;
        const uint GetStickyKeys = 0x003A, SetStickyKeys = 0x003B;
        const uint GetAnimation = 0x1042, SetAnimation = 0x1043;

        [StructLayout(LayoutKind.Sequential)]
        struct StickyKeys
        {
            internal uint Size, Flags;
        }

        [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
        static extern bool Sticky(uint action, uint size, ref StickyKeys value, uint flags);
        [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
        static extern bool ReadAnimation(uint action, uint size, out int value, uint flags);
        [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
        static extern bool WriteAnimation(uint action, uint size, IntPtr value, uint flags);

        // value is "Вкл" or "Откл": animation on/off, or the five-Shift sticky keys shortcut on/off.
        internal static Outcome Configure(string id, bool apply, string value)
        {
            bool wanted = value == "Вкл";
            bool success;
            if (id == "U19")
            {
                int enabled;
                success = ReadAnimation(GetAnimation, 0, out enabled, 0);
                if (success && (enabled != 0) == wanted) return new Outcome { Code = Runner.Already };
                if (success && apply) success = WriteAnimation(SetAnimation, 0, new IntPtr(wanted ? 1 : 0), PersistAndNotify);
            }
            else
            {
                var state = new StickyKeys { Size = (uint)Marshal.SizeOf(typeof(StickyKeys)) };
                success = Sticky(GetStickyKeys, state.Size, ref state, 0);
                if (success && ((state.Flags & StickyShortcut) != 0) == wanted) return new Outcome { Code = Runner.Already };
                if (success && apply)
                {
                    if (wanted) state.Flags |= StickyShortcut; else state.Flags &= ~StickyShortcut;
                    success = Sticky(SetStickyKeys, state.Size, ref state, PersistAndNotify);
                }
            }

            return success ? new Outcome { Code = Runner.Ready } :
                new Outcome { Code = 1, Error = new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()).Message };
        }
    }
}
