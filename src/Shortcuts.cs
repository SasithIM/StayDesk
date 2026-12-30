// Listens for the switching shortcuts, including Win+Ctrl+Left/Right, which Windows would
// otherwise handle itself with a slide animation. Key presses are compared with the user's
// shortcuts and then forgotten: nothing is stored or sent.
//
// A keyboard hook is used rather than RegisterHotKey because Windows reserves Win+Ctrl+Left/Right.
// It runs on its own thread because a slow hook would delay typing everywhere.
using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace StayDesk
{
    class Shortcuts
    {
        delegate IntPtr HookProc(int code, IntPtr msg, IntPtr data);
        [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int id, HookProc cb, IntPtr module, uint thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr msg, IntPtr data);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);

        const int WM_KEYDOWN = 0x100, WM_SYSKEYDOWN = 0x104;

        readonly Settings settings;
        readonly Action<int, bool> onSwitch; // -1 = left, 1 = right; true = bring the focused window
        readonly Action<string> onError;
        IntPtr hookHandle;
        HookProc hook;     // kept in a field so it is not garbage collected
        int swallowed;     // key whose release must be hidden too
        int heldShift, heldAlt; // the keys physically held, or 0
        volatile Action<Combo> capture;
        internal static int RenewMs = 30000;
        internal static int TestTag; // tests: software keys carrying this tag count as physical

        public Shortcuts(Settings settings, Action<int, bool> onSwitch, Action<string> onError)
        {
            this.settings = settings;
            this.onSwitch = onSwitch;
            this.onError = onError;
            var t = new Thread(Run) { IsBackground = true };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        // Hands over the next shortcut pressed or swiped, as it arrives after any key remapping.
        // Gives null if the user presses Esc. Called on the hook's thread.
        public void Capture(Action<Combo> done) { capture = done; }
        public void CancelCapture() { capture = null; }

        void Run()
        {
            hook = OnKey;
            Listen();
            // Windows silently drops a hook that once answered too slowly, for example while the
            // PC was waking up, and does not say so. Renewing it now and then repairs that.
            var renew = new System.Windows.Forms.Timer { Interval = RenewMs };
            renew.Tick += (s, e) => Listen();
            renew.Start();
            Application.Run();
        }

        void Listen()
        {
            IntPtr fresh = SetWindowsHookEx(13, hook, GetModuleHandle(null), 0);
            if (fresh == IntPtr.Zero) { onError("Windows refused the keyboard shortcuts"); return; }
            if (hookHandle != IntPtr.Zero) UnhookWindowsHookEx(hookHandle);
            hookHandle = fresh;
        }

        static bool Down(int key) { return GetAsyncKeyState(key) < 0; }

        static Mods HeldMods()
        {
            return (Down(0x5B) || Down(0x5C) ? Mods.Win : 0) | (Down(0x11) ? Mods.Ctrl : 0)
                | (Down(0x12) ? Mods.Alt : 0) | (Down(0x10) ? Mods.Shift : 0);
        }

        static bool IsModifier(int key)
        {
            return (key >= 0x10 && key <= 0x12) || (key >= 0xA0 && key <= 0xA5) || key == 0x5B || key == 0x5C;
        }

        // A swipe's shortcut may contain Shift or Alt itself, so only a key the user is really
        // holding counts. Windows marks keys sent by software. The Down check covers a release
        // we never saw, for example on the lock screen.
        bool Bringing()
        {
            int key = settings.BringKey == Mods.Shift ? heldShift : settings.BringKey == Mods.Alt ? heldAlt : 0;
            return key != 0 && Down(key);
        }

        void TrackHeld(int key, bool press, IntPtr data)
        {
            bool software = (Marshal.ReadInt32(data, 8) & 0x10) != 0;
            if (software && (TestTag == 0 || Marshal.ReadInt32(data, 16) != TestTag)) return;
            if (key == 0xA0 || key == 0xA1) heldShift = press ? key : heldShift == key ? 0 : heldShift;
            if (key == 0xA4 || key == 0xA5) heldAlt = press ? key : heldAlt == key ? 0 : heldAlt;
        }

        // -1 or 1 for a switching shortcut, otherwise 0.
        int Direction(int key, bool bringing)
        {
            if (Matches(settings.Left, key, bringing)) return -1;
            return Matches(settings.Right, key, bringing) ? 1 : 0;
        }

        bool Matches(Combo[] combos, int key, bool bringing)
        {
            foreach (Combo c in combos)
            {
                if ((int)c.Key != key) continue;
                Mods held = HeldMods();
                if (held == c.Mods || (bringing && held == (c.Mods | settings.BringKey))) return true;
            }
            return false;
        }

        IntPtr OnKey(int code, IntPtr msg, IntPtr data)
        {
            if (code >= 0)
            {
                int key = Marshal.ReadInt32(data);
                bool press = (int)msg == WM_KEYDOWN || (int)msg == WM_SYSKEYDOWN;
                if (IsModifier(key)) TrackHeld(key, press, data);
                else if (press ? OnPress(key) : key == swallowed)
                {
                    swallowed = press ? key : 0;
                    return new IntPtr(1);
                }
            }
            return CallNextHookEx(IntPtr.Zero, code, msg, data);
        }

        // True if the key was ours and other programs should not see it.
        bool OnPress(int key)
        {
            Action<Combo> done = capture;
            if (done != null)
            {
                var c = new Combo(HeldMods(), (Keys)key);
                bool cancel = key == (int)Keys.Escape;
                if (!cancel && !c.IsUsable) return false;
                capture = null;
                Native.TapUnusedKey();
                swallowed = key;
                done(cancel ? null : c);
                return true;
            }

            bool bringing = Bringing();
            int direction = Direction(key, bringing);
            if (direction == 0) return false;
            if (swallowed != key) // not a repeat from holding the key down
            {
                Native.TapUnusedKey(); // otherwise releasing Win would open Start
                onSwitch(direction, bringing);
            }
            return true;
        }
    }
}
