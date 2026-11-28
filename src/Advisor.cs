using System;
using System.Collections.Generic;
using System.Linq;

namespace MemoryAdvisor
{
    public class Advice
    {
        public string Title, Body, Confidence;
        public Advice(string t, string b, string c) { Title = t; Body = b; Confidence = c; }
    }

    public class ShopItem
    {
        public string What = "", Match = "", Query = "";
        public int Qty = 1;
    }

    public class TargetCheck { public bool Refused; public string Message = "", Warning = ""; }

    public class JokePlan
    {
        public bool Refused, IsHdd, LowSpace;
        public string Message = "", Warning = "", AlternativeQuestion = "", DriveKind = "";
        public JokePlan Alternative;
        public char Drive;
        public int NewMb, MaxMb, ExtraMb;
        public long FreeBytes;
        public string[] Lines = new string[0];
    }

    public class AdviceSet
    {
        public List<Advice> Items = new List<Advice>();
        public List<ShopItem> Shop = new List<ShopItem>();
        public string RamVerdict = "", StorageVerdict = "";
        public bool RamMaxed;   // no more RAM can go in: soldered, at the board maximum, or biggest sticks already
    }

    public static class Advisor
    {
        const long MB = Fmt.MB, GB = Fmt.GB;

        // ---------- virtual memory ----------

        public static string[] BuildLines(PageFileState pf, char sys, char d, int init, int max)
        {
            var list = pf.Automatic
                ? new List<PageFileEntry> { new PageFileEntry { Path = sys + @":\pagefile.sys" } }
                : pf.Entries.Where(x => x.Drive != '?').ToList();
            list.RemoveAll(x => x.Drive == char.ToUpperInvariant(d));
            list.Add(new PageFileEntry { Path = char.ToUpperInvariant(d) + @":\pagefile.sys", InitMb = init, MaxMb = max });
            return list.OrderBy(x => x.Drive).Select(x => x.Line).ToArray();
        }

        // Keep 10% of the drive free, but never less than 5 GB or more than 15 GB.
        public static long Reserve(VolumeInfo v) => (long)Fmt.Clamp(v.Total / 10, 5 * GB, 15 * GB);

        // Hard floor: no change to virtual memory on a drive with less than this free. Going back to the default is always allowed.
        public const long MinFree = 20 * GB;
        static string LowSpaceText(VolumeInfo v) =>
            $"{v.Letter}: only has {Fmt.Gb(v.Free)} free. I won't change virtual memory on a drive with less than 20 GB free: Windows needs that room to run. Free up some space first.";

        static int CurrentMaxOn(PageFileState pf, char d)
        {
            int cur = pf.InUseMbOn(d);
            var e = pf.Entries.FirstOrDefault(x => x.Drive == char.ToUpperInvariant(d));
            if (e != null && !e.WindowsSized) cur = Math.Max(cur, e.MaxMb);
            return cur;
        }

        static string UnknownDiskText(char d) =>
            $"Windows didn't say which physical disk {d}: is on, so I can't tell whether it's an SSD, a hard drive or a USB drive. I won't put virtual memory there. " +
            "\"Let Windows manage all drives\" is still available.";

        public static string HddRefusal(char d) =>
            $"{d}: is a mechanical hard drive: a spinning platter with a moving arm. For the small, scattered reads virtual memory does, " +
            "it is tens of thousands of times slower than real RAM.\n\nI won't make virtual memory bigger on it.";

        public static string SsdPitch(HardwareInfo hw) =>
            "What would actually help: an SSD. It's the cheapest big speed-up for a PC with a hard drive. See the Upgrades tab for one that fits.";

        // Most memory Windows could hold with a new largest size on drive d, counting the other drives' page files.
        static long LimitWith(PageFileState pf, char d, int newMaxMb, char sys)
        {
            long others = 0;
            // From "automatic", BuildLines keeps a Windows-sized file on the system drive: count it at today's size.
            if (pf.Automatic && char.ToUpperInvariant(d) != char.ToUpperInvariant(sys)) others = pf.InUseMbOn(sys);
            if (!pf.Automatic)
                foreach (var e in pf.Entries.Where(x => x.Drive != '?' && x.Drive != char.ToUpperInvariant(d)))
                    others += e.WindowsSized ? pf.InUseMbOn(e.Drive) : e.MaxMb;
            return pf.PhysTotal + (newMaxMb + others) * MB;
        }

        public static TargetCheck CheckTarget(HardwareInfo hw, PageFileState pf, char d, int newMaxMb)
        {
            var c = new TargetCheck();
            var v = hw.Vol(d);
            if (v == null) { c.Refused = true; c.Message = $"I can't find drive {d}:."; return c; }
            if (v.Disk == null) { c.Refused = true; c.Message = UnknownDiskText(d); return c; }
            if (v.Disk.IsRemovable) { c.Refused = true; c.Message = $"{d}: is a removable drive ({v.Disk.Bus}). Virtual memory there breaks the moment it's taken out."; return c; }
            if (v.Free < MinFree) { c.Refused = true; c.Message = LowSpaceText(v); return c; }
            var ssd = hw.BestSsd(d);
            int cur = CurrentMaxOn(pf, d);
            var warn = new List<string>();
            if (v.Disk != null && v.Disk.IsHdd)
            {
                // "Windows picks the size" (newMaxMb < 0) can grow without limit, so it counts as growth unless it's already the setting.
                var here = pf.Entries.FirstOrDefault(x => x.Drive == char.ToUpperInvariant(d));
                bool growth = newMaxMb > cur || (newMaxMb < 0 && !(here != null && here.WindowsSized));
                if (growth)
                {
                    c.Refused = true;
                    c.Message = HddRefusal(d) + "\n\n" + (ssd != null ? $"Put it on {ssd.Letter}: ({ssd.KindText}) instead." : SsdPitch(hw));
                    return c;
                }
                if (ssd != null) warn.Add($"{d}: is a mechanical hard drive. {ssd.Letter}: ({ssd.KindText}) would be far faster for virtual memory.");
            }
            else if (v.Disk == null || !v.Disk.KindVerified)
                warn.Add($"I couldn't confirm what kind of drive {d}: is. If it's a mechanical hard drive, virtual memory there will be very slow.");

            if (newMaxMb > 0)
            {
                long extra = (long)(newMaxMb - pf.InUseMbOn(d)) * MB;
                long reserve = Reserve(v);
                if (v.Free - extra < reserve)
                {
                    c.Refused = true;
                    c.Message = $"Not enough room on {d}:. It has {Fmt.Gb(v.Free)} free, and this would leave less than {Fmt.Gb(reserve)} spare. Choose a smaller size or free up space.";
                    return c;
                }
                // Audit P0-2: never let a fixed size quietly cut the limit below what this PC has already needed.
                long limit = LimitWith(pf, d, newMaxMb, hw.SystemDrive);
                if (pf.PhysTotal > 0 && pf.CommitPeak > limit)
                    warn.Add($"Your heaviest use since Windows started was {Fmt.Gb(pf.CommitPeak)}. With this setting Windows can hold only {Fmt.Gb(limit)}, " +
                             "so programs could run out of memory and close. \"Let Windows manage all drives\" avoids that.");
            }
            c.Warning = string.Join("\n\n", warn);
            return c;
        }

        /// <summary>
        /// Recommended custom sizes for drive d. Returns 0, 0 when a fixed size can't safely cover this PC's
        /// heaviest use (or Windows gave no memory figures): then the advice is to let Windows manage it (audit P0-2).
        /// </summary>
        public static (int init, int max, string why) Recommend(HardwareInfo hw, PageFileState pf, char d)
        {
            long ramMb = (pf.PhysTotal > 0 ? pf.PhysTotal : hw.VisibleRam) / MB;
            long peakMb = pf.CommitPeak / MB;
            const string manage = "Recommended: \"Let Windows manage all drives\". ";
            if (ramMb <= 0 || peakMb <= 0)
                return (0, 0, manage + "Windows didn't report how much memory is used, so a fixed size would be a guess.");
            long need = (long)(peakMb * 1.25) - ramMb;
            long init = Math.Max(need, ramMb < 8192 ? 4096 : 2048);
            init = (init + 1023) / 1024 * 1024;
            long max = Math.Max(init * 2, Math.Min(ramMb, 16384));
            if (max > 1048576) max = 1048576;
            string capNote = "";
            var v = hw.Vol(d);
            if (v != null)
            {
                long room = (v.Free / MB + pf.InUseMbOn(d)) * 40 / 100;
                if (max > room) { max = room / 1024 * 1024; capNote = $" The largest size is cut to 40% of the space {d}: has."; }
            }
            if (need > max || init > max)
                return (0, 0, manage + $"Your heaviest use since Windows started was {Fmt.GbFromMb(peakMb)}, with {Fmt.GbFromMb(ramMb)} of real RAM. " +
                              $"Covering that needs about {Fmt.GbFromMb(Math.Max(need, 0))} of virtual memory, more than a fixed size on {d}: can safely take. " +
                              "Windows can grow virtual memory when it needs to; a fixed size can't.");
            string why = $"Your highest use since Windows started was {Fmt.GbFromMb(peakMb)}, with {Fmt.GbFromMb(ramMb)} of real RAM. " +
                         $"The starting size covers that with 25% spare. The largest size lets it grow on a heavy day.{capNote} " +
                         "\"Let Windows manage all drives\" is also a fine choice for most people.";
            return ((int)init, (int)max, why);
        }
        public static JokePlan PlanJoke(HardwareInfo hw, PageFileState pf, int gb)
        {
            var drives = pf.Drives(hw.SystemDrive);
            char d = drives.Contains(hw.SystemDrive) || drives.Count == 0 ? hw.SystemDrive : drives[0];
            var p = PlanOn(hw, pf, gb, d);
            if (p.Refused && (p.IsHdd || p.LowSpace))
            {
                var ssd = hw.BestSsd(d);
                var alt = ssd != null ? PlanOn(hw, pf, gb, ssd.Letter) : null;
                if (alt != null && !alt.Refused)
                {
                    p.Alternative = alt;
                    p.AlternativeQuestion = $"I can put the {gb} GB on {ssd.Letter}: ({ssd.KindText}) instead. Do that?";
                }
                else if (p.IsHdd) p.Message += "\n\n" + SsdPitch(hw);
            }
            return p;
        }

        static JokePlan PlanOn(HardwareInfo hw, PageFileState pf, int gb, char d)
        {
            var p = new JokePlan { Drive = d };
            var v = hw.Vol(d);
            if (v == null) { p.Refused = true; p.Message = $"I can't find drive {d}:."; return p; }
            p.FreeBytes = v.Free; p.DriveKind = v.KindText;
            if (v.Disk == null) { p.Refused = true; p.Message = "Download refused.\n\n" + UnknownDiskText(d); return p; }
            if (v.Disk.IsRemovable) { p.Refused = true; p.Message = $"{d}: is a removable drive ({v.Disk.Bus}). RAM that falls out when someone bumps it? No."; return p; }
            if (v.Free < MinFree) { p.Refused = true; p.LowSpace = true; p.Message = "Download refused.\n\n" + LowSpaceText(v); return p; }
            if (v.Disk != null && v.Disk.IsHdd) { p.Refused = true; p.IsHdd = true; p.Message = "Download refused.\n\n" + HddRefusal(d); return p; }
            if (v.Disk == null || !v.Disk.KindVerified)
                p.Warning = $"I couldn't confirm what kind of drive {d}: is. If it's a mechanical hard drive, this \"RAM\" will be painfully slow.";
            // Audit P1-7: "download N GB" adds N GB to today's starting size, not to the old largest size.
            var entry = pf.Entries.FirstOrDefault(x => x.Drive == d);
            bool windowsSized = pf.Automatic || entry == null || entry.WindowsSized;
            int curInit = windowsSized ? pf.InUseMbOn(d) : entry.InitMb;
            int curMax = CurrentMaxOn(pf, d);
            p.NewMb = curInit + gb * 1024;
            p.ExtraMb = p.NewMb - pf.InUseMbOn(d);
            long reserve = Reserve(v);
            if (v.Free - (long)Math.Max(p.ExtraMb, 0) * MB < reserve)
            {
                p.Refused = true;
                // Audit P1-9: name the space really needed, not just the GB asked for.
                p.Message = $"Not enough room on {d}:. This needs about {Fmt.GbFromMb(Math.Max(p.ExtraMb, 0))} more space and {d}: has {Fmt.Gb(v.Free)} free. " +
                            $"Memory Advisor always leaves {Fmt.Gb(reserve)} spare. Pick less, or free up some space.";
                return p;
            }
            // If Windows was choosing the size, it could grow the file on demand. Never take that away:
            // keep the largest size at everything the drive can spare above the reserve.
            long roomMb = (v.Free - reserve) / MB + pf.InUseMbOn(d);
            p.MaxMb = windowsSized
                ? (roomMb > p.NewMb ? (int)Math.Min(roomMb, 1048576) : p.NewMb)
                : Math.Max(curMax, p.NewMb);
            long newLimit = LimitWith(pf, d, p.MaxMb, hw.SystemDrive);
            if (pf.CommitPeak > newLimit)
                p.Warning = (p.Warning + " " +
                    $"Heads up: your heaviest use since start-up was {Fmt.Gb(pf.CommitPeak)}, more than Windows could hold with this setting ({Fmt.Gb(newLimit)}). " +
                    $"Windows only managed that by growing virtual memory into free space. Free up space on {d}: to stay safe.").Trim();            p.Lines = BuildLines(pf, hw.SystemDrive, d, p.NewMb, p.MaxMb);
            return p;
        }

        // ---------- upgrades ----------

        static int PerStickMax(string type, bool sodimm)
        {
            switch (type)
            {
                case "DDR2": return 2;
                case "DDR3": return 8;
                case "DDR4": return 32;
                case "DDR5": return sodimm ? 48 : 64;
                default: return 0;
            }
        }

        // Largest stick size actually sold that fits (includes 12, 24 and 48 GB, not just powers of two).
        static readonly int[] StickSizes = { 1, 2, 4, 8, 12, 16, 24, 32, 48, 64, 96, 128 };
        static int FloorPow2(long v) { int best = 1; foreach (var s in StickSizes) if (s <= v) best = s; return best; }

        static string SsdSize(long usedBytes)
        {
            double need = usedBytes * 1.5 / GB;
            return need <= 450 ? "500GB" : need <= 900 ? "1TB" : need <= 1800 ? "2TB" : "4TB";
        }

        public static AdviceSet Build(HardwareInfo hw, PageFileState pf)
        {
            var a = new AdviceSet();
            BuildRam(hw, pf, a);
            BuildStorage(hw, a);
            a.Items.Add(new Advice("Prices",
                "Live prices aren't built in yet. The search buttons open " + Shops.Names() + " in your browser, or copy the search words into any shop you like. " +
                "Check that the label in the listing photo matches the type, speed and size shown here.", "Information"));
            return a;
        }

        static void BuildRam(HardwareInfo hw, PageFileState pf, AdviceSet a)
        {
            var mods = hw.Modules;
            if (mods.Count == 0)
            {
                a.Items.Add(new Advice("Memory sticks not reported",
                    "Windows didn't list any memory sticks. That's normal in a virtual machine and happens on some locked-down PCs. I can't advise on RAM without it.", "Unknown"));
                a.RamVerdict = "Can't tell: Windows didn't list the memory sticks.";
                return;
            }
            var sock = mods.Where(m => !m.LikelySoldered).ToList();
            var sold = mods.Where(m => m.LikelySoldered).ToList();
            var lead = (sock.Count > 0 ? sock : mods).OrderByDescending(m => m.Bytes).First();
            string type = lead.Type;
            bool so = lead.FormFactorCode == 12 || (lead.FormFactorCode != 8 && hw.IsLaptop);
            string ff = so ? "SODIMM" : "DIMM";
            string typeWord = type == "DDR3" && lead.VoltageMv == 1350 ? "DDR3L" : type;
            int speed = lead.RatedMTs > 0 ? lead.RatedMTs : lead.RunningMTs;
            int leadGb = Fmt.GbInt(lead.Bytes);
            long installed = hw.InstalledRam;
            long max = hw.BoardMax;
            string board = hw.BoardName.Length > 0 ? hw.BoardName : "your PC";
            string slotConf = $"Slot count comes from the board's own data. Boards sometimes report more slots than they have, so check the manual for {board} before buying.";

            if (!lead.TypeVerified)
            {
                // Audit P1-10: with no memory type there is nothing safe to buy and no limit to claim.
                a.Items.Add(new Advice("Memory type not reported",
                    $"Windows didn't say whether this is DDR3, DDR4 or DDR5. You have {Fmt.Gb(installed)} in {mods.Count} stick{(mods.Count == 1 ? "" : "s")}. Check the label on a stick before buying anything.", "Unknown"));
                a.RamVerdict = "Can't tell what to buy: Windows didn't report the memory type.";
                return;
            }

            if (leadGb <= 0)
            {
                a.Items.Add(new Advice("Stick sizes not reported",
                    "Windows didn't report how big the memory sticks are, so there's nothing safe to suggest buying. Check the label on a stick.", "Unknown"));
                a.RamVerdict = "Can't tell what to buy: Windows didn't report the stick sizes.";
                return;
            }

            if (hw.IsLaptop && sock.Any(m => m.FormFactorCode == 0))
                a.Items.Add(new Advice("Check before buying",
                    "Laptop memory is often soldered to the board, and Windows didn't report what form these sticks are. Check the laptop's manual before buying anything.",
                    "Unknown"));

            if (sock.Count == 0)
            {
                a.Items.Add(new Advice("Memory is soldered",
                    $"Your {Fmt.Gb(installed)} of {type} looks soldered to the board, so it can't be added to or swapped. The upgrade that still helps is storage (below).",
                    "Likely, from the memory type and form Windows reports"));
                a.RamVerdict = "No: the memory looks soldered to the board."; a.RamMaxed = true;
                return;
            }

            // Audit P1-8: a board can report fewer slots than the sticks actually fitted; trust the sticks.
            int socketSlots = hw.Slots > 0 ? Math.Max(hw.Slots, mods.Count) - sold.Count : -1;
            int free = socketSlots > 0 ? socketSlots - sock.Count : -1;
            string speedText = speed > 0 ? speed.ToString() : "";

            if (hw.Slots <= 0)
            {
                a.Items.Add(new Advice("Slot count unknown",
                    $"Windows didn't report how many memory slots there are. You have {sock.Count} stick(s) of {leadGb} GB {type}. Open the case or check the manual for {board}.", "Unknown"));
                a.RamVerdict = "Unknown: Windows didn't report the slot count.";
            }
            else if (max > 0 && installed >= max && free > 0)
            {
                // Empty slots, but the board claims it's full. That figure is often generic: say both, claim nothing.
                a.Items.Add(new Advice("Empty slots, but the board reports a limit",
                    $"{free} of {socketSlots} slots are empty, but the board reports a maximum of {Fmt.Gb(max)} and you already have {Fmt.Gb(installed)}. " +
                    $"That maximum is often a generic number. Check the manual for {board} before buying more.",
                    "Board-reported limit, not verified"));
                a.RamVerdict = $"Maybe: {free} empty slot{(free > 1 ? "s" : "")}, but the board reports {Fmt.Gb(max)} as its maximum. Check the manual before buying.";
            }
            else if (max > 0 && installed >= max)
            {
                a.Items.Add(new Advice("At the reported limit",
                    $"You have {Fmt.Gb(installed)} and the board reports a maximum of {Fmt.Gb(max)}. More RAM wouldn't be recognised.",
                    "Board-reported limit, not verified"));
                a.RamVerdict = "Physical RAM is at maximum. If you are hitting limits, recommendation is to upgrade to another PC."; a.RamMaxed = true;
            }
            else if (free > 0)
            {
                int addGb = leadGb;
                while (addGb > 1 && max > 0 && installed + (long)free * addGb * GB > max) addGb /= 2;
                long total = installed + (long)free * addGb * GB;
                a.Items.Add(new Advice($"Add {free} stick{(free > 1 ? "s" : "")} of RAM",
                    $"{free} of {socketSlots} slots are empty. Adding {free} x {addGb} GB {typeWord} {ff} brings you to {Fmt.Gb(total)}. " +
                    "Matching the size of the stick you already have keeps dual-channel working: the sticks work as a pair, which roughly doubles memory speed.",
                    slotConf));
                if (lead.PartNumber.Length > 0 && addGb == leadGb)
                    a.Shop.Add(new ShopItem { What = $"{addGb} GB {typeWord} {ff}, same part as installed", Qty = free, Match = "Exact part number (best match)", Query = lead.PartNumber });
                a.Shop.Add(new ShopItem { What = $"{addGb} GB {typeWord} {ff} {speedText}".Trim(), Qty = free, Match = "Spec match: same type, speed and size. Not checked against your board's parts list", Query = $"{addGb}GB {typeWord} {speedText} {ff}".Replace("  ", " ") });
                a.RamVerdict = $"Yes: {free} empty slot{(free > 1 ? "s" : "")}. Adding {free} x {addGb} GB takes you to {Fmt.Gb(total)}.";
            }
            else
            {
                int perMax = PerStickMax(type, so);
                long target = Math.Min(perMax, leadGb * 2);
                if (max > 0) target = Math.Min(target, FloorPow2((max - sold.Sum(m => m.Bytes)) / GB / Math.Max(1, socketSlots)));
                long swapTotal = target * socketSlots * GB + sold.Sum(m => m.Bytes);
                if (target <= leadGb || perMax == 0 || swapTotal <= installed)
                {
                    a.Items.Add(new Advice("No bigger sticks fit",
                        $"All {socketSlots} slots are full with {leadGb} GB sticks, and bigger {type} sticks aren't supported here. {Fmt.Gb(installed)} is as far as this PC goes.",
                        "Estimate from the memory type and board-reported limit"));
                    a.RamVerdict = "No: every slot is full and the sticks are already the biggest it takes."; a.RamMaxed = true;
                }
                else
                {
                    long newTotal = target * socketSlots * GB + sold.Sum(m => m.Bytes);
                    a.Items.Add(new Advice("Replace with bigger sticks",
                        $"All {socketSlots} slots are full. Swap the {leadGb} GB sticks for {socketSlots} x {target} GB to reach {Fmt.Gb(newTotal)}. Buy a matched kit so they run as a set.",
                        slotConf + $" The biggest {type} stick per slot is an estimate."));
                    a.Shop.Add(new ShopItem { What = $"{target * socketSlots} GB kit ({socketSlots} x {target} GB) {typeWord} {ff} {speedText}".Trim(), Qty = 1, Match = "Spec match: not checked against your board's parts list", Query = $"{target * socketSlots}GB {socketSlots}x{target}GB {typeWord} {speedText} {ff}".Replace("  ", " ") });
                    a.RamVerdict = $"Yes, by replacing: {socketSlots} x {target} GB gives {Fmt.Gb(newTotal)}.";
                }
            }

            a.Items.Add(new Advice("Maximum RAM",
                max > 0
                    ? $"The board reports a maximum of {Fmt.Gb(max)}. This comes from the board's own data and is often a generic number. The processor ({hw.Cpu}) also has a limit; check its maker's spec page to confirm."
                    : $"The board didn't report a maximum. Check the manual for {board} and the spec page for {hw.Cpu}.",
                "Not verified"));

            if (lead.RatedMTs > 0)
                a.Items.Add(new Advice("Speed",
                    $"Your sticks are rated {lead.RatedMTs} MT/s" + (lead.RunningMTs > 0 ? $" and running at {lead.RunningMTs} MT/s" : "") + ". " +
                    $"Buy sticks rated at least {Math.Max(lead.RatedMTs, lead.RunningMTs)} MT/s. Faster sticks just run at the board's speed." +
                    (lead.RunningMTs > 0 && lead.RunningMTs < lead.RatedMTs ? " Running below the rated speed is common: the board, processor or a BIOS setting (XMP or EXPO) limits it." : ""),
                    "Reported by the sticks"));

            if (type == "DDR3" && so && lead.VoltageMv == 0)
                a.Items.Add(new Advice("Laptop DDR3 voltage", "Laptop DDR3 is often the low-voltage kind (DDR3L, 1.35 V). Check the label on your stick before buying.", "Unknown"));

            if (pf.PhysTotal > 0 && pf.CommitPeak > 0)
            {
                double use = pf.CommitPeak / (double)pf.PhysTotal;
                if (use < 0.6)
                    a.Items.Add(new Advice("You have room to spare",
                        $"Your highest use since Windows started was {Fmt.Gb(pf.CommitPeak)} of {Fmt.Gb(pf.PhysTotal)}. More RAM probably won't speed things up for how you've used the PC since start-up.",
                        "Measured since start-up"));
                else if (use > 0.9)
                    a.Items.Add(new Advice("You're running short",
                        $"Your highest use since Windows started was {Fmt.Gb(pf.CommitPeak)}, against {Fmt.Gb(pf.PhysTotal)} of real RAM. " +
                        (a.RamMaxed
                            ? "This PC can't take more RAM, so virtual memory is doing real work here: keep it big enough and on your fastest drive, with plenty of free space."
                            : "More real RAM will help."),
                        "Measured since start-up"));
            }
        }

        static void BuildStorage(HardwareInfo hw, AdviceSet a)
        {
            var sysv = hw.Vol(hw.SystemDrive);
            var sysd = sysv?.Disk;
            bool hasNvme = hw.Disks.Any(d => d.IsNvme);
            if (sysd == null || !sysd.KindVerified)
            {
                a.Items.Add(new Advice("Windows drive type unknown",
                    $"Windows didn't say whether drive {hw.SystemDrive}: is an SSD or a hard drive. If start-up takes more than a minute, it's probably a hard drive.", "Unknown"));
                a.StorageVerdict = "Unknown: Windows didn't report the drive type.";
            }
            else if (sysd.IsHdd)
            {
                string size = SsdSize(sysv.Total - sysv.Free);
                a.Items.Add(new Advice("Move Windows to an SSD (biggest speed-up)",
                    $"Your Windows drive ({sysd.Name}) is a mechanical hard drive. An SSD starts Windows and opens programs several times faster. " +
                    "You copy (\"clone\") the old drive onto the new SSD with free cloning software, then swap them. " +
                    (hasNvme ? "You already have an NVMe drive, so there's an M.2 slot (it may be in use)."
                             : $"A SATA SSD fits where the hard drive goes in nearly every PC. A faster NVMe (M.2) SSD needs an M.2 slot, and I can't confirm {hw.BoardName} has one."),
                    "Drive type verified by Windows; fit partly verified"));
                a.Shop.Add(new ShopItem
                {
                    What = hasNvme ? $"{size} NVMe M.2 SSD" : $"{size} SATA SSD, 2.5 inch",
                    Qty = 1,
                    Match = hasNvme ? "Fits: an M.2 slot exists" : "Fits nearly all PCs with a SATA hard drive",
                    Query = hasNvme ? $"{size} NVMe M.2 SSD" : $"{size} SATA SSD 2.5"
                });
                a.StorageVerdict = "Your Windows drive is a mechanical hard drive. An SSD is the best upgrade you can buy.";
            }
            else a.StorageVerdict = $"Windows is on an SSD ({sysd.Kind}). Good.";

            foreach (var d in hw.Disks.Where(x => x.IsHdd && x != sysd))
                a.Items.Add(new Advice($"Hard drive {d.Name}",
                    "Fine for storing photos, videos and backups. Keep virtual memory off it.", "Verified by Windows"));
        }
    }
}
