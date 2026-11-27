using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MemoryAdvisor
{
    /// <summary>Native Windows Vista / 7 look: real buttons, command links, UAC shield, Explorer-style lists.</summary>
    static class Ui
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string app, string id);

        const int BCM_SETNOTE = 0x1609, BCM_SETSHIELD = 0x160C;

        public static readonly Font Body = new Font("Segoe UI", 9f);

        // The blue Windows used for the main heading of a dialog in Vista and 7.
        public static readonly Color HeadingBlue = Color.FromArgb(0, 51, 153);

        public static Label Heading(string text, float size = 12f) => new Label
        {
            Text = text, AutoSize = true, ForeColor = HeadingBlue, Font = new Font("Segoe UI", size), Margin = new Padding(3, 0, 3, 8)
        };

        public static Button Shield(string text)
        {
            var b = new Button { Text = text, AutoSize = true, FlatStyle = FlatStyle.System, MinimumSize = new Size(110, 26) };
            b.HandleCreated += (s, e) => SendMessage(b.Handle, BCM_SETSHIELD, IntPtr.Zero, (IntPtr)1);
            return b;
        }

        /// <summary>Shrinks a window that would not fit on the screen (small laptops), and centres it again.</summary>
        public static void FitToScreen(Form f)
        {
            f.Load += (s, e) =>
            {
                var wa = Screen.FromControl(f).WorkingArea;
                int w = Math.Min(f.Width, wa.Width - 40), h = Math.Min(f.Height, wa.Height - 40);
                if (w == f.Width && h == f.Height) return;
                f.Size = new Size(w, h);
                f.Location = new Point(wa.Left + (wa.Width - w) / 2, wa.Top + (wa.Height - h) / 2);
            };
        }

        public static Button Std(string text) => new Button { Text = text, AutoSize = true, FlatStyle = FlatStyle.System, MinimumSize = new Size(88, 26) };

        /// <summary>A grey dialog button bar with an etched line on top, buttons on the right.</summary>
        public static Panel ButtonBar(out FlowLayoutPanel buttons)
        {
            var bar = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = SystemColors.Control };
            var line = new Label { Dock = DockStyle.Top, Height = 2, BorderStyle = BorderStyle.Fixed3D };
            buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8, 10, 8, 0), WrapContents = false };
            bar.Controls.Add(buttons); bar.Controls.Add(line);
            return bar;
        }

        /// <summary>Gives every control under root the native look.</summary>
        public static void Classic(Control root)
        {
            foreach (Control c in root.Controls)
            {
                switch (c)
                {
                    case CommandLink _: break;
                    case Button b: b.FlatStyle = FlatStyle.System; b.Image = null; break;
                    case RadioButton r: r.FlatStyle = FlatStyle.System; break;
                    case CheckBox x: x.FlatStyle = FlatStyle.System; break;
                    case ComboBox cb: cb.FlatStyle = FlatStyle.System; break;
                    case ListView lv: lv.HandleCreated += (s, e) => SetWindowTheme(lv.Handle, "Explorer", null); if (lv.IsHandleCreated) SetWindowTheme(lv.Handle, "Explorer", null); break;
                }
                Classic(c);
            }
        }

        /// <summary>Vista command link: the button with a green arrow, a title and a grey note.</summary>
        public class CommandLink : Button
        {
            const int BS_COMMANDLINK = 0x0E;
            string note = "";
            public CommandLink(string text, string note)
            {
                FlatStyle = FlatStyle.System;
                Text = text; this.note = note;
                Size = new Size(420, 64);
            }
            protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.Style |= BS_COMMANDLINK; return cp; } }
            protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); SendMessage(Handle, BCM_SETNOTE, IntPtr.Zero, note); }
        }
    }
}
