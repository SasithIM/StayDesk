// Finds the laptop's own screen and the external one.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Management;
using System.Runtime.InteropServices;

namespace StayDesk
{
    static class Displays
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DISPLAY_DEVICE
        {
            public int cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
            public int StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct MONITORINFOEX
        {
            public int cbSize;
            public int L, T, R, B, WL, WT, WR, WB, flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
        }

        delegate bool MonitorProc(IntPtr m, IntPtr dc, IntPtr rect, IntPtr p);
        [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorProc cb, IntPtr p);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFOEX info);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevices(string dev, int i, ref DISPLAY_DEVICE d, int flags);

        static string cacheKey, internalDevice;

        // Asked fresh every time: Screen.AllScreens caches, and a stale answer during an unplug
        // would look like every window had been dragged to the laptop.
        public static Layout Read()
        {
            var all = new List<MONITORINFOEX>();
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (m, dc, r, p) =>
            {
                var i = new MONITORINFOEX { cbSize = Marshal.SizeOf(typeof(MONITORINFOEX)) };
                if (GetMonitorInfo(m, ref i)) all.Add(i);
                return true;
            }, IntPtr.Zero);

            string key = "";
            foreach (var m in all) key += m.Device + ";";
            if (key != cacheKey) { internalDevice = all.Count > 1 ? FindInternal(all) : null; cacheKey = key; }

            Rectangle laptop = Rectangle.Empty, external = Rectangle.Empty;
            foreach (var m in all)
            {
                Rectangle r = Rectangle.FromLTRB(m.WL, m.WT, m.WR, m.WB);
                bool isLaptop = internalDevice == null ? (m.flags & 1) != 0 : m.Device == internalDevice;
                if (isLaptop) laptop = r;
                else if (external.IsEmpty) external = r;
            }
            // Lid closed or mirrored: a single screen, so there is nothing to separate.
            return laptop.IsEmpty ? new Layout(external, Rectangle.Empty) : new Layout(laptop, external);
        }

        // The built-in panel, even when the external display is set as the main one. Null if unknown.
        static string FindInternal(List<MONITORINFOEX> all)
        {
            try
            {
                using (var search = new ManagementObjectSearcher(@"root\wmi", "SELECT InstanceName, VideoOutputTechnology FROM WmiMonitorConnectionParams WHERE Active = TRUE"))
                    foreach (ManagementObject o in search.Get())
                    {
                        uint tech = Convert.ToUInt32(o["VideoOutputTechnology"]);
                        if (tech != 0x80000000 && tech != 11 && tech != 13) continue; // internal, embedded DP, embedded UDI
                        string name = (string)o["InstanceName"];
                        name = name.Substring(0, name.LastIndexOf('_')).Replace('\\', '#');
                        foreach (var m in all)
                        {
                            var d = new DISPLAY_DEVICE { cb = Marshal.SizeOf(typeof(DISPLAY_DEVICE)) };
                            for (int i = 0; EnumDisplayDevices(m.Device, i, ref d, 1); i++)
                                if (d.DeviceID.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0) return m.Device;
                        }
                    }
            }
            catch (ManagementException) { }
            return null;
        }
    }
}
