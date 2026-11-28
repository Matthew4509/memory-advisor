using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace MemoryAdvisor
{
    public class RoastLine
    {
        public string Joke = "", Fact = "", Fix = "", Link = "", LinkText = "";
        public bool Compliment;
    }

    public class RoastResult
    {
        public string Subject = "This PC", Level = "";
        public List<RoastLine> Lines = new List<RoastLine>();

        public string ToText()
        {
            var s = new StringBuilder();
            s.AppendLine($"Roast my PC: {Subject}");
            s.AppendLine($"Roast level: {Level}");
            foreach (var l in Lines)
            {
                s.AppendLine();
                s.AppendLine(l.Joke);
                if (l.Fact.Length > 0) s.AppendLine("  " + l.Fact);
                if (l.Fix.Length > 0) s.AppendLine("  Fix: " + l.Fix);
            }
            return s.ToString();
        }
    }

    public static class Roaster
    {
        const long GB = Fmt.GB;

        // Events with fixed, well-known years. "Older than" is only claimed when the event's year is later
        // than the hardware's year, so it holds whatever the months were.
        static readonly (int year, string name)[] Events =
        {
            (2001, "Windows XP"), (2004, "Facebook"), (2005, "YouTube"), (2007, "the first iPhone"), (2009, "Windows 7"),
            (2010, "the first iPad"), (2011, "Minecraft's full release"), (2013, "GTA V"), (2015, "Windows 10"),
            (2017, "the Nintendo Switch"), (2020, "the PlayStation 5"), (2021, "Windows 11"), (2022, "ChatGPT"),
        };

        public static string OlderThan(int year) => year <= 0 ? null : Events.Where(e => e.year > year).Select(e => e.name).FirstOrDefault();

        /// <summary>Approximate launch year from the processor name, using a built-in table. 0 = unknown.</summary>
        public static int CpuYear(string cpu)
        {
            if (string.IsNullOrEmpty(cpu)) return 0;
            Match m;
            if ((m = Regex.Match(cpu, @"Core\(TM\) Ultra [3579] (\d)\d\d")).Success)
                return m.Groups[1].Value == "1" ? 2023 : 2024;
            if ((m = Regex.Match(cpu, @"\bi[3579]-(\d{4,5})")).Success)
            {
                var d = m.Groups[1].Value;
                int gen = d.Length == 5 || d[0] == '1' ? int.Parse(d.Substring(0, 2)) : d[0] - '0';
                var years = new Dictionary<int, int> { { 2, 2011 }, { 3, 2012 }, { 4, 2013 }, { 5, 2015 }, { 6, 2015 }, { 7, 2017 }, { 8, 2017 }, { 9, 2018 }, { 10, 2020 }, { 11, 2021 }, { 12, 2021 }, { 13, 2022 }, { 14, 2023 } };
                return years.TryGetValue(gen, out var y) ? y : 0;
            }
            if (Regex.IsMatch(cpu, @"\bi[357]-\d{3}\b")) return 2009;
            if (cpu.Contains("Core(TM)2") || cpu.Contains("Core 2")) return 2006;
            if ((m = Regex.Match(cpu, @"Ryzen (?:Threadripper )?(?:\d+ )?(?:PRO )?(\d)\d{3}")).Success)
            {
                var years = new Dictionary<char, int> { { '1', 2017 }, { '2', 2018 }, { '3', 2019 }, { '4', 2020 }, { '5', 2020 }, { '6', 2022 }, { '7', 2022 }, { '8', 2024 }, { '9', 2024 } };
                return years.TryGetValue(m.Groups[1].Value[0], out var y) ? y : 0;
            }
            if (Regex.IsMatch(cpu, @"\bFX-\d{4}")) return 2011;
            if (cpu.Contains("Phenom") || cpu.Contains("Athlon(tm) II")) return 2009;
            return 0;
        }

        static string Hours(double h) => h < 1 ? "under an hour ago" : h < 48 ? $"{h:0} hours ago" : $"{h / 24:0} days ago";

        public static RoastResult Roast(HardwareInfo hw, PageFileState pf, AdviceSet adv, string subject = "This PC")
        {
            var r = new RoastResult { Subject = subject };
            int now = DateTime.Now.Year;
            long installed = hw.InstalledRam > 0 ? hw.InstalledRam : hw.VisibleRam;
            long peak = pf.CommitPeak;
            string since = $"since start-up ({Hours(hw.UptimeHours)})";

            // ---- RAM amount ----
            if (installed > 0 && peak > installed * 1.1)
                r.Lines.Add(new RoastLine
                {
                    Joke = $"You have {Fmt.Gb(installed)} of RAM and used {Fmt.Gb(peak)}. Ram Altman should be asking YOU for tips.",
                    Fact = $"Programs asked for more memory than you have {since}. Windows covered the gap with virtual memory on the drive.",
                    Fix = adv.RamMaxed
                        ? "This PC can't take more RAM, so keep virtual memory roomy and on your fastest drive."
                        : "More real RAM would help. See the Upgrades tab.",
                });
            else if (installed >= 32 * GB && peak > 0 && peak < installed * 0.3)
            {
                var sticks = hw.Modules.Where(m => !m.LikelySoldered).ToList();
                bool fourSame = sticks.Count == 4 && sticks.Select(m => m.Bytes).Distinct().Count() == 1;
                var line = new RoastLine
                {
                    Joke = "Ram Altman wants to know your location.",
                    Fact = $"You have {Fmt.Gb(installed)} of RAM. The most programs have used {since} is {Fmt.Gb(peak)}.",
                };
                if (fourSame)
                {
                    long half = installed / 2;
                    line.Fix = $"You could take out 2 of your 4 sticks and still have {Fmt.Gb(half)}, {half / (double)peak:0.#} times what you've used. Two matching sticks still run as a pair.";
                    var s = sticks[0];
                    string q = s.PartNumber.Length > 0 ? s.PartNumber : ($"{Fmt.GbInt(s.Bytes)}GB {s.Type} " + (s.RatedMTs > 0 ? s.RatedMTs.ToString() : "")).Trim();
                    line.Link = Shops.Current[0].UrlFor(q) + "&LH_Sold=1&LH_Complete=1";   // eBay for the Windows region, sold listings
                    line.LinkText = "See what your sticks sell for";
                }
                else line.Fix = "Nothing to pull out without losing the pairing, so enjoy it: you're set for years.";
                if (hw.UptimeHours < 24) line.Fix += " Start-up was only recent, so check again after a normal working day.";
                r.Lines.Add(line);
            }
            if (installed > 0 && installed < 8 * GB)
                r.Lines.Add(new RoastLine
                {
                    Joke = $"{Fmt.Gb(installed)} of RAM in {now}. A single browser tab has entered the chat.",
                    Fact = "Windows 11 needs 4 GB just to install. 8 GB is the comfortable floor.",
                    Fix = adv.RamVerdict,
                });

            // ---- one stick ----
            var sock = hw.Modules.Where(m => !m.LikelySoldered).ToList();
            if (sock.Count == 1 && hw.Slots > 1)
                r.Lines.Add(new RoastLine
                {
                    Joke = "One stick of RAM, flying solo.",
                    Fact = "With one stick, memory runs single-channel: a one-lane road where two matching sticks would give you two lanes.",
                    Fix = "Add a matching stick. See the Upgrades tab.",
                });

            // ---- RAM type ----
            var type = hw.MainType;
            if (type == "DDR3" || type == "DDR3L")
                r.Lines.Add(new RoastLine
                {
                    Joke = "DDR3. Your RAM's technology dates from 2007, the same year as the first iPhone.",
                    Fact = "DDR4 replaced it in 2014.",
                    Fix = "Second-hand DDR3 is cheap if a slot is free, but it's the end of the road. The real upgrade is a new board, processor and RAM.",
                });
            else if (type == "DDR2" || type == "DDR")
                r.Lines.Add(new RoastLine
                {
                    Joke = $"{type}. That's RAM from the Windows XP era. It's older than YouTube.",
                    Fact = $"{type} hasn't been made for new PCs in well over a decade.",
                    Fix = "Nothing worth buying for this one. Any second-hand PC from the last ten years will run rings around it.",
                });

            // ---- processor age ----
            int cy = CpuYear(hw.Cpu);
            if (cy > 0)
            {
                int age = now - cy;
                if (age >= 5)
                {
                    var ev = OlderThan(cy);
                    r.Lines.Add(new RoastLine
                    {
                        Joke = $"Your processor came out around {cy}." + (ev != null ? $" It's older than {ev}." : $" That's {age} years ago."),
                        Fact = $"{hw.Cpu}, about {age} years old. Launch year is from a built-in table, so it's approximate.",
                        Fix = age >= 10 ? "It's done its time. New parts won't fix an old processor: a newer PC is the real upgrade."
                            : age >= 7 ? "Still fine for browsing and office work. For games or heavy work, a newer PC is the next step."
                            : "It still has a few good years in it.",
                    });
                }
            }

            // ---- BIOS age ----
            if (hw.BiosYear > 0 && now - hw.BiosYear >= 6)
                r.Lines.Add(new RoastLine
                {
                    Joke = $"Your BIOS is from {hw.BiosYear}. " + (now - hw.BiosYear >= 18 ? "It's old enough to drive." : now - hw.BiosYear >= 12 ? "It's a teenager now, and it acts like one." : "It's old enough to start school."),
                    Fact = "The BIOS is the start-up software built into the board.",
                    Fix = $"Check the support page for {hw.BoardName} for a newer version. If there isn't one, that's normal for an older PC.",
                });

            // ---- drives ----
            var sysv = hw.Vol(hw.SystemDrive);
            if (sysv?.Disk != null && sysv.Disk.IsHdd)
                r.Lines.Add(new RoastLine
                {
                    Joke = "Your PC starts Windows by spinning a metal platter, like a record player.",
                    Fact = "For the small, scattered reads Windows does, a mechanical drive is around 100 times slower than an SSD.",
                    Fix = "An SSD is the best upgrade you can buy for this PC. See the Upgrades tab.",
                });
            foreach (var v in hw.Volumes.Where(x => !x.IsSystem && x.Disk != null && x.Disk.IsHdd))
                r.Lines.Add(new RoastLine
                {
                    Joke = $"Your {v.Letter}: drive spins. Lovely for photos. Not a place for RAM.",
                    Fact = "It's a mechanical hard drive.",
                    Fix = "Keep it for storage. Memory Advisor won't put virtual memory there.",
                });
            if (sysv != null && sysv.Free < Advisor.MinFree)
                r.Lines.Add(new RoastLine
                {
                    Joke = $"{sysv.Letter}: has {Fmt.Gb(sysv.Free)} free. It's fuller than the cupboard you're scared to open.",
                    Fact = "Windows needs room for updates and virtual memory. Below 20 GB free, Memory Advisor won't change virtual memory on it.",
                    Fix = "Empty Downloads and the Recycle Bin, or turn on Storage Sense.",
                    Link = "ms-settings:storagesense",
                    LinkText = "Open Storage settings",
                });

            int n = r.Lines.Count;
            r.Level = n == 0 ? "Raw" : n == 1 ? "Lightly toasted" : n <= 3 ? "Medium" : n <= 5 ? "Well done" : "Charcoal";
            if (n == 0)
                r.Lines.Add(new RoastLine
                {
                    Compliment = true,
                    Joke = "I tried. Your PC is fine. Honestly, it's a bit disappointing.",
                    Fact = "Modern processor, enough RAM, Windows on an SSD, room to spare.",
                });
            return r;
        }

        // ---------- built-in sample PCs for the preview ----------

        public static readonly string[] SampleNames = { "Sample: 2012 office PC", "Sample: RAM hoarder", "Sample: hard drive PC", "Sample: hard drive plus SSD" };

        public static (HardwareInfo hw, PageFileState pf) Sample(int i)
        {
            var hw = new HardwareInfo { SystemDrive = 'C' };
            var pf = new PageFileState();
            if (i == 0)
            {
                hw.PcModel = "Sample office tower"; hw.BoardMaker = "Sample"; hw.BoardModel = "Office board";
                hw.Cpu = "Intel(R) Core(TM) i5-3470 CPU @ 3.20GHz"; hw.Cores = 4; hw.Threads = 4; hw.BiosYear = 2012; hw.UptimeHours = 50;
                hw.Slots = 2; hw.BoardMax = 16 * GB;
                hw.Modules.Add(new MemModule { Slot = "DIMM1", Bytes = 4 * GB, Type = "DDR3", TypeVerified = true, RatedMTs = 1600, RunningMTs = 1600, FormFactorCode = 8, FormFactor = "DIMM (desktop)" });
                var d = new DiskInfo { Number = 0, Name = "Sample 500GB hard drive", Kind = "Mechanical HDD", IsHdd = true, KindVerified = true, Bytes = 500 * GB };
                hw.Disks.Add(d);
                hw.Volumes.Add(new VolumeInfo { Letter = 'C', IsSystem = true, Free = 12 * GB, Total = 465 * GB, Disk = d });
                pf.PhysTotal = 4 * GB; pf.CommitPeak = (long)(5.5 * GB);
            }
            else if (i == 2 || i == 3)
            {
                hw.PcModel = i == 2 ? "Sample family PC" : "Sample home office PC"; hw.BoardMaker = "Sample"; hw.BoardModel = "Home board";
                hw.Cpu = "Intel(R) Core(TM) i5-6500 CPU @ 3.20GHz"; hw.Cores = 4; hw.Threads = 4; hw.BiosYear = 2016; hw.UptimeHours = 30;
                hw.Slots = 4; hw.BoardMax = 64 * GB;
                for (int s = 1; s <= 2; s++)
                    hw.Modules.Add(new MemModule { Slot = "DIMM" + s, Bytes = 4 * GB, Type = "DDR4", TypeVerified = true, RatedMTs = 2133, RunningMTs = 2133, FormFactorCode = 8, FormFactor = "DIMM (desktop)" });
                var hdd = new DiskInfo { Number = 0, Name = "Sample 1TB hard drive", Kind = "Mechanical HDD", IsHdd = true, KindVerified = true, Bytes = 1000 * GB };
                hdd.Letters.Add('C'); hw.Disks.Add(hdd);
                hw.Volumes.Add(new VolumeInfo { Letter = 'C', IsSystem = true, Free = 400 * GB, Total = 931 * GB, Disk = hdd });
                if (i == 3)
                {
                    var ssd = new DiskInfo { Number = 1, Name = "Sample 500GB SATA SSD", Kind = "SATA SSD", IsSsd = true, KindVerified = true, Bytes = 500 * GB };
                    ssd.Letters.Add('D'); hw.Disks.Add(ssd);
                    hw.Volumes.Add(new VolumeInfo { Letter = 'D', Free = 300 * GB, Total = 465 * GB, Disk = ssd });
                }
                pf.PhysTotal = 8 * GB; pf.CommitPeak = 7 * GB;
            }
            else
            {
                hw.PcModel = "Sample gaming tower"; hw.BoardMaker = "Sample"; hw.BoardModel = "Gaming board";
                hw.Cpu = "AMD Ryzen 9 7950X 16-Core Processor"; hw.Cores = 16; hw.Threads = 32; hw.BiosYear = 2024; hw.UptimeHours = 72;
                hw.Slots = 4; hw.BoardMax = 192 * GB;
                for (int s = 1; s <= 4; s++)
                    hw.Modules.Add(new MemModule { Slot = "DIMM" + s, Bytes = 32 * GB, Type = "DDR5", TypeVerified = true, RatedMTs = 6000, RunningMTs = 5200, FormFactorCode = 8, FormFactor = "DIMM (desktop)" });
                var d = new DiskInfo { Number = 0, Name = "Sample 2TB NVMe", Kind = "NVMe SSD", IsSsd = true, IsNvme = true, KindVerified = true, Bytes = 2000 * GB };
                hw.Disks.Add(d);
                hw.Volumes.Add(new VolumeInfo { Letter = 'C', IsSystem = true, Free = 1200 * GB, Total = 1860 * GB, Disk = d });
                pf.PhysTotal = 128 * GB; pf.CommitPeak = 19 * GB;
            }
            hw.VisibleRam = pf.PhysTotal;
            pf.CommitLimit = pf.PhysTotal + 8 * GB; pf.Automatic = true;
            return (hw, pf);
        }
    }
}
