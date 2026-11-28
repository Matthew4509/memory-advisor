using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MemoryAdvisor
{
    public class JokeForm : Form
    {
        HardwareInfo hw;
        PageFileState pf;
        AdviceSet adv;

        Panel pScan, pVerdict, pRun, pReveal;
        Panel scanBar, verdictBar, revealBar, runBar;
        // scan page
        ListView lvScan;
        ProgressBar scanProgress;
        Label lblTally;
        Button btnScanSkip, btnNext;
        System.Windows.Forms.Timer scanTimer;
        List<ScanStep> steps = new List<ScanStep>();
        int stepIx = -1;
        DateTime stepStarted;
        double totalSeconds, doneSeconds;
        long tallyBytes; int tallySticks, tallyEmpty; readonly HashSet<string> tallyTypes = new HashSet<string>();
        // verdict page
        FlowLayoutPanel verdictBody;
        ComboBox cbGb;
        Label lblEta;
        Dictionary<int, JokePlan> allowed = new Dictionary<int, JokePlan>();
        // download + reveal
        Label lblCaption, lblLive, lblTime;
        ProgressBar bar;
        Button btnSkip;
        RichTextBox rtb;
        System.Windows.Forms.Timer timer;
        CancellationTokenSource cts;
        DateTime started;
        TimeSpan duration;
        volatile BenchResult live;
        volatile string stage = "";
        JokePlan plan;
        int gb, captionIx = -1;

        public bool Changed, WantAdvice, ScanDone;
        // Preview (screenshots and demos): nothing is ever changed. No admin prompt, no registry write; Undo and Restart are off.
        // UseGivenHardware shows the PC passed in (a sample) instead of reading this one again.
        public bool Preview, UseGivenHardware;
        Button undoBtn, restartBtn;
        string Suffix => Preview ? " (preview: nothing is changed)" : "";
        public HardwareInfo Hw => hw;
        public PageFileState Pf => pf;
        public BenchResult LastBench;

        class ScanStep
        {
            public string Name, Result;
            public double Seconds;
            public Action OnDone;
            public ListViewItem Row;
        }

        static readonly string[] Captions =
        {
            "Contacting the RAM cloud...",
            "Negotiating with DIMM vendors...",
            "Checking your drive, because that's where this RAM will really live...",
            "Compressing bits for shipping...",
            "Measuring your real RAM, so we can compare...",
            "Polishing the gold contacts...",
            "Untangling the electrons...",
            "Asking the drive to spin faster. It said no...",
            "Reading tiny random pieces of your drive, like virtual memory does...",
            "Almost there. Probably.",
        };

        public JokeForm(HardwareInfo hw, PageFileState pf, AdviceSet adv)
        {
            this.hw = hw; this.pf = pf; this.adv = adv;
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "Analyse";
            Font = Ui.Body;
            ClientSize = new Size(760, 660);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            try { Icon = Icons.App(); } catch { }
            BuildScan(); BuildVerdict(); BuildRun(); BuildReveal();
            Ui.Classic(this);
            Ui.FitToScreen(this);
            Show(pScan);
            FormClosing += OnClosing;
            Shown += (s, e) => StartScan();
        }

        void Show(Panel p)
        {
            pScan.Visible = scanBar.Visible = p == pScan;
            pVerdict.Visible = verdictBar.Visible = p == pVerdict;
            pRun.Visible = runBar.Visible = p == pRun;
            pReveal.Visible = revealBar.Visible = p == pReveal;
        }

        static Label Big(string text, float size) => Ui.Heading(text, size >= 20 ? 15f : 12f);

        // Width for text on the verdict page: the page's own width, so it fits at any display scaling.
        int TextWidth => Math.Max(200, verdictBody.ClientSize.Width - verdictBody.Padding.Horizontal - SystemInformation.VerticalScrollBarWidth - 12);

        static Panel Page() => new Panel { Dock = DockStyle.Fill, Padding = new Padding(24, 18, 24, 10), BackColor = SystemColors.Window };

        // ---------------- page 1: assessing your PC ----------------

        void BuildScan()
        {
            pScan = Page();
            var head = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            head.Controls.Add(Big("Assessing your PC", 12f));
            head.Controls.Add(new Label { Text = "Let's see what you've got first. Everything here is read from this PC.", AutoSize = true, Margin = new Padding(3, 0, 3, 10) });
            lvScan = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HeaderStyle = ColumnHeaderStyle.Nonclickable };
            lvScan.Columns.Add("Checking", 170);
            lvScan.Columns.Add("Found", 490);
            var foot = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(0, 8, 0, 0) };
            scanProgress = new ProgressBar { Width = 706, Height = 18, Maximum = 1000 };
            lblTally = new Label { AutoSize = true, Font = new Font("Segoe UI", 9f, FontStyle.Bold), Margin = new Padding(3, 8, 3, 0), Text = "So far: nothing yet" };
            foot.Controls.Add(scanProgress); foot.Controls.Add(lblTally);
            pScan.Controls.Add(lvScan); pScan.Controls.Add(foot); pScan.Controls.Add(head);
            Controls.Add(pScan);

            scanBar = Ui.ButtonBar(out var b);
            var cancel = Ui.Std("Cancel"); cancel.Click += (s, e) => Close();
            CancelButton = cancel;   // audit L9: Escape closes the window
            btnNext = Ui.Std("Next >"); btnNext.Enabled = false; btnNext.Click += (s, e) => ShowVerdict();
            btnScanSkip = Ui.Std("Skip"); btnScanSkip.Click += (s, e) => FinishScanNow();
            b.Controls.Add(cancel); b.Controls.Add(btnNext); b.Controls.Add(btnScanSkip);
            Controls.Add(scanBar);
            scanTimer = new System.Windows.Forms.Timer { Interval = 100 };
            scanTimer.Tick += (s, e) => ScanTick();
        }

        void StartScan()
        {
            Text += Suffix;
            // Really read the hardware again, then reveal it at a readable pace.
            var row = lvScan.Items.Add(new ListViewItem(new[] { "Reading hardware", "Checking..." }) { ForeColor = Color.DimGray });
            if (UseGivenHardware)
            {
                row.SubItems[1].Text = "Sample PC";
                row.ForeColor = SystemColors.WindowText;
                BuildSteps(); stepIx = -1; NextStep(); scanTimer.Start();
                return;
            }
            Task.Run(() =>
            {
                var h = HardwareInfo.Detect();
                var p = PageFileState.Read(h.Problems);
                return (h, p);
            }).ContinueWith(t => { try { BeginInvoke((Action)(() =>
            {
                if (!t.IsFaulted) { hw = t.Result.h; pf = t.Result.p; adv = Advisor.Build(hw, pf); }
                row.SubItems[1].Text = t.IsFaulted ? "Couldn't re-read; using what was read at start-up" : "Done";
                row.ForeColor = SystemColors.WindowText;
                BuildSteps();
                stepIx = -1; NextStep();
                scanTimer.Start();
            })); } catch { } });
        }

        void BuildSteps()
        {
            void Step(string name, string result, double secs, Action done = null) => steps.Add(new ScanStep { Name = name, Result = result, Seconds = secs, OnDone = done });

            Step("Processor", $"{hw.Cpu} ({hw.Cores} cores, {hw.Threads} threads)", 1.2);
            Step("Motherboard", hw.BoardName.Length > 0 ? hw.BoardName : "Not reported", 1.2);
            Step("Memory slots", hw.Slots > 0 ? $"{hw.Slots} slots (reported by the board)" : "Not reported by the board", 1.2);

            // Slots: 10 seconds plus 2.5 per slot, shared between the slots. 4 slots = 20 s (5 s each), 8 slots = 30 s.
            // No sticks listed (virtual machines): one honest line instead of a made-up empty slot.
            // A bogus slot count (some virtual machines report 64) is capped at 16 so the scan stays short.
            var mods = hw.Modules;
            if (mods.Count == 0) Step("Memory sticks", "Not listed by Windows (normal in a virtual machine)", 2.0);
            int n = mods.Count == 0 ? 0 : Math.Max(mods.Count, Math.Min(hw.Slots, 16));
            double perSlot = (10 + 2.5 * n) / n;
            for (int i = 0; i < n; i++)
            {
                if (i < mods.Count)
                {
                    var m = mods[i];
                    int speed = m.RunningMTs > 0 ? m.RunningMTs : m.RatedMTs;
                    var bits = new List<string> { Fmt.Gb(m.Bytes), m.Type + (speed > 0 ? "-" + speed : "") };
                    if (m.Maker.Length > 0) bits.Add(m.Maker);
                    if (m.PartNumber.Length > 0) bits.Add(m.PartNumber);
                    if (m.LikelySoldered) bits.Add("(soldered)");
                    Step($"Slot {i + 1}" + (m.Slot.Length > 0 ? $" ({m.Slot})" : ""), string.Join("  ", bits), perSlot,
                        () => { tallyBytes += m.Bytes; tallySticks++; tallyTypes.Add(m.Type); });
                }
                else Step($"Slot {i + 1}", "Empty", perSlot, () => tallyEmpty++);
            }

            long installed = hw.InstalledRam;
            Step("Memory total", $"{Fmt.Gb(installed)} installed, {Math.Max(0, n - mods.Count)} empty slot{(n - mods.Count == 1 ? "" : "s")}, {(mods.Count > 0 ? string.Join(" + ", mods.Select(m => m.Type).Distinct()) : "type unknown")}", 1.2);
            Step("Memory use", pf.CommitPeak > 0 ? $"Most used since start-up: {Fmt.Gb(pf.CommitPeak)}, with {Fmt.Gb(pf.PhysTotal)} of real RAM" : "Not reported", 1.2);
            var sysv = hw.Vol(hw.SystemDrive);
            Step("Windows drive", sysv != null ? sysv.Describe() : "Not found", 1.2);
            foreach (var v in hw.Volumes.Where(x => !x.IsSystem)) Step($"Drive {v.Letter}:", v.Describe(), 1.0);
            string vm = pf.Automatic ? "Managed by Windows" : pf.Disabled ? "Turned off" : string.Join(", ", pf.Entries.Select(e => e.Describe()));
            if (pf.InUse.Count > 0) vm += $"; {pf.InUse.Sum(u => u.AllocMb):N0} MB in use";
            Step("Virtual memory", vm, 1.2);
            totalSeconds = steps.Sum(s => s.Seconds);
        }

        void NextStep()
        {
            if (stepIx >= 0 && stepIx < steps.Count) CompleteStep(steps[stepIx]);
            stepIx++;
            if (stepIx >= steps.Count) { EndScan(); return; }
            var st = steps[stepIx];
            st.Row = lvScan.Items.Add(new ListViewItem(new[] { st.Name, "Checking..." }) { ForeColor = Color.DimGray });
            st.Row.EnsureVisible();
            stepStarted = DateTime.UtcNow;
        }

        void CompleteStep(ScanStep st)
        {
            if (st.Row == null) st.Row = lvScan.Items.Add(new ListViewItem(new[] { st.Name, "" }));
            st.Row.SubItems[1].Text = st.Result;
            st.Row.ForeColor = st.Result == "Empty" ? Color.DimGray : SystemColors.WindowText;
            st.OnDone?.Invoke();
            doneSeconds += st.Seconds;
            UpdateTally();
        }

        void UpdateTally()
        {
            lblTally.Text = $"So far: {Fmt.Gb(tallyBytes)} in {tallySticks} stick{(tallySticks == 1 ? "" : "s")}, {tallyEmpty} empty slot{(tallyEmpty == 1 ? "" : "s")}" +
                            (tallyTypes.Count > 0 ? ", " + string.Join(" + ", tallyTypes) : "");
        }

        void ScanTick()
        {
            if (stepIx < 0 || stepIx >= steps.Count) return;
            double inStep = (DateTime.UtcNow - stepStarted).TotalSeconds;
            scanProgress.Value = (int)(1000 * Fmt.Clamp((doneSeconds + Math.Min(inStep, steps[stepIx].Seconds)) / totalSeconds, 0, 1));
            if (inStep >= steps[stepIx].Seconds) NextStep();
        }

        void FinishScanNow()
        {
            if (steps.Count == 0) return;
            scanTimer.Stop();
            while (stepIx < steps.Count) NextStep();
        }

        void EndScan()
        {
            scanTimer.Stop();
            ScanDone = true;
            scanProgress.Value = 1000;
            lblTally.Text = lblTally.Text.Replace("So far:", "Found:");
            btnScanSkip.Enabled = false;
            btnNext.Enabled = true;
            AcceptButton = btnNext;
            btnNext.Focus();
        }

        // ---------------- page 2: the verdict ----------------

        void BuildVerdict()
        {
            pVerdict = Page();
            verdictBody = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
            pVerdict.Controls.Add(verdictBody);
            Controls.Add(pVerdict);
            verdictBar = Ui.ButtonBar(out var b);
            var cancel = Ui.Std("Close"); cancel.Click += (s, e) => Close();
            var advice = Ui.Std("Show upgrade advice"); advice.Click += (s, e) => { WantAdvice = true; Close(); };
            b.Controls.Add(cancel); b.Controls.Add(advice);
            Controls.Add(verdictBar);
        }

        Label Para(string text, Color? color = null, bool bold = false) => new Label
        {
            Text = text, AutoSize = true, MaximumSize = new Size(TextWidth, 0), Margin = new Padding(3, 0, 3, 8),
            ForeColor = color ?? SystemColors.WindowText, Font = bold ? new Font("Segoe UI", 9f, FontStyle.Bold) : Ui.Body
        };

        void ShowVerdict()
        {
            allowed.Clear();
            JokePlan first = null;
            foreach (var g in new[] { 1, 2, 4, 8, 16, 32 })
            {
                var p = Advisor.PlanJoke(hw, pf, g);
                if (first == null) first = p;
                var use = !p.Refused ? p : p.Alternative;
                if (use != null) allowed[g] = use;
            }
            verdictBody.Controls.Clear();
            AcceptButton = null;
            Text = "Download More RAM" + Suffix;

            if (allowed.Count == 0)
            {
                verdictBody.Controls.Add(Big("You are unable to download RAM for your PC", 12f));
                verdictBody.Controls.Add(Para(first.Message.Replace("Download refused.\n\n", "").Replace("\n\n", " ")));
            }
            else
            {
                int max = allowed.Keys.Max();
                var top = allowed[max];
                verdictBody.Controls.Add(Big($"You can download up to {max} GB now", 12f));
                var where = $"It goes on drive {top.Drive}: ({top.DriveKind}).";
                if (first.Refused && first.Alternative != null) where += $" Not on {first.Drive}:, because {(first.IsHdd ? "it's a mechanical hard drive" : "it hasn't got the room")}.";
                verdictBody.Controls.Add(Para(where));
                var v = hw.Vol(top.Drive);
                if (max < 32 && v != null)
                    verdictBody.Controls.Add(Para($"Limited by free space: {top.Drive}: has {Fmt.Gb(v.Free)} free, and Memory Advisor always leaves {Fmt.Gb(Advisor.Reserve(v))} spare.", Color.DimGray));

                var pick = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 6, 0, 0) };
                pick.Controls.Add(new Label { Text = "How much?", AutoSize = true, Margin = new Padding(3, 6, 6, 0) });
                cbGb = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 100, FlatStyle = FlatStyle.System };
                foreach (var g in allowed.Keys.OrderBy(x => x)) cbGb.Items.Add(g + " GB");
                cbGb.SelectedItem = Math.Min(4, max) + " GB";
                if (cbGb.SelectedIndex < 0) cbGb.SelectedIndex = cbGb.Items.Count - 1;
                lblEta = new Label { AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(3, 4, 3, 0) };
                cbGb.SelectedIndexChanged += (s, e) => UpdateEta();
                pick.Controls.Add(cbGb);
                verdictBody.Controls.Add(pick);
                verdictBody.Controls.Add(lblEta);
                var go = Ui.Shield("Download and Install");
                go.Font = new Font("Segoe UI", 11f); go.AutoSize = true; go.MinimumSize = new Size(go.MinimumSize.Width, go.Font.Height * 2 + 8); go.Padding = new Padding(16, 0, 16, 0);
                go.Margin = new Padding(3, 14, 3, 4);
                go.Click += (s, e) => Go();
                verdictBody.Controls.Add(go);
                verdictBody.Controls.Add(new Label { Text = "Windows will ask for admin rights. You can undo it afterwards.", AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(3, 0, 3, 8) });
                UpdateEta();
            }

            verdictBody.Controls.Add(new Label { Height = 2, Width = TextWidth, BorderStyle = BorderStyle.Fixed3D, Margin = new Padding(3, 8, 3, 10) });
            verdictBody.Controls.Add(Ui.Heading("Recommendations", 10.5f));
            verdictBody.Controls.Add(Para(adv.RamVerdict.StartsWith("Physical RAM") ? adv.RamVerdict : "Real RAM: " + adv.RamVerdict));
            verdictBody.Controls.Add(Para("Storage: " + adv.StorageVerdict));
            foreach (var a in adv.Items.Where(a => a.Title == "You're running short" || a.Title == "You have room to spare").Take(1))
                verdictBody.Controls.Add(Para(a.Title + ". " + a.Body));
            Show(pVerdict);
        }

        void UpdateEta()
        {
            int g = int.Parse(cbGb.Text.Split(' ')[0]);
            lblEta.Text = $"Download time: about {g} minute{(g == 1 ? "" : "s")}. One minute per GB: the RAM cloud is busy today.";
        }

        async void Go()
        {
            gb = int.Parse(cbGb.Text.Split(' ')[0]);
            if (Preview) { plan = allowed[gb]; StartDownload(); return; }   // preview: show the download, change nothing
            // Audit P1-4: plan again from the setting as it is right now, so a change made elsewhere isn't written over.
            // The window is disabled while reading, so a double click or a close can't start a second change.
            Enabled = false;
            PageFileState fresh;
            try { fresh = await Task.Run(() => PageFileState.Read(null)); }
            finally { if (!IsDisposed) Enabled = true; }
            if (IsDisposed) return;
            if (fresh.ReadFailed) { MessageBox.Show(this, "Windows wouldn't let Memory Advisor read the current virtual memory setting, so nothing was changed.", "Download cancelled", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            var p = Advisor.PlanJoke(hw, fresh, gb);
            plan = !p.Refused ? p : p.Alternative;
            if (plan == null) { MessageBox.Show(this, p.Message, "Download refused", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            pf = fresh;
            if (plan.Warning.Length > 0 && MessageBox.Show(this, plan.Warning + "\n\nDownload anyway?", "Download More RAM", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            Enabled = false; UseWaitCursor = true;
            int code;
            try { code = await PageFileState.ApplyAsync(plan.Lines, this); }
            finally { Enabled = true; UseWaitCursor = false; Activate(); }
            if (code == -1) { MessageBox.Show(this, "No admin rights, no RAM. Nothing was changed.", "Download cancelled", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            if (code != 0) { MessageBox.Show(this, "Windows wouldn't save the change: " + PageFileState.LastError(), "Download failed", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
            Changed = true;
            StartDownload();
        }

        // ---------------- page 3 and 4: download and reveal ----------------

        void BuildRun()
        {
            pRun = Page();
            var f = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            bar = new ProgressBar { Width = 706, Height = 22, Maximum = 1000, Margin = new Padding(3, 6, 3, 10) };
            lblTime = new Label { AutoSize = true, Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
            lblCaption = new Label { AutoSize = true, MaximumSize = new Size(620, 0), Margin = new Padding(3, 14, 3, 14) };
            lblLive = new Label { AutoSize = true, MaximumSize = new Size(620, 0), ForeColor = Color.DimGray };
            btnSkip = Ui.Std("Skip the wait");
            btnSkip.Click += (s, e) => { btnSkip.Enabled = false; lblCaption.Text = "Finishing up..."; cts?.Cancel(); };
            f.Controls.AddRange(new Control[] { Big("Downloading and installing RAM...", 12f), bar, lblTime, lblCaption, lblLive });
            pRun.Controls.Add(f);
            Controls.Add(pRun);
            runBar = Ui.ButtonBar(out var runButtons); runButtons.Controls.Add(btnSkip); Controls.Add(runBar);
            timer = new System.Windows.Forms.Timer { Interval = 500 };
            timer.Tick += (s, e) => Tick();
        }

        void BuildReveal()
        {
            pReveal = Page();
            rtb = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = SystemColors.Window, Font = Ui.Body };
            pReveal.Controls.Add(rtb);
            Controls.Add(pReveal);
            revealBar = Ui.ButtonBar(out var buttons);
            var close = Ui.Std("Close"); close.Click += (s, e) => Close();
            var advice = Ui.Std("Show real upgrade advice"); advice.Click += (s, e) => { WantAdvice = true; Close(); };
            var undo = undoBtn = Ui.Std("Undo the download"); undo.Click += (s, e) => Undo(undo);
            var restart = restartBtn = Ui.Std("Restart now"); restart.Click += (s, e) => RestartNow();
            buttons.Controls.AddRange(new Control[] { close, advice, undo, restart });
            Controls.Add(revealBar);
        }

        void StartDownload()
        {
            Show(pRun);
            duration = TimeSpan.FromMinutes(gb);
            started = DateTime.UtcNow;
            cts = new CancellationTokenSource();
            Tick();
            timer.Start();
            var token = cts.Token;
            char drive = plan.Drive; long free = plan.FreeBytes;
            Task.Run(() => Bench.Run(drive, free, duration, token, (r, s) => { live = r; stage = s; }))
                .ContinueWith(t => { try { BeginInvoke((Action)(() => Finish(t))); } catch { Bench.Free(); } });   // closed mid-download: still free the test memory
        }

        void Tick()
        {
            var el = DateTime.UtcNow - started;
            double frac = Fmt.Clamp(el.TotalSeconds / duration.TotalSeconds, 0, 1);
            bar.Value = (int)(frac * 1000);
            int done = Math.Min(gb, (int)(frac * gb) + 1);
            var left = duration - el; if (left < TimeSpan.Zero) left = TimeSpan.Zero;
            lblTime.Text = $"Gigabyte {done} of {gb}   ({(int)left.TotalMinutes}:{left.Seconds:00} left)";
            int ix = (int)(el.TotalSeconds / 6) % Captions.Length;
            if (ix != captionIx && btnSkip.Enabled) { captionIx = ix; lblCaption.Text = Captions[ix]; }
            var r = live;
            lblLive.Text = r == null ? "Starting..." :
                $"Download speed: {Fmt.Num(r.Disk4kMBs, "0.0")} MB/s. That's your {plan.Drive}: drive's real speed for small reads, which is the speed this \"RAM\" will actually run at.\n" +
                $"Your real RAM, for comparison: {Fmt.Num(r.RamCopyGBs, "0.0")} GB/s.\n\nNow: {stage}";
            if (frac >= 1) cts?.Cancel();
        }

        void Finish(Task<BenchResult> t)
        {
            timer.Stop();
            LastBench = t.IsFaulted ? null : t.Result;
            if (LastBench != null) LastBench.DiskKind = plan.DriveKind;
            Bench.Free();
            ShowReveal();
            Show(pReveal);
        }

        void Add(string text, bool bold = false, float size = 0, Color? color = null)
        {
            rtb.SelectionStart = rtb.TextLength;
            rtb.SelectionFont = new Font("Segoe UI", size > 0 ? size : 9f, bold ? FontStyle.Bold : FontStyle.Regular);
            rtb.SelectionColor = color ?? SystemColors.ControlText;
            rtb.AppendText(text);
        }

        void ShowReveal()
        {
            undoBtn.Enabled = restartBtn.Enabled = !Preview;
            rtb.Clear();
            var b = LastBench;
            Add("Download and install complete!\n", false, 15f, Ui.HeadingBlue);
            Add($"You \"downloaded\" {gb} GB of RAM. Here's the truth.\n\n");
            Add("What you actually got\n", false, 11f, Ui.HeadingBlue);
            Add($"Virtual memory: {gb} GB of space on your {plan.Drive}: drive ({plan.DriveKind}) that Windows uses when real RAM runs out. ");
            Add($"After you restart, Windows can hold at least {Fmt.Gb(pf.CommitLimit + (long)plan.ExtraMb * Fmt.MB)} of programs at once, instead of {Fmt.Gb(pf.CommitLimit)}.\n\n");

            Add("How fast is your new \"RAM\"?\n", false, 11f, Ui.HeadingBlue);
            if (b != null)
            {
                Add($"Real RAM, one random read: {Fmt.Num(b.RamLatencyNs, "0")} nanoseconds.\n");
                Add($"Your drive, one small read: {Fmt.Num(b.Disk4kLatencyUs, "0")} microseconds.");
                if (!double.IsNaN(b.LatencyRatio)) Add($"  That's about {BenchResult.Ratio(b.LatencyRatio)} times slower.", true);
                Add("\n");
                Add($"Real RAM moves {Fmt.Num(b.RamCopyGBs, "0.0")} GB/s. Your drive, in small reads, moves {Fmt.Num(b.Disk4kMBs, "0.0")} MB/s.");
                if (!double.IsNaN(b.SpeedRatio)) Add($"  About {BenchResult.Ratio(b.SpeedRatio)} times slower.", true);
                Add("\n");
                if (b.DiskError.Length > 0) Add("Drive test problem: " + b.DiskError + "\n", false, 0, Color.DimGray);
                Add("Measured on this PC just now, not taken from a table.\n\n", false, 9f, Color.DimGray);
            }
            else Add("The speed test didn't finish, so there are no numbers this time.\n\n");

            Add("What it fixes: ", true); Add("\"out of memory\" errors and crashes when lots of programs are open.\n");
            Add("What it doesn't fix: ", true); Add("speed. If your PC is slow because RAM is full, only real RAM helps.\n\n");

            Add("Real RAM for this PC\n", false, 11f, Ui.HeadingBlue);
            Add(adv.RamVerdict + "\n");
            var item = adv.Shop.FirstOrDefault();
            if (item != null) Add($"Shopping list: {item.Qty} x {item.What}.\n");
            var roast = Roaster.Roast(hw, pf, adv).Lines.Find(l => !l.Compliment);
            if (roast != null) { Add("\nOne more thing: ", true); Add(roast.Joke + " (Tools > Roast my PC for the full roast.)\n"); }
            Add("\nTo undo: the button below, Tools > Restore original page file setting, or Windows' own Virtual memory settings. Nothing changes until you restart.\n", false, 9f, Color.DimGray);
            rtb.SelectionStart = 0;
        }

        async void Undo(Button b)
        {
            if (MessageBox.Show(this, "Put virtual memory back to the original setting, from before Memory Advisor's first change?", "Undo the download", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            Enabled = false; UseWaitCursor = true;
            int code;
            try { code = await PageFileState.RestoreAsync(this); }
            finally { Enabled = true; UseWaitCursor = false; Activate(); }
            if (code == -1) return;
            if (code != 0) { MessageBox.Show(this, "Couldn't undo: " + PageFileState.LastError(), "Undo", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
            b.Enabled = false; b.Text = "Undone";
            MessageBox.Show(this, "Undone. Your original setting is back. It takes effect after a restart.", "Undo", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        void RestartNow()
        {
            if (MessageBox.Show(this, "Restart Windows now? Save your work in other programs first.", "Restart", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
            try { Process.Start(new ProcessStartInfo(System.IO.Path.Combine(Environment.SystemDirectory, "shutdown.exe"), "/r /t 0") { CreateNoWindow = true, UseShellExecute = false }); }
            catch (Exception e) { MessageBox.Show(this, "Couldn't restart: " + e.Message); }
        }

        void OnClosing(object sender, FormClosingEventArgs e)
        {
            if (pRun.Visible && cts != null && !cts.IsCancellationRequested)
            {
                if (MessageBox.Show(this, "Stop the download? The virtual memory change is already saved; you'll just miss the speed results.", "Download More RAM", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) { e.Cancel = true; return; }
                cts.Cancel();
            }
            timer?.Stop();
            scanTimer?.Stop();
        }
    }
}
