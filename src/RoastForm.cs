using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace MemoryAdvisor
{
    public class RoastForm : Form
    {
        readonly HardwareInfo hw;
        readonly PageFileState pf;
        readonly AdviceSet adv;
        readonly ComboBox cbWho;
        readonly Label lblLevel;
        readonly RichTextBox rtb;
        readonly FlowLayoutPanel links;
        RoastResult current;

        public RoastForm(HardwareInfo hw, PageFileState pf, AdviceSet adv, int startWith = 0)
        {
            this.hw = hw; this.pf = pf; this.adv = adv;
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "Roast my PC";
            Font = Ui.Body;
            ClientSize = new Size(760, 960);
            MinimumSize = new Size(520, 420);
            StartPosition = FormStartPosition.CenterParent;
            try { Icon = Icons.App(); } catch { }

            var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(16, 12, 16, 0), WrapContents = false, BackColor = SystemColors.Window };
            top.Controls.Add(new Label { Text = "Roasting", AutoSize = true, Margin = new Padding(0, 6, 6, 0) });
            cbWho = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
            cbWho.Items.Add("This PC");
            cbWho.Items.AddRange(Roaster.SampleNames);
            cbWho.SelectedIndexChanged += (s, e) => Run();
            top.Controls.Add(cbWho);

            lblLevel = new Label { Dock = DockStyle.Top, AutoSize = false, Height = 44, Padding = new Padding(19, 12, 16, 0), Font = new Font("Segoe UI", 12f), ForeColor = Ui.HeadingBlue, BackColor = SystemColors.Window };

            rtb = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = SystemColors.Window, DetectUrls = false };
            var pad = new Panel { Dock = DockStyle.Fill, Padding = new Padding(22, 4, 16, 8), BackColor = SystemColors.Window };
            pad.Controls.Add(rtb);

            var bottom = Ui.ButtonBar(out var bottomButtons);
            var close = Ui.Std("Close");
            close.Click += (s, e) => Close();
            CancelButton = close;   // audit L9
            var copy = Ui.Std("Copy the roast");
            copy.Click += (s, e) =>
            {
                if (current == null) return;
                try { Clipboard.SetText(current.ToText()); copy.Text = "Copied"; }   // audit L19: the clipboard can be busy
                catch { copy.Text = "Clipboard busy: try again"; }
            };
            links = new FlowLayoutPanel { AutoSize = true, WrapContents = false, FlowDirection = FlowDirection.LeftToRight };
            bottomButtons.Controls.AddRange(new Control[] { close, copy, links });

            Controls.Add(pad); Controls.Add(bottom); Controls.Add(lblLevel); Controls.Add(top);
            Ui.Classic(this);
            Ui.FitToScreen(this);
            cbWho.SelectedIndex = Math.Max(0, Math.Min(startWith, cbWho.Items.Count - 1));
        }

        void Add(string text, bool bold = false, float size = 9f, Color? color = null)
        {
            rtb.SelectionStart = rtb.TextLength;
            rtb.SelectionFont = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular);
            rtb.SelectionColor = color ?? SystemColors.WindowText;
            rtb.AppendText(text);
        }

        void Run()
        {
            int i = cbWho.SelectedIndex;
            if (i <= 0) current = Roaster.Roast(hw, pf, adv, "This PC");
            else
            {
                var (shw, spf) = Roaster.Sample(i - 1);
                current = Roaster.Roast(shw, spf, Advisor.Build(shw, spf), Roaster.SampleNames[i - 1]);
            }
            lblLevel.Text = "Roast level: " + current.Level;
            
            rtb.Clear();
            if (i > 0) Add("This is a made-up sample PC, so you can see roasts your own PC doesn't earn.\n\n", false, 9f, Color.DimGray);
            foreach (var l in current.Lines)
            {
                Add(l.Joke + "\n", true, 10f);
                if (l.Fact.Length > 0) Add(l.Fact + "\n", false, 9f, Color.DimGray);
                if (l.Fix.Length > 0) { Add("Fix: ", true); Add(l.Fix + "\n"); }
                Add("\n", false, 6f);
            }
            rtb.SelectionStart = 0;

            links.Controls.Clear();
            foreach (var l in current.Lines)
            {
                if (l.Link.Length == 0) continue;
                var b = Ui.Std(l.LinkText);
                var url = l.Link;
                b.Click += (s, e) => { try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch (Exception ex) { MessageBox.Show(this, ex.Message); } };
                links.Controls.Add(b);
            }
        }
    }
}
