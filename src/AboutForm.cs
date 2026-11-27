using System.Drawing;
using System.Windows.Forms;

namespace MemoryAdvisor
{
    /// <summary>Classic About box: icon, name, version, short description, OK.</summary>
    public class AboutForm : Form
    {
        public AboutForm()
        {
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "About Memory Advisor";
            Font = Ui.Body;
            ClientSize = new Size(440, 260);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;

            var body = new Panel { Dock = DockStyle.Fill, BackColor = SystemColors.Window, Padding = new Padding(20, 18, 20, 10) };
            var pic = new PictureBox { Image = Icons.App().ToBitmap(), SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(48, 48), Location = new Point(20, 20) };
            var text = new FlowLayoutPanel { Location = new Point(84, 18), Size = new Size(336, 180), FlowDirection = FlowDirection.TopDown, WrapContents = false };
            text.Controls.Add(Ui.Heading("Memory Advisor", 12f));
            text.Controls.Add(new Label { Text = "Version " + Application.ProductVersion, AutoSize = true, Margin = new Padding(3, 0, 3, 10) });
            text.Controls.Add(new Label
            {
                AutoSize = true, MaximumSize = new Size(320, 0), Margin = new Padding(3, 0, 3, 10),
                Text = "Shows what memory and storage this PC has, whether it can be upgraded, and what to buy. It also downloads more RAM. Sort of."
            });
            text.Controls.Add(new Label
            {
                AutoSize = true, MaximumSize = new Size(320, 0), ForeColor = Color.DimGray,
                Text = "Hardware detection and virtual memory work offline. Shopping links open in your browser."
            });
            body.Controls.Add(pic); body.Controls.Add(text);

            var bar = Ui.ButtonBar(out var buttons);
            var ok = Ui.Std("OK");
            ok.DialogResult = DialogResult.OK;
            buttons.Controls.Add(ok);
            AcceptButton = ok; CancelButton = ok;
            Controls.Add(body); Controls.Add(bar);
        }
    }
}
