using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace StayDesk
{
    // Every change applies and is saved immediately.
    class SettingsWindow : Form
    {
        const string Hint = "To switch by swiping, give the swipe a custom shortcut in Windows' touchpad settings, then add it here by swiping.";
        static readonly Mods[] BringKeys = { Mods.Shift, Mods.Alt, Mods.None };

        readonly Settings settings;
        readonly Shortcuts shortcuts;
        readonly ListBox left = NewList(), right = NewList();
        readonly ComboBox bring = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110 };
        readonly CheckBox skip = new CheckBox { Text = "Skip the external display's desktop when switching", AutoSize = true };
        readonly CheckBox wrap = new CheckBox { Text = "Go from the last desktop to the first, and back", AutoSize = true };
        readonly Label status = new Label { AutoSize = true, MaximumSize = new Size(440, 0), Margin = new Padding(3, 8, 3, 8) };
        bool loading;

        public SettingsWindow(Settings settings, Shortcuts shortcuts)
        {
            this.settings = settings;
            this.shortcuts = shortcuts;
            Text = "StayDesk settings";
            Font = SystemFonts.MessageBoxFont;
            AutoScaleMode = AutoScaleMode.Font;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(12);

            var lists = new TableLayoutPanel { AutoSize = true, ColumnCount = 2 };
            lists.Controls.Add(Side("Previous desktop (left)", left, true), 0, 0);
            lists.Controls.Add(Side("Next desktop (right)", right, false), 1, 0);

            bring.Items.AddRange(new object[] { "Shift", "Alt", "Nothing" });
            var bringRow = Row(new Label { Text = "Bring the focused window along while holding:", AutoSize = true, Anchor = AnchorStyles.Left }, bring);
            var buttons = Row(NewButton("Touchpad settings", () => Process.Start("ms-settings:devices-touchpad")),
                NewButton("Restore defaults", () => { settings.Reset(); Apply(); }), NewButton("Close", Close));

            var all = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
            all.Controls.AddRange(new Control[] { lists, status, bringRow, skip, wrap, buttons });
            Controls.Add(all);

            bring.SelectedIndexChanged += (s, e) => { if (!loading) { settings.BringKey = BringKeys[bring.SelectedIndex]; Apply(); } };
            skip.CheckedChanged += (s, e) => { if (!loading) { settings.SkipExternalDesktop = skip.Checked; Apply(); } };
            wrap.CheckedChanged += (s, e) => { if (!loading) { settings.WrapAround = wrap.Checked; Apply(); } };
            FormClosed += (s, e) => shortcuts.CancelCapture();
            Fill();
        }

        static ListBox NewList() { return new ListBox { Width = 210, Height = 90, IntegralHeight = false }; }

        static Button NewButton(string text, Action click)
        {
            var b = new Button { Text = text, AutoSize = true };
            b.Click += (s, e) => click();
            return b;
        }

        static FlowLayoutPanel Row(params Control[] controls)
        {
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            row.Controls.AddRange(controls);
            return row;
        }

        Control Side(string title, ListBox list, bool isLeft)
        {
            var panel = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
            panel.Controls.Add(new Label { Text = title, AutoSize = true });
            panel.Controls.Add(list);
            panel.Controls.Add(Row(NewButton("Add...", () => Record(isLeft)), NewButton("Remove", () =>
            {
                var c = list.SelectedItem as Combo;
                if (c == null) return;
                settings.RemoveShortcut(c);
                Apply();
            })));
            return panel;
        }

        void Record(bool isLeft)
        {
            status.Text = "Press or swipe the shortcut for the " + (isLeft ? "previous" : "next") + " desktop now. Esc cancels.";
            status.ForeColor = Color.RoyalBlue;
            shortcuts.Capture(c =>
            {
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        if (c != null) settings.AddShortcut(isLeft, c);
                        Apply();
                        if (c != null) status.Text = "Added " + c + ".";
                    }));
                }
                catch (InvalidOperationException) { } // window closed meanwhile
            });
        }

        void Apply()
        {
            settings.Save();
            Fill();
        }

        void Fill()
        {
            loading = true;
            left.Items.Clear();
            left.Items.AddRange(settings.Left);
            right.Items.Clear();
            right.Items.AddRange(settings.Right);
            bring.SelectedIndex = Array.IndexOf(BringKeys, settings.BringKey);
            skip.Checked = settings.SkipExternalDesktop;
            wrap.Checked = settings.WrapAround;
            status.Text = Hint;
            status.ForeColor = SystemColors.ControlText;
            loading = false;
        }
    }
}
