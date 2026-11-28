using System;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace MemoryAdvisor
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length > 0)
            try
            {
                switch (args[0].ToLowerInvariant())
                {
                    case "--apply": return PageFile_Apply(args);
                    case "--restore": return PageFileState.HelperRestore();
                    case "--roast":
                        {
                            // Read-only: writes the roast for this PC and both samples to a text file.
                            var hw = HardwareInfo.Detect();
                            var pf = PageFileState.Read(hw.Problems);
                            var text = Roaster.Roast(hw, pf, Advisor.Build(hw, pf)).ToText();
                            for (int i = 0; i < Roaster.SampleNames.Length; i++)
                            {
                                var (shw, spf) = Roaster.Sample(i);
                                text += Environment.NewLine + "==========" + Environment.NewLine + Roaster.Roast(shw, spf, Advisor.Build(shw, spf), Roaster.SampleNames[i]).ToText();
                            }
                            File.WriteAllText(args.Length > 1 ? args[1] : "roast.txt", text);
                            return 0;
                        }
                    case "--roast-window":
                        {
                            // Preview: opens just the roast window (0 = this PC, 1 and 2 = samples).
                            Application.EnableVisualStyles();
                            var hw = HardwareInfo.Detect();
                            var pf = PageFileState.Read(hw.Problems);
                            int start = args.Length > 1 && int.TryParse(args[1], out var w) ? w : 0;
                            Application.Run(new RoastForm(hw, pf, Advisor.Build(hw, pf), start));
                            return 0;
                        }
                    case "--assess":
                        {
                            // Preview: opens the Download More RAM window straight away. Nothing changes unless "Download now" is clicked.
                            Application.EnableVisualStyles();
                            var hw = HardwareInfo.Detect();
                            var pf = PageFileState.Read(hw.Problems);
                            Application.Run(new JokeForm(hw, pf, Advisor.Build(hw, pf)));
                            return 0;
                        }
                    case "--preview-assess":
                        {
                            // Preview for screenshots and demos: the Analyse window, where Download never changes anything.
                            // With a number, it shows that sample PC (0-3) instead of this one.
                            Application.EnableVisualStyles();
                            HardwareInfo hw; PageFileState pf; bool sample = args.Length > 1 && int.TryParse(args[1], out var n) && n >= 0 && n < Roaster.SampleNames.Length;
                            if (sample) { var s = Roaster.Sample(int.Parse(args[1])); hw = s.hw; pf = s.pf; }
                            else { hw = HardwareInfo.Detect(); pf = PageFileState.Read(hw.Problems); }
                            Application.Run(new JokeForm(hw, pf, Advisor.Build(hw, pf)) { Preview = true, UseGivenHardware = sample });
                            return 0;
                        }
                    case "--plan":
                        {
                            // Read-only dry run: shows what "Download More RAM" would do, changes nothing.
                            int gb = args.Length > 1 && int.TryParse(args[1], out var g) ? Math.Max(1, Math.Min(64, g)) : 4;   // audit L5
                            var path = args.Length > 2 ? args[2] : "joke-plan.txt";
                            var hw = HardwareInfo.Detect();
                            var pf = PageFileState.Read(hw.Problems);
                            var p = Advisor.PlanJoke(hw, pf, gb);
                            var sb = new System.Text.StringBuilder();
                            void Dump(JokePlan x, string label)
                            {
                                sb.AppendLine($"[{label}] drive {x.Drive}: ({x.DriveKind})  refused={x.Refused}  hdd={x.IsHdd}  newMb={x.NewMb}  maxMb={x.MaxMb}  extraMb={x.ExtraMb}");
                                if (x.Message.Length > 0) sb.AppendLine("  message: " + x.Message.Replace("\n", " / "));
                                if (x.Warning.Length > 0) sb.AppendLine("  warning: " + x.Warning);
                                if (x.AlternativeQuestion.Length > 0) sb.AppendLine("  question: " + x.AlternativeQuestion);
                                foreach (var l in x.Lines) sb.AppendLine("  would write: " + l);
                            }
                            Dump(p, "first choice");
                            if (p.Alternative != null) Dump(p.Alternative, "alternative");
                            foreach (var v in hw.Volumes)
                            {
                                var (ini, mx, why) = Advisor.Recommend(hw, pf, v.Letter);
                                var c = Advisor.CheckTarget(hw, pf, v.Letter, mx);
                                sb.AppendLine($"[recommend {v.Letter}:] {ini}-{mx} MB  refused={c.Refused}  {c.Message.Replace("\n", " / ")} {c.Warning}");
                                sb.AppendLine("  " + why);
                            }
                            File.WriteAllText(path, sb.ToString());
                            return 0;
                        }
                    case "--report":
                        {
                            // Read-only: writes the system report to a text file and exits.
                            var path = args.Length > 1 ? args[1] : "memory-report.txt";
                            var hw = HardwareInfo.Detect();
                            var pf = PageFileState.Read(hw.Problems);
                            BenchResult bench = null;
                            if (args.Length > 2 && int.TryParse(args[2], out var secs) && secs > 0)
                            {
                                var v = hw.Vol(hw.SystemDrive);
                                bench = Bench.Run(hw.SystemDrive, v?.Free ?? 0, TimeSpan.FromSeconds(secs), CancellationToken.None, null);
                            }
                            File.WriteAllText(path, Report.Build(hw, pf, Advisor.Build(hw, pf), bench));
                            return 0;
                        }
                }
            }
            catch (Exception e)
            {
                // Audit L5: a bad output path or a failed read ends a command mode with code 1, not a crash dialog.
                try { Console.Error.WriteLine(e.Message); } catch { }
                return 1;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += (s, e) => { LogError(e.Exception); MessageBox.Show(e.Exception.Message, "Memory Advisor", MessageBoxButtons.OK, MessageBoxIcon.Error); };
            AppDomain.CurrentDomain.UnhandledException += (s, e) => LogError(e.ExceptionObject as Exception);
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (s, e) => { LogError(e.Exception); e.SetObserved(); };
            Application.Run(new MainForm());
            return 0;
        }

        static void LogError(Exception e)
        {
            try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "MemoryAdvisor-error.txt"), DateTime.Now.ToString("s") + " " + e + Environment.NewLine + Environment.NewLine); } catch { }
        }

        static int PageFile_Apply(string[] args) => PageFileState.HelperApply(args.Length > 1 ? args[1] : "");
    }
}
