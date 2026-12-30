using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("StayDesk")]
[assembly: AssemblyProduct("StayDesk")]
[assembly: AssemblyDescription("Keeps one virtual desktop on your external display")]
[assembly: AssemblyVersion("0.1.0.0")]

namespace StayDesk
{
    static class Program
    {
        [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        [STAThread]
        static void Main()
        {
            bool first;
            using (new Mutex(true, "StayDesk.SingleInstance", out first))
            {
                if (!first) return;
                SetProcessDpiAwarenessContext(new IntPtr(-4)); // per-monitor v2: real pixels on every screen
                Application.EnableVisualStyles();

                // Older versions lay out the same interfaces differently, so calling them is not safe.
                int build;
                int.TryParse(Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuild", "0") as string, out build);
                if (build < 26100)
                {
                    MessageBox.Show("StayDesk needs Windows 11 version 24H2 (build 26100) or later. This PC has build " + build + ".", "StayDesk");
                    return;
                }

                try { Application.Run(new Tray()); }
                catch (Exception e)
                {
                    MessageBox.Show("StayDesk could not start. A Windows update may have changed how virtual desktops work.\n\n" + e.Message, "StayDesk");
                }
            }
        }
    }

    class Tray : ApplicationContext
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        readonly VirtualDesktops vd = new VirtualDesktops();
        readonly Settings settings = new Settings(Settings.DefaultDir());
        readonly Engine engine;
        readonly Shortcuts shortcuts;
        readonly NotifyIcon icon;
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 500 };
        SettingsWindow window;
        string lastError;

        public Tray()
        {
            engine = new Engine(vd, settings) { GetLayout = Displays.Read };
            var menu = new ContextMenuStrip();
            menu.Items.Add("-"); // an empty menu would not open the first time
            menu.Opening += (s, e) => { Fill(menu); e.Cancel = false; };
            icon = new NotifyIcon { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath), Text = "StayDesk", ContextMenuStrip = menu, Visible = true };
            icon.DoubleClick += (s, e) => OpenSettings();
            timer.Tick += (s, e) => Safely(engine.Tick);
            timer.Start();
            var ui = new WindowsFormsSynchronizationContext();
            shortcuts = new Shortcuts(settings, (d, bring) => ui.Post(_ => Safely(() => engine.SwitchBy(d, bring)), null), engine.Log);
            if (engine.Assigned == Guid.Empty)
                icon.ShowBalloonTip(8000, "StayDesk is running", "Right-click this icon to choose the desktop for your external display.", ToolTipIcon.Info);
        }

        void Safely(Action action)
        {
            try { action(); lastError = null; }
            catch (Exception e)
            {
                if (e.Message != lastError) engine.Log(e.ToString());
                lastError = e.Message;
                try { vd.Connect(); } catch (Exception) { } // Explorer restarted; retry on the next tick
            }
        }

        void Fill(ContextMenuStrip menu)
        {
            menu.Items.Clear();
            menu.Items.Add(new ToolStripMenuItem("External display shows:") { Enabled = false });
            Safely(() =>
            {
                List<Guid> ids = vd.GetIds();
                for (int i = 0; i < ids.Count; i++)
                {
                    Guid id = ids[i];
                    Add(menu, NameOf(id, i), id == engine.Assigned, () => engine.Assign(id));
                }
            });
            Add(menu, "New desktop", false, () => engine.Assign(vd.Create()));
            Add(menu, "Nothing (normal Windows behaviour)", engine.Assigned == Guid.Empty, () => engine.Assign(Guid.Empty));
            menu.Items.Add("-");
            Add(menu, "Settings...", false, OpenSettings);
            Add(menu, "Start with Windows", StartsWithWindows, () => StartsWithWindows = !StartsWithWindows);
            Add(menu, "Exit", false, Quit);
        }

        void Add(ContextMenuStrip menu, string text, bool check, Action action)
        {
            menu.Items.Add(new ToolStripMenuItem(text, null, (s, e) => Safely(action)) { Checked = check });
        }

        void OpenSettings()
        {
            if (window == null || window.IsDisposed) window = new SettingsWindow(settings, shortcuts) { Icon = icon.Icon };
            window.Show();
            window.Activate();
        }

        static string NameOf(Guid id, int index)
        {
            string key = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops\Desktops\" + id.ToString("B").ToUpper();
            var name = Registry.GetValue(key, "Name", null) as string;
            return string.IsNullOrEmpty(name) ? "Desktop " + (index + 1) : name.Replace("&", "&&");
        }

        bool StartsWithWindows
        {
            get { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue("StayDesk") != null; }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                    if (value) k.SetValue("StayDesk", "\"" + Application.ExecutablePath + "\"");
                    else k.DeleteValue("StayDesk", false);
            }
        }

        void Quit()
        {
            timer.Stop();
            try { if (engine.Docked) engine.Undock(Displays.Read()); }
            finally { icon.Visible = false; ExitThread(); }
        }
    }
}
