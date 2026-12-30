// Decides which windows belong to the external display, and moves/pins them.
// Knows nothing about real monitors: it asks GetLayout, so tests can simulate plugging in.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace StayDesk
{
    public class Layout
    {
        public Rectangle Laptop;
        public Rectangle External; // empty when nothing is plugged in
        public Layout(Rectangle laptop, Rectangle external) { Laptop = laptop; External = external; }
        public bool HasExternal { get { return !External.IsEmpty; } }
        public string Signature { get { return Laptop + "|" + External; } }
    }

    class Win
    {
        public IntPtr Hwnd;
        public uint Pid;
        public bool Docked;
        public Rectangle LaptopRect, ExternalRect;
        public int State = Native.SW_SHOWNORMAL; // normal, minimized or maximized
        public int OffTicks;                     // how long it has been seen on the laptop
    }

    public class Engine
    {
        public Func<Layout> GetLayout;
        public uint OnlyPid;            // tests: ignore every other program's windows
        public int SettleMs = 2000;     // wait for Windows to finish rearranging after a display change
        public Guid Assigned { get { return settings.Desktop; } }
        public bool Docked { get; private set; }

        readonly VirtualDesktops vd;
        readonly Settings settings;
        readonly Dictionary<IntPtr, Win> known = new Dictionary<IntPtr, Win>();
        readonly Dictionary<IntPtr, int> arriving = new Dictionary<IntPtr, int>();
        Rectangle lastExternal;
        string lastSignature;
        DateTime settled;

        public Engine(VirtualDesktops desktops, Settings settings)
        {
            vd = desktops;
            this.settings = settings;
            RecoverFromCrash();
        }

        string PinnedFile { get { return Path.Combine(settings.Dir, "pinned.txt"); } }

        public void Assign(Guid desktop)
        {
            if (desktop == Assigned) return;
            if (Docked) Undock(GetLayout());
            settings.Desktop = desktop;
            settings.Save();
        }

        public void Tick()
        {
            Layout l = GetLayout();
            if (l.Signature != lastSignature)
            {
                lastSignature = l.Signature;
                settled = DateTime.UtcNow.AddMilliseconds(SettleMs);
                return;
            }
            if (DateTime.UtcNow < settled) return;

            if (Assigned == Guid.Empty) return;
            if (!l.HasExternal) { if (Docked) Undock(l); return; }
            if (!Docked) { Dock(l); return; }
            if (Native.MouseDown()) return; // never interfere mid-drag
            Maintain(l);
        }

        // Moves the laptop one desktop left or right without animation.
        // With bring, the focused window comes along, unless it is pinned (external display).
        public void SwitchBy(int direction, bool bring)
        {
            List<Guid> ids = vd.GetIds();
            Guid current = vd.Current();
            int start = ids.IndexOf(current), i = start;
            if (start < 0) return;
            do
            {
                i += direction;
                if (settings.WrapAround) i = (i + ids.Count) % ids.Count;
                else if (i < 0 || i >= ids.Count) return;
            } while (i != start && Docked && settings.SkipExternalDesktop && ids[i] == Assigned);
            if (i == start) return;
            Guid target = ids[i];

            IntPtr focus = bring ? Native.FocusedWindow() : IntPtr.Zero;
            if (focus != IntPtr.Zero && (vd.IsPinned(focus) || vd.DesktopOf(focus) != current || !AppWindows().Contains(focus)))
                focus = IntPtr.Zero;

            // Without this, keyboard focus stays on a window of the desktop we just left.
            Native.FocusTaskbar();
            if (focus != IntPtr.Zero && !vd.Move(focus, target)) focus = IntPtr.Zero;
            vd.SwitchTo(target);
            if (focus == IntPtr.Zero)
                focus = AppWindows().Find(h =>
                {
                    Rectangle r;
                    return vd.DesktopOf(h) == target && Native.GetState(h, out r) != Native.SW_SHOWMINIMIZED;
                });
            Native.Focus(focus);

            // Windows sometimes drops the request while it is still switching, so make sure it took.
            for (int n = 0; n < 8 && focus != IntPtr.Zero; n++)
            {
                Thread.Sleep(25);
                if (Native.FocusedWindow() == focus || vd.Current() != target) return;
                Native.TapUnusedKey();
                Native.Focus(focus);
            }
        }

        void EnsureDesktopExists()
        {
            if (vd.GetIds().Contains(Assigned)) return;
            settings.Desktop = vd.Create();
            settings.Save();
        }

        void Dock(Layout l)
        {
            EnsureDesktopExists();
            Prune();
            lastExternal = l.External;

            // The laptop should show one of the other desktops.
            List<Guid> ids = vd.GetIds();
            var mine = AppWindows().FindAll(h => vd.DesktopOf(h) == Assigned && !vd.IsPinned(h));
            if (vd.Current() == Assigned && ids.Count > 1)
            {
                int i = ids.IndexOf(Assigned);
                vd.SwitchTo(ids[i > 0 ? i - 1 : 1]);
            }

            Docked = true;
            foreach (IntPtr h in mine)
            {
                try
                {
                    Win w = Remember(h);
                    Rectangle r;
                    w.State = Native.GetState(h, out r);
                    if (!l.External.Contains(Center(r))) w.LaptopRect = r;
                    Rectangle target = l.External.Contains(Center(w.ExternalRect)) && !w.ExternalRect.IsEmpty
                        ? w.ExternalRect : Map(r, l.Laptop, l.External);
                    if (!vd.Pin(h)) continue; // pin first: touching a window on a hidden desktop can switch to it
                    w.Docked = true;
                    w.OffTicks = 0;
                    w.ExternalRect = target;
                    Native.Place(h, target, w.State);
                }
                catch (Exception e) { Log("dock " + h + ": " + e.Message); }
            }
            SavePinned();
        }

        public void Undock(Layout l)
        {
            EnsureDesktopExists();
            Prune();
            foreach (Win w in known.Values)
            {
                if (!w.Docked) continue;
                try
                {
                    Rectangle target = !w.LaptopRect.IsEmpty && l.Laptop.Contains(Center(w.LaptopRect))
                        ? w.LaptopRect : Map(w.ExternalRect, lastExternal, l.Laptop);
                    Native.Place(w.Hwnd, target, w.State);
                    vd.Unpin(w.Hwnd);
                    vd.Move(w.Hwnd, Assigned);
                }
                catch (Exception e) { Log("undock " + w.Hwnd + ": " + e.Message); }
                w.Docked = false;
            }
            Docked = false;
            arriving.Clear();
            SavePinned();
        }

        void Maintain(Layout l)
        {
            bool changed = Prune();
            lastExternal = l.External;

            foreach (Win w in new List<Win>(known.Values))
            {
                if (!w.Docked) continue;
                Rectangle r;
                int state = Native.GetState(w.Hwnd, out r);
                if (state == Native.SW_SHOWMINIMIZED || l.External.Contains(Center(r)))
                {
                    w.State = state;
                    if (state != Native.SW_SHOWMINIMIZED) w.ExternalRect = r;
                    w.OffTicks = 0;
                    if (!vd.IsPinned(w.Hwnd)) vd.Pin(w.Hwnd); // Explorer restarts forget pins
                }
                else if (++w.OffTicks >= 3)
                {
                    // Dragged to the laptop: it now belongs to whichever desktop is showing there.
                    vd.Unpin(w.Hwnd);
                    vd.Move(w.Hwnd, vd.Current());
                    known.Remove(w.Hwnd);
                    changed = true;
                }
            }

            var seen = new HashSet<IntPtr>();
            foreach (IntPtr h in AppWindows())
            {
                Win w;
                if (known.TryGetValue(h, out w) && w.Docked) continue;
                Rectangle r;
                int state = Native.GetState(h, out r);
                if (state == Native.SW_SHOWMINIMIZED || !l.External.Contains(Center(r))) continue;
                if (vd.DesktopOf(h) == Guid.Empty || vd.IsPinned(h)) continue; // pinned by the user: leave alone
                seen.Add(h);
                int n;
                arriving.TryGetValue(h, out n);
                arriving[h] = ++n;
                if (n < 2 || !vd.Pin(h)) continue;
                w = Remember(h);
                w.Docked = true;
                w.OffTicks = 0;
                w.State = state;
                w.ExternalRect = r;
                changed = true;
            }
            foreach (IntPtr h in new List<IntPtr>(arriving.Keys)) if (!seen.Contains(h)) arriving.Remove(h);
            if (changed) SavePinned();
        }

        Win Remember(IntPtr h)
        {
            Win w;
            if (!known.TryGetValue(h, out w)) known[h] = w = new Win { Hwnd = h, Pid = Native.PidOf(h) };
            return w;
        }

        bool Prune()
        {
            bool any = false;
            foreach (Win w in new List<Win>(known.Values))
                if (!Native.IsWindow(w.Hwnd) || Native.PidOf(w.Hwnd) != w.Pid) { any |= w.Docked; known.Remove(w.Hwnd); }
            return any;
        }

        List<IntPtr> AppWindows()
        {
            uint self = OnlyPid == 0 ? (uint)Process.GetCurrentProcess().Id : 0;
            return Native.TopLevel().FindAll(h =>
            {
                uint pid = Native.PidOf(h);
                return pid != self && (OnlyPid == 0 || pid == OnlyPid) && vd.HasView(h);
            });
        }

        // Keeps a list of what we pinned, so windows are not left on every desktop if we get killed.
        void SavePinned()
        {
            var lines = new List<string>();
            foreach (Win w in known.Values) if (w.Docked) lines.Add(w.Hwnd.ToInt64() + " " + w.Pid);
            File.WriteAllLines(PinnedFile, lines.ToArray());
        }

        void RecoverFromCrash()
        {
            if (!File.Exists(PinnedFile)) return;
            foreach (string line in File.ReadAllLines(PinnedFile))
            {
                try
                {
                    string[] p = line.Split(' ');
                    var h = new IntPtr(long.Parse(p[0]));
                    if (!Native.IsWindow(h) || Native.PidOf(h) != uint.Parse(p[1]) || !vd.IsPinned(h)) continue;
                    vd.Unpin(h);
                    vd.Move(h, Assigned);
                }
                catch (Exception e) { Log("recover: " + e.Message); }
            }
            File.Delete(PinnedFile);
        }

        public void Log(string text)
        {
            try
            {
                string f = Path.Combine(settings.Dir, "errors.log");
                if (File.Exists(f) && new FileInfo(f).Length > 200000) File.Delete(f);
                File.AppendAllText(f, DateTime.Now.ToString("s") + " " + text + Environment.NewLine);
            }
            catch (IOException) { }
        }

        static Point Center(Rectangle r) { return new Point(r.X + r.Width / 2, r.Y + r.Height / 2); }

        // Same relative position on the other screen, shrunk only if it would not fit.
        static Rectangle Map(Rectangle r, Rectangle from, Rectangle to)
        {
            int w = Math.Min(r.Width, to.Width), h = Math.Min(r.Height, to.Height);
            return new Rectangle(
                to.X + Slide(r.X - from.X, from.Width - r.Width, to.Width - w),
                to.Y + Slide(r.Y - from.Y, from.Height - r.Height, to.Height - h), w, h);
        }

        static int Slide(int offset, int room, int newRoom)
        {
            double f = room > 0 ? (double)offset / room : 0;
            return (int)(Math.Max(0, Math.Min(1, f)) * newRoom);
        }
    }

    public static class Native
    {
        public const int SW_SHOWNORMAL = 1, SW_SHOWMINIMIZED = 2, SW_SHOWMAXIMIZED = 3;
        const int SW_SHOWNOACTIVATE = 4, SW_SHOWMINNOACTIVE = 7;

        [StructLayout(LayoutKind.Sequential)]
        struct RECT { public int L, T, R, B; }

        [StructLayout(LayoutKind.Sequential)]
        struct WINDOWPLACEMENT
        {
            public int length, flags, showCmd;
            public Point min, max;
            public RECT normal;
        }

        delegate bool EnumProc(IntPtr h, IntPtr p);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr p);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsHungAppWindow(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int index);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] static extern bool GetWindowPlacement(IntPtr h, ref WINDOWPLACEMENT p);
        [DllImport("user32.dll")] static extern bool SetWindowPlacement(IntPtr h, ref WINDOWPLACEMENT p);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);

        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);

        // Key code 0xE8 is unassigned: programs ignore it, but Windows counts it as input.
        public static void TapUnusedKey()
        {
            keybd_event(0xE8, 0, 0, UIntPtr.Zero);
            keybd_event(0xE8, 0, 2, UIntPtr.Zero);
        }

        public static void FocusTaskbar()
        {
            TapUnusedKey(); // Windows only lets the program with the latest input change focus
            SetForegroundWindow(FindWindow("Shell_TrayWnd", null));
        }

        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint kind);

        // The main window, even when one of its dialogs has the focus.
        public static IntPtr FocusedWindow() { return GetAncestor(GetForegroundWindow(), 3); }

        // Zero focuses the empty desktop.
        public static void Focus(IntPtr h)
        {
            SetForegroundWindow(h != IntPtr.Zero ? h : FindWindow("Progman", null));
        }

        public static bool MouseDown() { return GetAsyncKeyState(1) < 0; }

        public static uint PidOf(IntPtr h) { uint pid; GetWindowThreadProcessId(h, out pid); return pid; }

        public static List<IntPtr> TopLevel()
        {
            var list = new List<IntPtr>();
            EnumWindows((h, p) =>
            {
                const int EXSTYLE = -20, TOOLWINDOW = 0x80, APPWINDOW = 0x40000;
                int ex = GetWindowLong(h, EXSTYLE);
                bool owned = GetWindow(h, 4) != IntPtr.Zero;
                if (IsWindowVisible(h) && (ex & TOOLWINDOW) == 0 && (!owned || (ex & APPWINDOW) != 0)) list.Add(h);
                return true;
            }, IntPtr.Zero);
            return list;
        }

        // The rectangle is where the window sits, or where it will reappear if minimized/maximized.
        public static int GetState(IntPtr h, out Rectangle rect)
        {
            var p = new WINDOWPLACEMENT { length = Marshal.SizeOf(typeof(WINDOWPLACEMENT)) };
            GetWindowPlacement(h, ref p);
            RECT r = p.normal;
            if (p.showCmd != SW_SHOWMINIMIZED)
            {
                RECT real;
                GetWindowRect(h, out real);
                // A maximized window's stored rectangle can still be on another screen.
                if (p.showCmd != SW_SHOWMAXIMIZED || !Overlaps(r, real)) r = real;
            }
            rect = Rectangle.FromLTRB(r.L, r.T, r.R, r.B);
            return p.showCmd == SW_SHOWMINIMIZED || p.showCmd == SW_SHOWMAXIMIZED ? p.showCmd : SW_SHOWNORMAL;
        }

        static bool Overlaps(RECT inner, RECT outer)
        {
            int x = (inner.L + inner.R) / 2, y = (inner.T + inner.B) / 2;
            return x >= outer.L && x < outer.R && y >= outer.T && y < outer.B;
        }

        public static void Place(IntPtr h, Rectangle to, int state)
        {
            if (IsHungAppWindow(h)) return;
            var p = new WINDOWPLACEMENT { length = Marshal.SizeOf(typeof(WINDOWPLACEMENT)) };
            GetWindowPlacement(h, ref p);
            p.normal = new RECT { L = to.Left, T = to.Top, R = to.Right, B = to.Bottom };
            p.showCmd = state == SW_SHOWMINIMIZED ? SW_SHOWMINNOACTIVE : SW_SHOWNOACTIVATE;
            SetWindowPlacement(h, ref p);
            if (state == SW_SHOWMINIMIZED) return;
            // Second pass: crossing to a screen with different scaling can resize the window.
            SetWindowPos(h, IntPtr.Zero, to.X, to.Y, to.Width, to.Height, 0x4 | 0x10);
            if (state == SW_SHOWMAXIMIZED) ShowWindow(h, SW_SHOWMAXIMIZED);
        }
    }
}
