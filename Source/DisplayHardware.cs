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
    sealed class DisplayInfo
    {
        internal string Device;
        internal string Name;
        internal string Number;
        internal DRect Bounds;
        internal bool Primary;
        internal int Refresh;
        public override string ToString() { return Number + " · " + Name; }
    }

    sealed class DisplayModeRejectedException : InvalidOperationException
    {
        internal DisplayModeRejectedException(string message) : base(message) {}
    }

    static class DisplayHardware
    {
        static bool Anonymous { get { return Environment.GetEnvironmentVariable("FRESHSTART_PREVIEW_ANONYMOUS") == "1"; } }

        const int Attached = 1, Primary = 4, Mirroring = 8;
        const int Position = 0x20;
        const int DisplayFrequency = 0x400000;
        const int Stage = 0x10000001, SetPrimary = 0x10, Test = 2;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct Device
        {
            internal int Size;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] internal string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] internal string Description;
            internal int State;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] internal string Id;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] internal string RegistryKey;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct Mode
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] internal string Name;
            internal short SpecVersion, DriverVersion, Size, Extra;
            internal int Fields;
            internal int X, Y, Orientation, FixedOutput;
            internal short Color, Duplex, YResolution, Options, Collate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] internal string Form;
            internal short LogPixels;
            internal int Bits, Width, Height, Flags, Frequency;
            internal int IcmMethod, IcmIntent, MediaType, DitherType, Reserved1, Reserved2, PanningWidth, PanningHeight;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern bool EnumDisplayDevices(string name, int index, ref Device device, int flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern bool EnumDisplaySettings(string name, int index, ref Mode mode);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern int ChangeDisplaySettingsEx(string name, ref Mode mode, IntPtr hwnd, int flags, IntPtr param);
        [DllImport("user32.dll", EntryPoint = "ChangeDisplaySettingsExW", CharSet = CharSet.Unicode)]
        static extern int CommitDisplaySettings(string name, IntPtr mode, IntPtr hwnd, int flags, IntPtr param);

        static Device NewDevice()
        {
            return new Device { Size = Marshal.SizeOf(typeof(Device)) };
        }

        static bool ReadMode(string name, out Mode mode)
        {
            mode = new Mode { Size = (short)Marshal.SizeOf(typeof(Mode)) };
            return EnumDisplaySettings(name, -1, ref mode);
        }

        internal static string Graphics()
        {
            var physical = new List<string>();
            var fallback = new List<string>();
            var adapter = NewDevice();
            for (int i = 0; EnumDisplayDevices(null, i, ref adapter, 0); i++, adapter = NewDevice())
            {
                if ((adapter.State & Mirroring) != 0 || String.IsNullOrWhiteSpace(adapter.Description)) continue;
                if ((adapter.Id ?? "").StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase) &&
                    adapter.Description.IndexOf("Basic Display", StringComparison.OrdinalIgnoreCase) < 0 &&
                    adapter.Description.IndexOf("Базовый видеоадаптер", StringComparison.OrdinalIgnoreCase) < 0) physical.Add(adapter.Description);
                else if ((adapter.State & Attached) != 0) fallback.Add(adapter.Description);
            }
            if (physical.Count != 0) return L.T("Видеокарта: ", "Graphics card: ") + String.Join(", ", physical.Distinct());
            return fallback.Count == 0 ? L.T("Модель видеокарты не обнаружена.", "No graphics card found.") :
                L.T("Модель видеокарты не определена. Активный адаптер: ", "Graphics card model unknown. Active adapter: ") + String.Join(", ", fallback.Distinct());
        }

        internal static List<DisplayInfo> Read()
        {
            var displays = new List<DisplayInfo>();
            var adapter = NewDevice();
            for (int i = 0; EnumDisplayDevices(null, i, ref adapter, 0); i++, adapter = NewDevice())
            {
                if ((adapter.State & Attached) == 0 || (adapter.State & Mirroring) != 0) continue;
                Mode current;
                if (!ReadMode(adapter.Name, out current) || current.Width <= 0 || current.Height <= 0) continue;
                string number = (displays.Count + 1).ToString(CultureInfo.InvariantCulture);
                var monitor = NewDevice();
                string name = null;
                for (int j = 0; EnumDisplayDevices(adapter.Name, j, ref monitor, 1); j++, monitor = NewDevice())
                {
                    if ((monitor.State & Attached) == 0) continue;
                    name = ReadMonitorName(monitor.Id) ?? monitor.Description;
                    break;
                }
                if (Anonymous) name = null;   // screenshots for the documentation show no real hardware names
                displays.Add(new DisplayInfo {
                    Device = adapter.Name, Name = String.IsNullOrWhiteSpace(name) || name.StartsWith("Generic", StringComparison.OrdinalIgnoreCase) ?
                        L.T("Монитор ", "Display ") + number : name, Number = number,
                    Bounds = new DRect(current.X, current.Y, current.Width, current.Height),
                    Primary = (adapter.State & Primary) != 0, Refresh = current.Frequency
                });
            }
            return displays;
        }

        static string ReadMonitorName(string devicePath)
        {
            string[] path = (devicePath ?? "").Split('#');
            if (path.Length < 4 || !path[0].EndsWith("DISPLAY", StringComparison.OrdinalIgnoreCase)) return null;
            try
            {
                using (var entry = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\DISPLAY\" +
                    path[1] + "\\" + path[2] + @"\Device Parameters"))
                {
                    var edid = entry == null ? null : entry.GetValue("EDID") as byte[];
                    if (edid == null || edid.Length < 128) return null;
                    for (int offset = 54; offset <= 108; offset += 18)
                    {
                        if (edid[offset] != 0 || edid[offset + 1] != 0 || edid[offset + 2] != 0 || edid[offset + 3] != 0xFC) continue;
                        var name = System.Text.Encoding.ASCII.GetString(edid, offset + 5, 13).Trim('\0', '\r', '\n', ' ');
                        if (!String.IsNullOrWhiteSpace(name)) return name;
                    }
                }
            }
            catch (System.Security.SecurityException) { }
            catch (UnauthorizedAccessException) { }
            return null;
        }

        internal static bool ValidLayout(IEnumerable<DRect> bounds)
        {
            var rects = bounds.ToArray();
            if (rects.Length == 0) return false;
            for (int i = 0; i < rects.Length; i++)
                for (int j = i + 1; j < rects.Length; j++)
                    if (rects[i].IntersectsWith(rects[j])) return false;
            var linked = new HashSet<int> { 0 };
            int count;
            do
            {
                count = linked.Count;
                for (int i = 0; i < rects.Length; i++)
                    if (!linked.Contains(i) && linked.Any(j => ShareEdge(rects[i], rects[j]))) linked.Add(i);
            } while (count != linked.Count);
            return linked.Count == rects.Length;
        }

        static bool ShareEdge(DRect a, DRect b)
        {
            bool y = Math.Max(a.Top, b.Top) < Math.Min(a.Bottom, b.Bottom);
            bool x = Math.Max(a.Left, b.Left) < Math.Min(a.Right, b.Right);
            return (y && (a.Left == b.Right || a.Right == b.Left)) || (x && (a.Top == b.Bottom || a.Bottom == b.Top));
        }

        internal static int MaximumRefresh(DisplayInfo device)
        {
            Mode current;
            if (!ReadMode(device.Device, out current)) return device.Refresh;
            int maximum = device.Refresh;
            var mode = new Mode { Size = (short)Marshal.SizeOf(typeof(Mode)) };
            for (int i = 0; EnumDisplaySettings(device.Device, i, ref mode); i++)
            {
                if (mode.Width != current.Width || mode.Height != current.Height || mode.Bits != current.Bits ||
                    mode.Orientation != current.Orientation || mode.Flags != current.Flags || mode.Frequency <= maximum) continue;
                maximum = mode.Frequency;
            }
            return maximum;
        }

        internal static void ApplyLayout(List<DisplayInfo> devices, Dictionary<string, DPoint> positions, string primary,
            Dictionary<string, int> rates)
        {
            var origin = positions[primary];
            var configs = new List<KeyValuePair<DisplayInfo, Mode>>();
            foreach (var device in devices)
            {
                Mode mode;
                if (!ReadMode(device.Device, out mode)) throw new DisplayModeRejectedException(L.T("Монитор отключился. Откройте мастер заново.", "A display was disconnected. Open the app again."));
                if (mode.Width != device.Bounds.Width || mode.Height != device.Bounds.Height)
                    throw new DisplayModeRejectedException(L.T("Разрешение монитора изменилось. Откройте мастер заново.", "A display's resolution changed. Open the app again."));
                int frequency;
                if (rates.TryGetValue(device.Device, out frequency))
                {
                    // Only a refresh rate can be tested on its own. Positions are tested against the current layout,
                    // so a new main display was always rejected (code -1); the staged change below is verified instead.
                    var probe = mode;
                    probe.Fields = DisplayFrequency;
                    probe.Frequency = frequency;
                    int result = ChangeDisplaySettingsEx(device.Device, ref probe, IntPtr.Zero, Test, IntPtr.Zero);
                    if (result != 0) throw new DisplayModeRejectedException(L.T("Windows отклонила частоту ", "Windows rejected ") + frequency + L.T(" Гц для монитора ", " Hz for display ") + device.Number + L.T(" (код ", " (code ") + result + ").");
                    mode.Frequency = frequency;
                }
                mode.Fields = Position | (rates.ContainsKey(device.Device) ? DisplayFrequency : 0);
                mode.X = positions[device.Device].X - origin.X;
                mode.Y = positions[device.Device].Y - origin.Y;
                configs.Add(new KeyValuePair<DisplayInfo, Mode>(device, mode));
            }
            // Re-anchor the coordinate system at the new primary display.
            foreach (var entry in configs.OrderByDescending(c => c.Key.Device == primary))
            {
                Mode mode = entry.Value;
                int result = ChangeDisplaySettingsEx(entry.Key.Device, ref mode, IntPtr.Zero,
                    Stage | (entry.Key.Device == primary ? SetPrimary : 0), IntPtr.Zero);
                if (result != 0) throw new InvalidOperationException(L.T("Windows не приняла настройку монитора ", "Windows did not accept the settings of display ") + entry.Key.Number + L.T(" (код ", " (code ") + result + ").");
            }
            int commit = CommitDisplaySettings(null, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero);
            if (commit != 0) throw new InvalidOperationException(L.T("Windows не применила расположение мониторов (код ", "Windows did not apply the display layout (code ") + commit + ").");
        }
    }
}
