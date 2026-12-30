// Thin wrapper over the undocumented Windows 11 (24H2 and later) virtual desktop interfaces.
// If a Windows update changes them, QueryService fails cleanly and Connect() throws.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace StayDesk
{
    [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellServiceProvider
    {
        [return: MarshalAs(UnmanagedType.IUnknown)]
        object QueryService(ref Guid service, ref Guid riid);
    }

    [ComImport, Guid("92CA9DCD-5622-4BBA-A805-5E9F541BD8C9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IObjectArray
    {
        int GetCount();
        [return: MarshalAs(UnmanagedType.IUnknown)]
        object GetAt(int index, ref Guid iid);
    }

    // Only ever passed around, never called.
    [ComImport, Guid("372E1D3B-38D3-42E4-A15B-8AB2B178F513"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IApplicationView { }

    [ComImport, Guid("1841C6D7-4F9D-42C0-AF41-8747538F10E5"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IApplicationViewCollection
    {
        void GetViews(out IObjectArray views);
        void GetViewsByZOrder(out IObjectArray views);
        void GetViewsByAppUserModelId([MarshalAs(UnmanagedType.LPWStr)] string id, out IObjectArray views);
        [PreserveSig] int GetViewForHwnd(IntPtr hwnd, out IApplicationView view);
    }

    [ComImport, Guid("3F07F4BE-B107-441A-AF0F-39D82529072C"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IVirtualDesktop
    {
        [return: MarshalAs(UnmanagedType.Bool)] bool IsViewVisible(IApplicationView view);
        Guid GetId();
    }

    [ComImport, Guid("53F5CA0B-158F-4124-900C-057158060B27"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IVirtualDesktopManagerInternal
    {
        int GetCount();
        void MoveViewToDesktop(IApplicationView view, IVirtualDesktop desktop);
        [return: MarshalAs(UnmanagedType.Bool)] bool CanViewMoveDesktops(IApplicationView view);
        IVirtualDesktop GetCurrentDesktop();
        void GetDesktops(out IObjectArray desktops);
        [PreserveSig] int GetAdjacentDesktop(IVirtualDesktop from, int direction, out IVirtualDesktop desktop);
        void SwitchDesktop(IVirtualDesktop desktop);
        void SwitchDesktopAndMoveForegroundView(IVirtualDesktop desktop);
        IVirtualDesktop CreateDesktop();
    }

    [ComImport, Guid("4CE81583-1E4C-4632-A621-07A53543148F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IVirtualDesktopPinnedApps
    {
        [return: MarshalAs(UnmanagedType.Bool)] bool IsAppIdPinned([MarshalAs(UnmanagedType.LPWStr)] string appId);
        void PinAppID([MarshalAs(UnmanagedType.LPWStr)] string appId);
        void UnpinAppID([MarshalAs(UnmanagedType.LPWStr)] string appId);
        [return: MarshalAs(UnmanagedType.Bool)] bool IsViewPinned(IApplicationView view);
        void PinView(IApplicationView view);
        void UnpinView(IApplicationView view);
    }

    // Documented by Microsoft.
    [ComImport, Guid("A5CD92FF-29BE-454C-8D04-D82879FB3F1B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IVirtualDesktopManager
    {
        [PreserveSig] int IsWindowOnCurrentVirtualDesktop(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] out bool onCurrent);
        [PreserveSig] int GetWindowDesktopId(IntPtr hwnd, out Guid id);
    }

    public class VirtualDesktops
    {
        IVirtualDesktopManagerInternal manager;
        IVirtualDesktopPinnedApps pins;
        IApplicationViewCollection views;
        IVirtualDesktopManager pub;

        public VirtualDesktops() { Connect(); }

        // Also called again after Explorer restarts, which invalidates the old objects.
        public void Connect()
        {
            var shell = (IShellServiceProvider)Activator.CreateInstance(
                Type.GetTypeFromCLSID(new Guid("C2F03A33-21F5-47FA-B4BB-156362A2F239")));
            manager = (IVirtualDesktopManagerInternal)Query(shell, "C5E0CDCA-7B6E-41B2-9FC4-D93975CC467B", typeof(IVirtualDesktopManagerInternal));
            pins = (IVirtualDesktopPinnedApps)Query(shell, "B5A399E7-1C87-46B8-88E9-FC5747B171BD", typeof(IVirtualDesktopPinnedApps));
            views = (IApplicationViewCollection)Query(shell, "1841C6D7-4F9D-42C0-AF41-8747538F10E5", typeof(IApplicationViewCollection));
            pub = (IVirtualDesktopManager)Activator.CreateInstance(
                Type.GetTypeFromCLSID(new Guid("AA509086-5CA9-4C25-8F95-589D3C07B48A")));
        }

        static object Query(IShellServiceProvider shell, string service, Type type)
        {
            Guid s = new Guid(service), i = type.GUID;
            return shell.QueryService(ref s, ref i);
        }

        public List<Guid> GetIds()
        {
            var ids = new List<Guid>();
            foreach (var d in Desktops()) ids.Add(d.GetId());
            return ids;
        }

        IEnumerable<IVirtualDesktop> Desktops()
        {
            IObjectArray arr;
            manager.GetDesktops(out arr);
            Guid iid = typeof(IVirtualDesktop).GUID;
            int n = arr.GetCount();
            for (int i = 0; i < n; i++) yield return (IVirtualDesktop)arr.GetAt(i, ref iid);
        }

        IVirtualDesktop Find(Guid id)
        {
            foreach (var d in Desktops()) if (d.GetId() == id) return d;
            return null;
        }

        public Guid Current() { return manager.GetCurrentDesktop().GetId(); }
        public Guid Create() { return manager.CreateDesktop().GetId(); }

        public void SwitchTo(Guid id)
        {
            var d = Find(id);
            if (d != null) manager.SwitchDesktop(d);
        }

        // Guid.Empty when the window belongs to no desktop.
        public Guid DesktopOf(IntPtr hwnd)
        {
            Guid id;
            return pub.GetWindowDesktopId(hwnd, out id) == 0 ? id : Guid.Empty;
        }

        IApplicationView View(IntPtr hwnd)
        {
            IApplicationView v;
            return views.GetViewForHwnd(hwnd, out v) == 0 ? v : null;
        }

        public bool HasView(IntPtr hwnd) { return View(hwnd) != null; }

        public bool IsPinned(IntPtr hwnd)
        {
            var v = View(hwnd);
            return v != null && pins.IsViewPinned(v);
        }

        public bool Pin(IntPtr hwnd)
        {
            var v = View(hwnd);
            if (v == null) return false;
            if (!pins.IsViewPinned(v)) pins.PinView(v);
            return true;
        }

        public bool Unpin(IntPtr hwnd)
        {
            var v = View(hwnd);
            if (v == null) return false;
            if (pins.IsViewPinned(v)) pins.UnpinView(v);
            return true;
        }

        public bool Move(IntPtr hwnd, Guid desktop)
        {
            var v = View(hwnd);
            var d = Find(desktop);
            if (v == null || d == null) return false;
            manager.MoveViewToDesktop(v, d);
            return true;
        }
    }
}
