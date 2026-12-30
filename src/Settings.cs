// User settings, kept in a small text file that can also be edited by hand.
using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;

namespace StayDesk
{
    [Flags]
    public enum Mods { None = 0, Win = 1, Ctrl = 2, Alt = 4, Shift = 8 }

    // A shortcut such as Win+Ctrl+Left.
    public class Combo
    {
        public readonly Mods Mods;
        public readonly Keys Key;

        public Combo(Mods mods, Keys key) { Mods = mods; Key = key; }

        // Shift alone would take a key away from normal typing.
        public bool IsUsable { get { return Key != Keys.None && (Mods & (Mods.Win | Mods.Ctrl | Mods.Alt)) != 0; } }

        public override string ToString()
        {
            string s = "";
            foreach (Mods m in new[] { Mods.Win, Mods.Ctrl, Mods.Alt, Mods.Shift })
                if ((Mods & m) != 0) s += m + "+";
            return s + Key;
        }

        public override bool Equals(object o) { var c = o as Combo; return c != null && c.Mods == Mods && c.Key == Key; }
        public override int GetHashCode() { return (int)Mods * 1000 + (int)Key; }

        // Null when the text is not a usable shortcut.
        public static Combo Parse(string text)
        {
            var mods = Mods.None;
            string[] parts = text.Split('+');
            for (int i = 0; i < parts.Length - 1; i++)
            {
                Mods m;
                if (!Enum.TryParse(parts[i].Trim(), true, out m)) return null;
                mods |= m;
            }
            Keys key;
            if (!Enum.TryParse(parts[parts.Length - 1].Trim(), true, out key)) return null;
            var c = new Combo(mods, key);
            return c.IsUsable ? c : null;
        }
    }

    public class Settings
    {
        public readonly string Dir;
        public Guid Desktop;             // shown on the external display; empty = off
        public bool SkipExternalDesktop; // step over that desktop when switching on the laptop
        public bool WrapAround;          // from the last desktop to the first and back
        public volatile Combo[] Left, Right;
        public Mods BringKey;            // held to bring the focused window: Shift, Alt or None

        public Settings(string dir)
        {
            Dir = dir;
            Directory.CreateDirectory(dir);
            Reset();
            if (File.Exists(FilePath)) Load();
        }

        public string FilePath { get { return Path.Combine(Dir, "settings.ini"); } }

        // A settings.ini next to the program makes it portable.
        public static string DefaultDir()
        {
            string here = AppDomain.CurrentDomain.BaseDirectory;
            return File.Exists(Path.Combine(here, "settings.ini")) ? here
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "StayDesk");
        }

        // Everything except the chosen desktop.
        public void Reset()
        {
            SkipExternalDesktop = true;
            WrapAround = false;
            BringKey = Mods.Shift;
            Left = new[] { new Combo(Mods.Win | Mods.Ctrl, Keys.Left), new Combo(Mods.Ctrl | Mods.Alt | Mods.Shift, Keys.Left) };
            Right = new[] { new Combo(Mods.Win | Mods.Ctrl, Keys.Right), new Combo(Mods.Ctrl | Mods.Alt | Mods.Shift, Keys.Right) };
        }

        // A shortcut can only go one way, so adding it to one side takes it off the other.
        public void AddShortcut(bool left, Combo c)
        {
            var l = new List<Combo>(Left);
            var r = new List<Combo>(Right);
            l.Remove(c);
            r.Remove(c);
            (left ? l : r).Add(c);
            Left = l.ToArray();
            Right = r.ToArray();
        }

        public void RemoveShortcut(Combo c)
        {
            Left = Array.FindAll(Left, x => !x.Equals(c));
            Right = Array.FindAll(Right, x => !x.Equals(c));
        }

        void Load()
        {
            foreach (string line in File.ReadAllLines(FilePath))
            {
                int eq = line.IndexOf('=');
                if (eq < 0 || line.TrimStart().StartsWith("#")) continue;
                string value = line.Substring(eq + 1).Trim();
                bool b;
                switch (line.Substring(0, eq).Trim().ToLowerInvariant())
                {
                    case "desktop": Guid.TryParse(value, out Desktop); break;
                    case "switchleft": Left = Combos(value); break;
                    case "switchright": Right = Combos(value); break;
                    case "skipexternaldesktop": if (bool.TryParse(value, out b)) SkipExternalDesktop = b; break;
                    case "wraparound": if (bool.TryParse(value, out b)) WrapAround = b; break;
                    case "bringwindowkey":
                        Mods m;
                        if (Enum.TryParse(value, true, out m) && (m == Mods.None || m == Mods.Shift || m == Mods.Alt)) BringKey = m;
                        break;
                }
            }
        }

        static Combo[] Combos(string text)
        {
            var list = new List<Combo>();
            foreach (string part in text.Split(','))
            {
                Combo c = Combo.Parse(part);
                if (c != null && !list.Contains(c)) list.Add(c);
            }
            return list.ToArray();
        }

        public void Save()
        {
            File.WriteAllLines(FilePath, new[]
            {
                "# StayDesk settings. Exit StayDesk before editing this file by hand.",
                "# Shortcuts: Win, Ctrl, Alt, Shift and a key joined by +, several separated by commas.",
                "SwitchLeft = " + string.Join(", ", (object[])Left),
                "SwitchRight = " + string.Join(", ", (object[])Right),
                "# Hold this while switching to bring the focused window: Shift, Alt or None.",
                "BringWindowKey = " + BringKey,
                "SkipExternalDesktop = " + SkipExternalDesktop,
                "WrapAround = " + WrapAround,
                "# Set from the tray menu.",
                "Desktop = " + Desktop
            });
        }
    }
}
