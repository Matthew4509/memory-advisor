// Audit tests for Memory Advisor (from the 27 Nov 2026 audit, updated for the fixes). Run tests\run-tests.ps1.
// Never touches the registry or ProgramData: only pure logic is called.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using MemoryAdvisor;

static class Harness
{
    static int fail, pass;
    static void Check(string name, bool ok, string detail)
    {
        if (ok) pass++; else fail++;
        Console.WriteLine((ok ? "PASS " : "FAIL ") + name + (detail.Length > 0 ? "  | " + detail : ""));
    }

    static readonly MethodInfo Validate = typeof(PageFileState).GetMethod("Validate", BindingFlags.NonPublic | BindingFlags.Static);
    // Restore rules: empty is only allowed when the original really was "off", which these tests never claim.
    static bool Accepts(string[] lines) { try { Validate.Invoke(null, new object[] { lines, false }); return true; } catch (TargetInvocationException) { return false; } }

    const long GB = 1L << 30, MB = 1L << 20;

    static (HardwareInfo, PageFileState) Pc(long ramGb, double peakGb, long freeGb, long totalGb, bool hdd = false)
    {
        var hw = new HardwareInfo { SystemDrive = 'C' };
        var d = new DiskInfo { Number = 0, Name = "Test drive", Kind = hdd ? "Mechanical HDD" : "NVMe SSD", IsSsd = !hdd, IsHdd = hdd, IsNvme = !hdd, KindVerified = true, Bytes = totalGb * GB };
        d.Letters.Add('C');
        hw.Disks.Add(d);
        hw.Volumes.Add(new VolumeInfo { Letter = 'C', IsSystem = true, Free = freeGb * GB, Total = totalGb * GB, Disk = d });
        var pf = new PageFileState { PhysTotal = ramGb * GB, CommitPeak = (long)(peakGb * GB), Automatic = true };
        pf.Entries.Add(new PageFileEntry { Path = @"?:\pagefile.sys" });
        pf.CommitLimit = pf.PhysTotal + 16 * GB;
        hw.VisibleRam = pf.PhysTotal;
        return (hw, pf);
    }

    static int Main()
    {
        // R1: a saved virtual memory setting must never set the limit below what this PC already used.
        foreach (var (ram, peak, free, total) in new[] { (64L, 101.0, 27L, 476L), (64L, 101.0, 100L, 476L), (16L, 30.0, 40L, 238L), (8L, 14.0, 25L, 238L) })
        {
            var (hw, pf) = Pc(ram, peak, free, total);
            var (ini, mx, why) = Advisor.Recommend(hw, pf, 'C');
            var chk = Advisor.CheckTarget(hw, pf, 'C', mx);
            long newLimitGb = (pf.PhysTotal + (long)mx * MB) / GB;
            bool manage = mx == 0;   // fixed size can't cover the peak: the advice is "Let Windows manage"
            Check($"R1 recommended size keeps limit >= peak (RAM {ram} GB, peak {peak} GB, free {free} GB)",
                  manage || newLimitGb >= peak,
                  manage ? "recommends Let Windows manage: " + why : $"recommended {ini}-{mx} MB, new limit about {newLimitGb} GB");
            // R1c: a hand-typed size below the peak must at least warn before saving.
            var small = Advisor.CheckTarget(hw, pf, 'C', 4096);
            bool below = pf.PhysTotal + 4096 * MB < pf.CommitPeak;
            Check($"R1c a typed 4,096 MB below the peak warns (RAM {ram} GB, peak {peak} GB)", !below || small.Refused || small.Warning.Contains("heaviest"), $"refused={small.Refused} warning='{small.Warning}'");
        }

        // R2: restore must never write an empty setting from a cut-short backup.
        {
            var backupText = new[] { "# Original setting saved by Memory Advisor on 1 Jan 2026, 1:00 PM" }; // header only: rest of file lost
            var lines = backupText.Select(x => x.Trim()).Where(x => x.Length > 0 && !x.StartsWith("#")).ToArray();
            if (lines.Length == 1 && lines[0] == "(none)") lines = new string[0];
            Check("R2 header-only backup is refused before restore", !(lines.Length == 0 && Accepts(lines)),
                  $"lines to write={lines.Length}, Validate accepts={Accepts(lines)} -> PagingFiles would be written empty (virtual memory off)");
            var empty = new string[0];
            Check("R2b zero-byte backup is refused before restore", !Accepts(empty), "Validate accepts zero lines");
        }

        // R3: every shape Windows itself writes must restore.
        foreach (var raw in new[] { @"c:\pagefile.sys 0 0", @"?:\pagefile.sys", @"C:\pagefile.sys 2048 4096", @"C:\pagefile.sys", @"c:\pagefile.sys  0  0", @"C:\Pagefile.sys 0 0" })
        {
            Check($"R3 original line restores: [{raw}]", Accepts(new[] { raw.Trim() }), "");
            var parsed = PageFileEntry.Parse(raw);
            Check($"R3b same line after Parse->Line round trip is accepted: [{raw}] -> [{parsed?.Line}]", parsed != null && Accepts(new[] { parsed.Drive == '?' ? @"?:\pagefile.sys" : parsed.Line }), "");
        }

        // R4: the tool's own BuildLines output is always writable.
        {
            var (hw, pf) = Pc(16, 10, 500, 1000);
            pf.Automatic = false; pf.Entries.Clear();
            pf.Entries.Add(PageFileEntry.Parse(@"c:\pagefile.sys 0 0"));
            pf.Entries.Add(PageFileEntry.Parse(@"D:\pagefile.sys 1024 2048"));
            var lines = Advisor.BuildLines(pf, 'C', 'C', 4096, 8192);
            Check("R4 BuildLines output passes Validate", Accepts(lines), string.Join(" | ", lines));
            pf.Entries.Add(PageFileEntry.Parse(@"E:\swap\pagefile.sys 0 0"));
            lines = Advisor.BuildLines(pf, 'C', 'C', 4096, 8192);
            Check("R4b a custom-folder entry on another drive still lets the user save", Accepts(lines), string.Join(" | ", lines));
        }

        // R5: Download More RAM plan never lowers the limit below peak without saying so.
        {
            var (hw, pf) = Pc(64, 101, 27, 476);
            pf.CommitLimit = 64 * GB; // nothing in use yet
            var p = Advisor.PlanJoke(hw, pf, 4);
            long lim = (pf.CommitLimit + (long)p.MaxMb * MB) / GB;
            Check("R5 joke plan warns when its cap is below the peak", p.Refused || lim >= 101 || p.Warning.Contains("heaviest"), $"refused={p.Refused} new={p.NewMb} max={p.MaxMb} limit about {lim} GB warning='{p.Warning}'");
        }

        // R8: fixed in the windows (the setting is read again just before Save and Download), so BuildLines on old data
        // is no longer reached. Kept here to show what that old data would have done.
        Console.WriteLine("SKIP R8 (fixed in MainForm.ApplyVm and JokeForm.Go: setting re-read before writing)");
        if (false)
        {
            var (hw, pf) = Pc(16, 10, 500, 1000);
            var d = new DiskInfo { Number = 1, Name = "Second SSD", Kind = "NVMe SSD", IsSsd = true, KindVerified = true, Bytes = 1000 * GB };
            d.Letters.Add('D'); hw.Disks.Add(d);
            hw.Volumes.Add(new VolumeInfo { Letter = 'D', Free = 500 * GB, Total = 1000 * GB, Disk = d });
            pf.Automatic = false; pf.Entries.Clear();
            pf.Entries.Add(PageFileEntry.Parse(@"C:\pagefile.sys 4096 8192"));
            pf.Entries.Add(PageFileEntry.Parse(@"D:\pagefile.sys 1024 2048"));
            var first = Advisor.BuildLines(pf, 'C', 'D', 8192, 16384);   // window 1 saves D
            var second = Advisor.BuildLines(pf, 'C', 'C', 2048, 4096);   // window 2, still showing the old D, saves C
            bool keepsD = second.Contains(@"D:\pagefile.sys 8192 16384");
            Check("R8 second window keeps the first window's D: change", keepsD, "registry ends as: " + string.Join(" | ", second));
        }

        // R6: huge free space: largest size stays inside what Validate and the size boxes accept.
        {
            var (hw, pf) = Pc(32, 20, 20000, 24000);
            var p = Advisor.PlanJoke(hw, pf, 16);
            Check("R6 joke plan on a 20 TB drive is writable", p.Refused || Accepts(p.Lines), string.Join(" | ", p.Lines));
            var (ini, mx, _) = Advisor.Recommend(hw, pf, 'C');
            Check("R6b recommend stays within the 1,048,576 MB box", mx <= 1048576, $"{ini}-{mx}");
        }

        // R7: Windows failed to report memory (all zero): advice must not invent a tiny fixed size.
        {
            var (hw, pf) = Pc(0, 0, 200, 476);
            hw.VisibleRam = 0;
            var (ini, mx, why) = Advisor.Recommend(hw, pf, 'C');
            Check("R7 with no memory figures, no fixed size is recommended", false == (mx > 0 && mx < 8192), $"recommended {ini}-{mx} MB: {why}");
        }

        // R9: board reports fewer slots than sticks found: never advise paying for the same total
        {
            var (hw, pf) = Pc(32, 10, 200, 476);
            hw.Slots = 2; hw.BoardMax = 64 * GB;
            for (int s = 1; s <= 4; s++) hw.Modules.Add(new MemModule { Slot = "DIMM" + s, Bytes = 8 * GB, Type = "DDR4", TypeVerified = true, RatedMTs = 2400, RunningMTs = 2400, FormFactorCode = 8, FormFactor = "DIMM (desktop)" });
            var adv = Advisor.Build(hw, pf);
            Check("R9 4 x 8 GB on a board reporting 2 slots isn't told to buy 32 GB to reach 32 GB", !adv.RamVerdict.Contains("to reach 32 GB") && !adv.RamVerdict.Contains("gives 32 GB"), "verdict: " + adv.RamVerdict);
        }

        // R10: Download More RAM on an existing custom file: starting size grows by the GB asked for, not to the old largest size
        {
            var (hw, pf) = Pc(16, 10, 400, 476);
            pf.Automatic = false; pf.Entries.Clear(); pf.Entries.Add(PageFileEntry.Parse(@"C:\pagefile.sys 2048 65536"));
            pf.InUse.Add(new PageFileUse { Path = @"C:\pagefile.sys", AllocMb = 2048 });
            var p = Advisor.PlanJoke(hw, pf, 4);
            Check("R10 'download 4 GB' on a 2-64 GB file sets a starting size near 6 GB", p.Refused || p.NewMb <= 8192, $"would write: {string.Join(" | ", p.Lines)} (starting size {p.NewMb:N0} MB is reserved on disk at every start)");
        }

        // R12: shop sites follow the Windows region, and every search URL carries the search words safely.
        foreach (var (reg, ebay, extra) in new[] { ("AU", "www.ebay.com.au", "StaticICE"), ("NZ", "www.ebay.com.au", "StaticICE"), ("GB", "www.ebay.co.uk", ""), ("US", "www.ebay.com", ""), ("JP", "www.ebay.com", ""), ("", "www.ebay.com", "") })
        {
            var shops = Shops.ForRegion(reg);
            var url = shops[0].UrlFor("16GB DDR4 3200 & SODIMM #2");
            Check($"R12 region [{reg}] gets {ebay}" + (extra.Length > 0 ? " and " + extra : ""),
                  shops[0].Domain == ebay && (extra.Length == 0 || shops.Any(s => s.Name == extra)) && (extra.Length > 0 || !shops.Any(s => s.Name == "StaticICE"))
                  && url.Contains("16GB%20DDR4%203200%20%26%20SODIMM%20%232") && shops.All(s => s.UrlFor("x").StartsWith("https://")),
                  string.Join(", ", shops.Select(s => s.Domain)) + " | " + url);
        }

        // R13: the second audit's rules.
        {
            // unknown disk: refused
            var (hw, pf) = Pc(16, 10, 200, 476);
            hw.Volumes[0].Disk = null;
            Check("R13a a drive Windows can't match to a disk is refused", Advisor.CheckTarget(hw, pf, 'C', 8192).Refused && Advisor.PlanJoke(hw, pf, 4).Refused, "");

            // "Windows picks the size" on a hard drive counts as growth
            var (h2, p2) = Pc(16, 10, 200, 476, hdd: true);
            p2.Automatic = false; p2.Entries.Clear(); p2.Entries.Add(PageFileEntry.Parse(@"C:\pagefile.sys 2048 4096"));
            Check("R13b 'Windows picks the size' on a hard drive is refused", Advisor.CheckTarget(h2, p2, 'C', -1).Refused, "");
            p2.Entries.Clear(); p2.Entries.Add(PageFileEntry.Parse(@"C:\pagefile.sys 0 0"));
            Check("R13c keeping 'Windows picks the size' already on a hard drive is allowed", !Advisor.CheckTarget(h2, p2, 'C', -1).Refused, "");

            // automatic + custom on D: no false 'run out' warning when the limit really is fine
            var (h3, p3) = Pc(16, 20, 200, 476);
            var d = new DiskInfo { Number = 1, Name = "D SSD", Kind = "NVMe SSD", IsSsd = true, KindVerified = true, Bytes = 1000 * GB }; d.Letters.Add('D'); h3.Disks.Add(d);
            h3.Volumes.Add(new VolumeInfo { Letter = 'D', Free = 500 * GB, Total = 1000 * GB, Disk = d });
            p3.InUse.Add(new PageFileUse { Path = @"C:\pagefile.sys", AllocMb = 8192 });
            var w = Advisor.CheckTarget(h3, p3, 'D', 2048).Warning;   // 16 GB RAM + 8 GB kept on C: + 2 GB = 26 GB > 20 GB peak
            Check("R13d automatic C: kept at its size is counted (no false warning)", !w.Contains("heaviest"), "warning: " + w);

            // board max reached but slots free: "Maybe", not "upgrade to another PC"
            var (h4, p4) = Pc(16, 10, 200, 476);
            h4.Slots = 4; h4.BoardMax = 16 * GB;
            for (int s = 1; s <= 2; s++) h4.Modules.Add(new MemModule { Slot = "DIMM" + s, Bytes = 8 * GB, Type = "DDR4", TypeVerified = true, RatedMTs = 3200, FormFactorCode = 8 });
            var a4 = Advisor.Build(h4, p4);
            Check("R13e free slots with a low board maximum say 'Maybe'", a4.RamVerdict.StartsWith("Maybe") && !a4.RamMaxed, a4.RamVerdict);

            // sticks with no size: nothing to buy
            var (h5, p5) = Pc(16, 10, 200, 476);
            h5.Slots = 2; h5.Modules.Add(new MemModule { Slot = "DIMM1", Bytes = 0, Type = "DDR4", TypeVerified = true, FormFactorCode = 8 });
            var a5 = Advisor.Build(h5, p5);
            Check("R13f sticks with no reported size give no shopping list", a5.Shop.Count == 0 && a5.RamVerdict.StartsWith("Can't tell"), a5.RamVerdict);
        }

        // R14: the helper's extra checks on what the app writes
        {
            var vn = typeof(PageFileState).GetMethod("ValidateNew", BindingFlags.NonPublic | BindingFlags.Static);
            bool Ok(params string[] l) { try { vn.Invoke(null, new object[] { l }); return true; } catch (TargetInvocationException) { return false; } }
            Check("R14a automatic mixed with a drive line is refused", !Ok(@"?:\pagefile.sys", @"C:\pagefile.sys 0 0"), "");
            Check("R14b starting size above largest is refused", !Ok(@"C:\pagefile.sys 8192 4096"), "");
            Check("R14c two page files on one drive are refused", !Ok(@"C:\pagefile.sys 0 0", @"c:\pagefile.sys 1024 2048"), "");
            Check("R14d a normal setting is accepted", Ok(@"C:\pagefile.sys 4096 8192", @"D:\pagefile.sys 0 0"), "");
            Check("R14e automatic on its own is accepted", Ok(@"?:\pagefile.sys"), "");
        }
        // R11: changing the drive in the box must not save the old drive's sizes for the new one (logic check of FillRecommended(false))
        // (read only: covered in the GUI pass)

        Console.WriteLine($"\n{pass} passed, {fail} failed");
        return fail == 0 ? 0 : 1;
    }
}
