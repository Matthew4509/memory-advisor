using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MemoryAdvisor
{
    public class MainForm : Form
    {
        HardwareInfo hw;
        PageFileState pf;
        AdviceSet adv = new AdviceSet();
        BenchResult lastBench;
        bool analysed;
        MenuItem miRoast, miSpeed, miSave;

        TabControl tabs;
        TabPage tabOverview, tabMemory, tabStorage, tabVm, tabUpgrades, tabSpeed;
        RichTextBox rtbOverview, rtbAdvice, rtbSpeed;
        ListView lvMem, lvDisk, lvShop;
        TextBox txtMemNotes, txtVmState;
        RadioButton rbAuto, rbDrive, rbCustom;
        ComboBox cbVmDrive, cbSpeedDrive;
        NumericUpDown numInit, numMax;
        Label lblRec, lblVmStatus;
        Button btnSpeed, btnRestore;
        ProgressBar speedBar;
        ToolStripStatusLabel status;

        class VolItem { public VolumeInfo V; public override string ToString() => V.Describe(); }

        public MainForm()
        {
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "Memory Advisor";
            Font = Ui.Body;
            Size = new Size(1180, 790);
            MinimumSize = new Size(760, 520);
            StartPosition = FormStartPosition.CenterScreen;
            try { Icon = Icons.App(); } catch { }
            BuildUi();
            Ui.FitToScreen(this);
            Shown += (s, e) => { if (Environment.GetCommandLineArgs().Contains("--preview-analysed")) analysed = true; RefreshAll(); };
        }

        // ---------------- layout ----------------

        void BuildUi()
        {
            // The real Windows menu bar (native), not the Office-style one WinForms draws.
            var mFile = new MenuItem("&File");
            mFile.MenuItems.Add(miSave = new MenuItem("&Save report...", (s, e) => SaveReport(), Shortcut.CtrlS));
            mFile.MenuItems.Add(new MenuItem("-"));
            mFile.MenuItems.Add(new MenuItem("E&xit", (s, e) => Close()));
            var mTools = new MenuItem("&Tools");
            mTools.MenuItems.Add(new MenuItem("&Analyse...", (s, e) => OpenJoke()));
            mTools.MenuItems.Add(new MenuItem("&Refresh", (s, e) => RefreshAll(), Shortcut.F5));
            mTools.MenuItems.Add(new MenuItem("-"));
            mTools.MenuItems.Add(miSpeed = new MenuItem("Run &speed test", (s, e) => { tabs.SelectedTab = tabSpeed; RunSpeedTest(); }));
            mTools.MenuItems.Add(miRoast = new MenuItem("Roast my &PC...", (s, e) => OpenRoast()));
            mTools.MenuItems.Add(new MenuItem("-"));
            mTools.MenuItems.Add(new MenuItem("R&estore original page file setting", (s, e) => RestorePagefile()));
            mTools.MenuItems.Add(new MenuItem("Open Windows &Performance Options", (s, e) => Open("SystemPropertiesPerformance.exe")));
            var mHelp = new MenuItem("&Help");
            mHelp.MenuItems.Add(new MenuItem("&About Memory Advisor", (s, e) => { using (var a = new AboutForm()) a.ShowDialog(this); }));
            Menu = new MainMenu(new[] { mFile, mTools, mHelp });
            var strip = new StatusStrip { RenderMode = ToolStripRenderMode.System };
            status = new ToolStripStatusLabel("Starting...") { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
            strip.Items.Add(status);
            strip.Items.Add(new ToolStripStatusLabel(PageFileState.IsAdmin() ? "Running as admin" : "Admin rights asked for only when saving changes"));

            tabs = new TabControl { Dock = DockStyle.Fill, Padding = new Point(12, 4), DrawMode = TabDrawMode.OwnerDrawFixed };
            tabs.DrawItem += DrawTab;
            tabs.Selecting += (s, e) => { if (!analysed && e.TabPage != tabOverview) { e.Cancel = true; status.Text = "Run Analyse first. The other tabs open once it has looked at your PC."; } };
            tabOverview = new TabPage("Overview"); tabMemory = new TabPage("Memory"); tabStorage = new TabPage("Storage");
            tabVm = new TabPage("Virtual memory"); tabUpgrades = new TabPage("Upgrades and parts"); tabSpeed = new TabPage("Speed test");
            tabs.TabPages.AddRange(new[] { tabOverview, tabMemory, tabStorage, tabVm, tabUpgrades, tabSpeed });

            BuildOverview(); BuildMemory(); BuildStorage(); BuildVm(); BuildUpgrades(); BuildSpeed();

            var tabPad = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8, 6, 8, 4) };
            tabPad.Controls.Add(tabs);
            Controls.Add(tabPad); Controls.Add(strip);
            Ui.Classic(this);
        }

        static RichTextBox Rich() => new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = SystemColors.Window, Font = new Font("Segoe UI", 9.75f), DetectUrls = false };

        static ListView List(params (string name, int width)[] cols)
        {
            var lv = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, GridLines = true, HideSelection = false };
            foreach (var c in cols) lv.Columns.Add(c.name, c.width);
            return lv;
        }

        void BuildOverview()
        {
            rtbOverview = Rich();
            // One clear button, centred in the top of the page.
            var hero = new TableLayoutPanel { Dock = DockStyle.Top, Height = 230, BackColor = SystemColors.Window, ColumnCount = 1, RowCount = 2, Padding = new Padding(0, 36, 0, 36) };
            hero.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            hero.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            var ask = new Label { Text = "Need more RAM? Run Analyse and then it can download what you need.", AutoSize = true, ForeColor = Ui.HeadingBlue, Font = new Font("Segoe UI", 12f), Anchor = AnchorStyles.Bottom, Margin = new Padding(3, 3, 3, 14) };
            var big = new Button { Text = "Analyse", Size = new Size(240, 50), Font = new Font("Segoe UI", 13f), FlatStyle = FlatStyle.System, Anchor = AnchorStyles.Top };
            big.Click += (s, e) => OpenJoke();
            hero.Controls.Add(ask, 0, 0); hero.Controls.Add(big, 0, 1);
            var line = new Label { Dock = DockStyle.Top, Height = 2, BorderStyle = BorderStyle.Fixed3D };
            var pad = new Panel { Dock = DockStyle.Fill, Padding = new Padding(18, 10, 16, 8), BackColor = SystemColors.Window };
            pad.Controls.Add(rtbOverview);
            tabOverview.Controls.Add(pad); tabOverview.Controls.Add(line); tabOverview.Controls.Add(hero);
        }

        void BuildMemory()
        {
            lvMem = List(("Slot", 120), ("Size", 70), ("Type", 70), ("Rated speed", 95), ("Running at", 90), ("Form", 130), ("Maker", 110), ("Part number", 170), ("Notes", 160));
            txtMemNotes = new TextBox { Dock = DockStyle.Bottom, Multiline = true, ReadOnly = true, Height = 130, ScrollBars = ScrollBars.Vertical, BackColor = SystemColors.Window };
            tabMemory.Controls.Add(lvMem); tabMemory.Controls.Add(txtMemNotes);
        }

        void BuildStorage()
        {
            lvDisk = List(("Disk", 50), ("Name", 230), ("Type", 140), ("Connection", 90), ("Size", 80), ("Drives", 300), ("How sure", 140));
            tabStorage.Controls.Add(lvDisk);
        }

        void BuildVm()
        {
            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(8) };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52));
            txtVmState = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = SystemColors.Window, Font = new Font("Consolas", 9.75f) };
            var right = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(10, 0, 0, 0) };

            rbAuto = new RadioButton { Text = "Let Windows manage all drives (best for most people)", AutoSize = true };
            rbDrive = new RadioButton { Text = "Windows picks the size, on the drive below", AutoSize = true };
            rbCustom = new RadioButton { Text = "Custom size, on the drive below", AutoSize = true };
            cbVmDrive = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 420 };
            numInit = new NumericUpDown { Minimum = 16, Maximum = 1048576, Increment = 1024, Width = 120, ThousandsSeparator = true };
            numMax = new NumericUpDown { Minimum = 16, Maximum = 1048576, Increment = 1024, Width = 120, ThousandsSeparator = true };
            var sizes = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 6, 0, 0) };
            sizes.Controls.Add(new Label { Text = "Starting size (MB)", AutoSize = true, Margin = new Padding(0, 6, 4, 0) });
            sizes.Controls.Add(numInit);
            sizes.Controls.Add(new Label { Text = "Largest size (MB)", AutoSize = true, Margin = new Padding(14, 6, 4, 0) });
            sizes.Controls.Add(numMax);
            var btnRec = new Button { Text = "Use recommended sizes", AutoSize = true };
            btnRec.Click += (s, e) => UseRecommended();
            lblRec = new Label { AutoSize = true, MaximumSize = new Size(460, 0), ForeColor = Color.DimGray, Margin = new Padding(3, 4, 3, 10) };
            var btnApply = Ui.Shield("Save change");
            btnApply.Click += (s, e) => ApplyVm();
            btnRestore = new Button { Text = "Restore original setting", AutoSize = true };
            btnRestore.Click += (s, e) => RestorePagefile();
            var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            buttons.Controls.Add(btnApply); buttons.Controls.Add(btnRestore);
            lblVmStatus = new Label { AutoSize = true, MaximumSize = new Size(460, 0), Margin = new Padding(3, 8, 3, 3) };

            EventHandler modeChanged = (s, e) => { cbVmDrive.Enabled = !rbAuto.Checked; numInit.Enabled = numMax.Enabled = btnRec.Enabled = rbCustom.Checked; };
            rbAuto.CheckedChanged += modeChanged; rbDrive.CheckedChanged += modeChanged; rbCustom.CheckedChanged += modeChanged;
            cbVmDrive.SelectedIndexChanged += (s, e) => VmDriveChanged();

            right.Controls.AddRange(new Control[] {
                Ui.Heading("Change virtual memory"),
                rbAuto, rbDrive, rbCustom,
                new Label { Text = "Drive", AutoSize = true, Margin = new Padding(3, 10, 3, 2) }, cbVmDrive,
                sizes, btnRec, lblRec, buttons, lblVmStatus });
            grid.Controls.Add(txtVmState, 0, 0); grid.Controls.Add(right, 1, 0);
            tabVm.Controls.Add(grid);
        }

        void BuildUpgrades()
        {
            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, Padding = new Padding(8) };
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 58));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 42));
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            rtbAdvice = Rich();
            lvShop = List(("What to buy", 330), ("Qty", 45), ("How sure", 360), ("Search words", 220));
            lvShop.DoubleClick += (s, e) => OpenShop(Shops.Current[0]);
            var bar = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Margin = new Padding(0, 6, 0, 0) };
            // Shops follow the Windows region; the search words work in any shop.
            foreach (var shop in Shops.Current)
            {
                var b = new Button { Text = shop.Button, AutoSize = true };
                var target = shop;
                b.Click += (s, e) => OpenShop(target);
                bar.Controls.Add(b);
            }
            var copy = new Button { Text = "Copy search words", AutoSize = true };
            copy.Click += (s, e) => CopySearchWords();
            bar.Controls.Add(copy);
            bar.Controls.Add(new Label { Text = "Opens a live search in your browser, or paste the words into any shop. Prices aren't built in yet.", AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(10, 9, 0, 0) });
            grid.Controls.Add(rtbAdvice, 0, 0); grid.Controls.Add(lvShop, 0, 1); grid.Controls.Add(bar, 0, 2);
            tabUpgrades.Controls.Add(grid);
        }

        void BuildSpeed()
        {
            var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8), WrapContents = false };
            cbSpeedDrive = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 420 };
            btnSpeed = new Button { Text = "Run 20-second test", AutoSize = true, Image = Icons.Gauge(), TextImageRelation = TextImageRelation.ImageBeforeText };
            btnSpeed.Click += (s, e) => RunSpeedTest();
            speedBar = new ProgressBar { Width = 160, Style = ProgressBarStyle.Marquee, Visible = false, Margin = new Padding(10, 8, 0, 0) };
            top.Controls.Add(new Label { Text = "Drive", AutoSize = true, Margin = new Padding(0, 7, 4, 0) });
            top.Controls.Add(cbSpeedDrive); top.Controls.Add(btnSpeed); top.Controls.Add(speedBar);
            rtbSpeed = Rich(); rtbSpeed.Font = new Font("Consolas", 9.75f);
            var pad = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12), BackColor = SystemColors.Window };
            pad.Controls.Add(rtbSpeed);
            tabSpeed.Controls.Add(pad); tabSpeed.Controls.Add(top);
        }

        // ---------------- data ----------------

        bool refreshing;
        async void RefreshAll()
        {
            if (refreshing) return;
            refreshing = true;
            UseWaitCursor = true;
            status.Text = "Reading your hardware...";
            try
            {
                // Audit P1-16: read hardware off the window's thread so a slow WMI can't freeze it.
                var got = await Task.Run(() => { var h = HardwareInfo.Detect(); var p = PageFileState.Read(h.Problems); return (h, p); });
                hw = got.h; pf = got.p;
                adv = Advisor.Build(hw, pf);
                FillOverview(); FillMemory(); FillStorage(); FillVm(); FillUpgrades(); FillSpeedDrives();
                status.Text = !analysed ? "Click Analyse to start." : hw.Problems.Count > 0 ? $"Done. {hw.Problems.Count} thing(s) Windows wouldn't report: see the report." : "Done. Everything read from this PC, offline.";
                ApplyLock();
            }
            catch (Exception e) { status.Text = "Problem reading hardware: " + e.Message; }
            finally { UseWaitCursor = false; refreshing = false; }
        }

        async void RefreshPagefile()
        {
            // Off the window's thread: WMI can be slow (audit 2nd pass, item 19).
            var fresh = await Task.Run(() => PageFileState.Read(null));
            if (IsDisposed) return;
            pf = fresh;
            adv = Advisor.Build(hw, pf);
            FillOverview(); FillVm(); FillUpgrades();
        }

        static void Add(RichTextBox r, string text, bool bold = false, float size = 0, Color? color = null)
        {
            r.SelectionStart = r.TextLength;
            r.SelectionFont = new Font(r.Font.FontFamily, size > 0 ? size : r.Font.Size, bold ? FontStyle.Bold : FontStyle.Regular);
            r.SelectionColor = color ?? r.ForeColor;
            r.AppendText(text);
        }

        void FillOverview()
        {
            var r = rtbOverview; r.Clear();
            if (!analysed)
            {
                // Greyed out until Analyse has run.
                var grey = SystemColors.GrayText;
                foreach (var (head, rows) in new[] {
                    ("This computer", new[] { "Computer", "Processor", "Windows" }),
                    ("Memory (RAM)", new[] { "Installed", "Slots", "Can it take more?" }),
                    ("Storage", new[] { "Windows drive", "Other drives" }),
                    ("Virtual memory", new[] { "Setting", "In use" }) })
                {
                    Add(r, head + "\n", false, 12f, grey);
                    foreach (var row in rows) Add(r, row + ":  --\n", false, 0, grey);
                    Add(r, "\n");
                }
                return;
            }
            Add(r, "This computer\n", false, 12f, Ui.HeadingBlue);
            Add(r, $"{(hw.PcMaker + " " + hw.PcModel).Trim()} ({(hw.IsLaptop ? "laptop" : "desktop")})\n");
            Add(r, $"Processor: {hw.Cpu} ({hw.Cores} cores, {hw.Threads} threads)\n");
            Add(r, $"Windows: {hw.Os}, build {hw.OsBuild}\n\n");

            Add(r, "Memory (RAM)\n", false, 12f, Ui.HeadingBlue);
            if (hw.Modules.Count > 0)
            {
                var speeds = hw.Modules.Select(m => m.RunningMTs > 0 ? m.RunningMTs : m.RatedMTs).Where(x => x > 0).ToList();
                Add(r, $"{Fmt.Gb(hw.InstalledRam)} {hw.MainType}" + (speeds.Count > 0 ? $" running at {speeds.Min()} MT/s" : "") +
                       $", {hw.Modules.Count} stick{(hw.Modules.Count == 1 ? "" : "s")}" + (hw.Slots > 0 ? $" in {hw.Slots} slots" : "") + "\n");
            }
            else Add(r, $"{Fmt.Gb(hw.VisibleRam)} (Windows didn't list the sticks)\n");
            Add(r, "Can it take more?  ", true); Add(r, adv.RamVerdict + "\n\n");

            Add(r, "Storage\n", false, 12f, Ui.HeadingBlue);
            foreach (var v in hw.Volumes) Add(r, v.Describe() + (v.IsSystem ? "   (Windows)" : "") + "\n");
            Add(r, adv.StorageVerdict + "\n\n");

            Add(r, "Virtual memory\n", false, 12f, Ui.HeadingBlue);
            Add(r, pf.Automatic ? "Windows manages it automatically.\n" : pf.Disabled ? "Turned off.\n" : string.Join("\n", pf.Entries.Select(e => e.Describe())) + "\n");
            Add(r, $"Programs are using {Fmt.Gb(pf.CommitTotal)} right now. Windows can hold {Fmt.Gb(pf.CommitLimit)} before it runs out (real RAM plus virtual memory).");

            // The detailed advice lives in the Upgrades and parts tab.
        }

        void FillMemory()
        {
            lvMem.BeginUpdate(); lvMem.Items.Clear();
            foreach (var m in hw.Modules)
            {
                var notes = new List<string>();
                if (m.LikelySoldered) notes.Add("likely soldered");
                if (!m.TypeVerified) notes.Add("type not reported");
                lvMem.Items.Add(new ListViewItem(new[] {
                    m.Slot + (m.Bank.Length > 0 && m.Bank != m.Slot ? " / " + m.Bank : ""), Fmt.Gb(m.Bytes), m.Type,
                    m.RatedMTs > 0 ? m.RatedMTs + " MT/s" : "not reported", m.RunningMTs > 0 ? m.RunningMTs + " MT/s" : "not reported",
                    m.FormFactor, m.Maker.Length > 0 ? m.Maker : "not reported", m.PartNumber.Length > 0 ? m.PartNumber : "not reported", string.Join(", ", notes) }));
            }
            lvMem.EndUpdate();
            var t = new List<string>
            {
                hw.Slots > 0 ? $"Slots: {hw.Modules.Count} used of {hw.Slots}. Reported by the board; not verified." : "Slots: not reported by the board.",
                hw.BoardMax > 0 ? $"Board-reported maximum: {Fmt.Gb(hw.BoardMax)}. Not verified: check the board manual and processor spec page." : "Board-reported maximum: not reported.",
                $"Installed: {Fmt.Gb(hw.InstalledRam)}. Windows can use: {Fmt.Gb(hw.VisibleRam)} (some is kept for built-in graphics or hardware).",
                $"Board: {hw.BoardName}.  BIOS: {hw.Bios} {hw.BiosDate}".Trim(),
            };
            txtMemNotes.Text = string.Join(Environment.NewLine, t);
        }

        void FillStorage()
        {
            lvDisk.BeginUpdate(); lvDisk.Items.Clear();
            foreach (var d in hw.Disks)
            {
                var vols = hw.Volumes.Where(v => v.Disk == d).Select(v => $"{v.Letter}: {Fmt.Gb(v.Free)} free of {Fmt.Gb(v.Total)}");
                lvDisk.Items.Add(new ListViewItem(new[] { d.Number >= 0 ? d.Number.ToString() : "?", d.Name, d.Kind, d.Bus, Fmt.Gb(d.Bytes), string.Join("; ", vols), d.KindVerified ? "Reported by Windows" : "Type not reported" }));
            }
            foreach (var v in hw.Volumes.Where(v => v.Disk == null))
                lvDisk.Items.Add(new ListViewItem(new[] { "?", "(couldn't match to a disk)", "Unknown", "", "", $"{v.Letter}: {Fmt.Gb(v.Free)} free of {Fmt.Gb(v.Total)}", "Not reported" }));
            lvDisk.EndUpdate();
        }

        void FillVm()
        {
            var t = new List<string> { "SAVED SETTING (used from the next start)" };
            if (pf.Disabled) t.Add("  No page file: virtual memory is off.");
            foreach (var e in pf.Entries) t.Add("  " + e.Describe());
            t.Add(""); t.Add("IN USE RIGHT NOW");
            if (pf.InUse.Count == 0) t.Add("  none reported");
            foreach (var u in pf.InUse)
            {
                var v = hw.Vol(u.Drive);
                t.Add($"  {u.Path}  ({v?.KindText ?? "drive type unknown"})");
                t.Add($"    {u.AllocMb:N0} MB set aside, {u.UsedMb:N0} MB used, peak {u.PeakMb:N0} MB");
            }
            t.Add(""); t.Add("MEMORY");
            t.Add($"  Real RAM:              {Fmt.Gb(pf.PhysTotal)} ({Fmt.Gb(pf.PhysAvail)} free)");
            t.Add($"  Programs using now:    {Fmt.Gb(pf.CommitTotal)}");
            t.Add($"  Highest since start:   {Fmt.Gb(pf.CommitPeak)}");
            t.Add($"  Limit before running out: {Fmt.Gb(pf.CommitLimit)}");
            t.Add(""); t.Add("BACKUP");
            t.Add(pf.BackupExists ? "  " + pf.BackupInfo : "  None. Memory Advisor saves your original setting before its first change.");
            txtVmState.Text = string.Join(Environment.NewLine, t);

            cbVmDrive.Items.Clear();
            foreach (var v in hw.Volumes.Where(x => x.Disk == null || !x.Disk.IsRemovable)) cbVmDrive.Items.Add(new VolItem { V = v });
            var cur = pf.Drives(hw.SystemDrive).FirstOrDefault();
            var pick = cbVmDrive.Items.Cast<VolItem>().FirstOrDefault(i => i.V.Letter == cur) ?? cbVmDrive.Items.Cast<VolItem>().FirstOrDefault();
            if (pick != null) cbVmDrive.SelectedItem = pick;

            var entry = pf.Entries.FirstOrDefault(e => e.Drive == cur);
            if (pf.Automatic) rbAuto.Checked = true;
            else if (pf.Disabled) rbDrive.Checked = true;   // audit L6: "off" is not "Windows manages it"
            else if (entry != null && entry.WindowsSized) rbDrive.Checked = true;
            else rbCustom.Checked = true;
            if (entry != null && !entry.WindowsSized)
            {
                numInit.Value = (decimal)Fmt.Clamp(entry.InitMb, (double)numInit.Minimum, (double)numInit.Maximum);
                numMax.Value = (decimal)Fmt.Clamp(entry.MaxMb, (double)numMax.Minimum, (double)numMax.Maximum);
            }
            else FillRecommended(true);
            btnRestore.Enabled = pf.BackupExists;
            lblVmStatus.Text = pf.Disabled ? "Virtual memory is turned off at the moment." : pf.BackupExists ? "Changes made by Memory Advisor take effect after a restart." : "";
        }

        void VmDriveChanged()
        {
            // Audit P1-14: show the chosen drive's own sizes, never the last drive's.
            if (!(cbVmDrive.SelectedItem is VolItem vi)) return;
            var e = pf.Entries.FirstOrDefault(x => x.Drive == vi.V.Letter);
            if (e != null && !e.WindowsSized)
            {
                numInit.Value = (decimal)Fmt.Clamp(e.InitMb, (double)numInit.Minimum, (double)numInit.Maximum);
                numMax.Value = (decimal)Fmt.Clamp(e.MaxMb, (double)numMax.Minimum, (double)numMax.Maximum);
                FillRecommended(false);
            }
            else FillRecommended(true);
        }

        void UseRecommended()
        {
            if (!(cbVmDrive.SelectedItem is VolItem vi)) return;
            var (init, max, _) = Advisor.Recommend(hw, pf, vi.V.Letter);
            if (max == 0) { rbAuto.Checked = true; status.Text = "Recommended: let Windows manage virtual memory. See the note under the sizes."; }
            FillRecommended(max > 0);
        }

        void FillRecommended(bool setValues)
        {
            if (!(cbVmDrive.SelectedItem is VolItem vi)) return;
            var (init, max, why) = Advisor.Recommend(hw, pf, vi.V.Letter);
            lblRec.Text = max == 0 ? why : $"Recommended for {vi.V.Letter}: {init:N0} MB to {max:N0} MB. {why}";
            if (setValues && max > 0)
            {
                numInit.Value = (decimal)Fmt.Clamp(init, (double)numInit.Minimum, (double)numInit.Maximum);
                numMax.Value = (decimal)Fmt.Clamp(max, (double)numMax.Minimum, (double)numMax.Maximum);
            }
        }

        void FillUpgrades()
        {
            var r = rtbAdvice; r.Clear();
            Add(r, "RAM: ", true); Add(r, adv.RamVerdict + "\n");
            Add(r, "Storage: ", true); Add(r, adv.StorageVerdict + "\n\n");
            foreach (var a in adv.Items)
            {
                Add(r, a.Title + "\n", false, 11f, Ui.HeadingBlue);
                Add(r, a.Body + "\n");
                Add(r, a.Confidence + "\n\n", false, 9f, Color.DimGray);
            }
            lvShop.BeginUpdate(); lvShop.Items.Clear();
            foreach (var i in adv.Shop) lvShop.Items.Add(new ListViewItem(new[] { i.What, i.Qty.ToString(), i.Match, i.Query }) { Tag = i });
            if (adv.Shop.Count == 0) lvShop.Items.Add(new ListViewItem(new[] { "Nothing to buy: see the advice above.", "", "", "" }));
            else lvShop.Items[0].Selected = true;
            lvShop.EndUpdate();
        }

        void FillSpeedDrives()
        {
            cbSpeedDrive.Items.Clear();
            foreach (var v in hw.Volumes) cbSpeedDrive.Items.Add(new VolItem { V = v });
            var pick = cbSpeedDrive.Items.Cast<VolItem>().FirstOrDefault(i => i.V.IsSystem) ?? cbSpeedDrive.Items.Cast<VolItem>().FirstOrDefault();
            if (pick != null) cbSpeedDrive.SelectedItem = pick;
            if (rtbSpeed.TextLength == 0)
                rtbSpeed.Text = "Compares your real RAM with a drive, using the same kind of small, scattered reads virtual memory does.\n\n" +
                                "It writes a test file of up to 1 GB (deleted afterwards), reads it back for about 20 seconds, then shows the results here.";
        }

        // ---------------- actions ----------------

        void OpenJoke()
        {
            if (hw == null) { status.Text = "Still reading your hardware. Analyse will be ready in a moment."; return; }
            // Audit P1-12: the speed test and Analyse share the same test file and memory.
            if (!btnSpeed.Enabled) { MessageBox.Show(this, "The speed test is still running. Analyse can start when it finishes.", "Analyse", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            using (var j = new JokeForm(hw, pf, adv))
            {
                j.ShowDialog(this);
                if (j.ScanDone)
                {
                    hw = j.Hw; pf = j.Pf; adv = Advisor.Build(hw, pf);
                    if (!analysed) { analysed = true; status.Text = "Analysed. Every tab is open now."; }
                    FillOverview(); FillMemory(); FillStorage(); FillVm(); FillUpgrades(); FillSpeedDrives();
                    ApplyLock();
                }
                if (j.LastBench != null) { lastBench = j.LastBench; rtbSpeed.Text = lastBench.Describe(); }
                if (j.Changed) RefreshPagefile();
                if (j.WantAdvice) tabs.SelectedTab = tabUpgrades;
            }
        }

        void ApplyLock()
        {
            miRoast.Enabled = miSpeed.Enabled = miSave.Enabled = analysed;
            if (!analysed) tabs.SelectedTab = tabOverview;
            tabs.Invalidate();
        }

        void DrawTab(object sender, DrawItemEventArgs e)
        {
            // Windows can ask for a tab that isn't in the list (for example -1 during a click). Draw nothing then:
            // throwing inside this callback ends the whole process.
            if (e.Index < 0 || e.Index >= tabs.TabPages.Count) return;
            var page = tabs.TabPages[e.Index];
            bool off = !analysed && page != tabOverview;
            var rect = e.Bounds;
            if (e.Index == tabs.SelectedIndex) rect.Offset(0, -1);
            TextRenderer.DrawText(e.Graphics, page.Text, tabs.Font, rect, off ? SystemColors.GrayText : SystemColors.ControlText,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }

        void OpenRoast()
        {
            if (hw == null) return;
            using (var r = new RoastForm(hw, pf, adv)) r.ShowDialog(this);
        }

        /// <summary>Runs an admin step without freezing the window (audit P1-13).</summary>
        async Task<int> Elevated(Func<Task<int>> run)
        {
            Enabled = false; UseWaitCursor = true;
            try { return await run(); }
            finally { Enabled = true; UseWaitCursor = false; Activate(); }
        }

        async void ApplyVm()
        {
            // Audit P1-4: read the setting again now, so a change made elsewhere isn't written over.
            // The window is disabled while reading, so a double click or a close can't start a second change.
            Enabled = false;
            PageFileState fresh;
            try { fresh = await Task.Run(() => PageFileState.Read(null)); }
            finally { if (!IsDisposed) Enabled = true; }
            if (IsDisposed) return;
            if (fresh.ReadFailed) { MessageBox.Show(this, "Windows wouldn't let Memory Advisor read the current virtual memory setting, so nothing was changed.", "Not changed", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            string[] lines;
            string words;
            if (rbAuto.Checked) { lines = new[] { @"?:\pagefile.sys" }; words = "Windows manages virtual memory on all drives automatically."; }
            else
            {
                if (!(cbVmDrive.SelectedItem is VolItem vi)) return;
                char d = vi.V.Letter;
                int init = rbCustom.Checked ? (int)numInit.Value : 0, max = rbCustom.Checked ? (int)numMax.Value : 0;
                if (rbCustom.Checked && init > max) { MessageBox.Show(this, "The starting size can't be bigger than the largest size.", "Virtual memory", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                if (rbCustom.Checked && d == hw.SystemDrive && max < 1024 && MessageBox.Show(this, $"Under 1,024 MB on {d}: means Windows can't save crash details if it ever crashes. Continue?", "Virtual memory", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                var check = Advisor.CheckTarget(hw, fresh, d, rbCustom.Checked ? max : -1);
                if (check.Refused) { MessageBox.Show(this, check.Message, "Not changed", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                if (check.Warning.Length > 0 && MessageBox.Show(this, check.Warning + "\n\nSave this anyway?", "Virtual memory", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
                lines = Advisor.BuildLines(fresh, hw.SystemDrive, d, init, max);
                words = string.Join("\n", lines.Select(l => PageFileEntry.Parse(l).Describe()));
            }
            if (MessageBox.Show(this, "Windows will use this from the next restart:\n\n" + words +
                    "\n\n" + (fresh.BackupExists ? "Your original setting is already backed up." : "Your current setting is saved first, so you can restore it."),
                    "Save virtual memory change", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            int code = await Elevated(() => PageFileState.ApplyAsync(lines, this));
            if (code == -1) { status.Text = "Not changed: admin rights weren't given."; return; }
            if (code != 0) { MessageBox.Show(this, "Windows didn't save the change: " + PageFileState.LastError(), "Not changed", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
            RefreshPagefile();
            lblVmStatus.Text = "Saved. Restart Windows for it to take effect.";
            status.Text = "Virtual memory change saved. Restart to use it.";
        }

        async void RestorePagefile()
        {
            Enabled = false;
            PageFileState fresh;
            try { fresh = await Task.Run(() => PageFileState.Read(null)); }
            finally { if (!IsDisposed) Enabled = true; }
            if (IsDisposed) return;
            if (!fresh.BackupExists) { MessageBox.Show(this, "There's no saved setting to go back to. Memory Advisor hasn't changed anything yet.", "Restore", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            if (MessageBox.Show(this, "Put virtual memory back to the original setting, from before Memory Advisor's first change?\n\n" +
                    "Any later changes made with Memory Advisor are undone too.\n\n" + fresh.BackupInfo, "Restore original setting", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            int code = await Elevated(() => PageFileState.RestoreAsync(this));
            if (code == -1) { status.Text = "Not restored: admin rights weren't given."; return; }
            if (code != 0) { MessageBox.Show(this, "Couldn't restore: " + PageFileState.LastError(), "Restore", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
            RefreshPagefile();
            status.Text = "Original setting restored. Restart Windows for it to take effect.";
            lblVmStatus.Text = "Restored. Restart Windows for it to take effect.";
        }

        void RunSpeedTest()
        {
            if (!(cbSpeedDrive.SelectedItem is VolItem vi) || !btnSpeed.Enabled) return;
            btnSpeed.Enabled = false; speedBar.Visible = true;
            rtbSpeed.Text = "Testing... (about 20 seconds)";
            var v = vi.V;
            Task.Run(() => Bench.Run(v.Letter, v.Free, TimeSpan.FromSeconds(20), CancellationToken.None,
                    (r, stage) => { try { BeginInvoke((Action)(() => status.Text = "Speed test: " + stage)); } catch { } }))
                .ContinueWith(t => { if (t.IsFaulted || IsDisposed) Bench.Free(); try { BeginInvoke((Action)(() =>
                {
                    btnSpeed.Enabled = true; speedBar.Visible = false;
                    Bench.Free();   // audit L8: free the test memory on failure too
                    if (t.IsFaulted) { rtbSpeed.Text = "The test failed: " + t.Exception.GetBaseException().Message; return; }
                    lastBench = t.Result; lastBench.DiskKind = v.KindText;
                    rtbSpeed.Text = $"Drive {v.Letter}: is {v.KindText}.\n\n" + lastBench.Describe();
                    status.Text = "Speed test done.";
                })); } catch { } });
        }
        void OpenShop(Shop shop)
        {
            if (lvShop.SelectedItems.Count == 0 || !(lvShop.SelectedItems[0].Tag is ShopItem item)) { status.Text = "Pick an item in the list first."; return; }
            Open(shop.UrlFor(item.Query));
        }

        void CopySearchWords()
        {
            if (lvShop.SelectedItems.Count == 0 || !(lvShop.SelectedItems[0].Tag is ShopItem item)) { status.Text = "Pick an item in the list first."; return; }
            try { Clipboard.SetText(item.Query); status.Text = "Copied: " + item.Query; }
            catch { status.Text = "The clipboard is busy. Try again."; }
        }

        void SaveReport()
        {
            if (hw == null) return;
            using (var d = new SaveFileDialog { Filter = "Text file|*.txt", FileName = $"Memory report {DateTime.Now:yyyy-MM-dd}.txt" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                try { File.WriteAllText(d.FileName, Report.Build(hw, pf, adv, lastBench)); status.Text = "Report saved to " + d.FileName; }
                catch (Exception ex) { MessageBox.Show(this, "Couldn't save the report: " + ex.Message, "Save report", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            }
        }

        void Open(string target)
        {
            try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
            catch (Exception e) { MessageBox.Show(this, "Couldn't open it: " + e.Message, "Memory Advisor"); }
        }
    }
}
