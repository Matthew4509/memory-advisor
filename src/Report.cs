using System;
using System.Linq;
using System.Text;

namespace MemoryAdvisor
{
    public static class Report
    {
        public static string Build(HardwareInfo hw, PageFileState pf, AdviceSet adv, BenchResult bench)
        {
            var s = new StringBuilder();
            void H(string t) { s.AppendLine(); s.AppendLine(t); s.AppendLine(new string('-', t.Length)); }
            void L(string t) => s.AppendLine(t);

            L("Memory Advisor system report");
            L("Made " + DateTime.Now.ToString("d MMM yyyy, HH:mm"));

            H("This computer");
            L($"Computer:   {hw.PcMaker} {hw.PcModel} ({(hw.IsLaptop ? "laptop" : "desktop")})");
            L($"Board:      {hw.BoardName}   BIOS {hw.Bios} {hw.BiosDate}");
            L($"Processor:  {hw.Cpu} ({hw.Cores} cores, {hw.Threads} threads)");
            L($"Windows:    {hw.Os}, build {hw.OsBuild}");

            H("Memory (RAM)");
            L($"Installed:  {Fmt.Gb(hw.InstalledRam)}   Windows can use: {Fmt.Gb(hw.VisibleRam)}");
            L($"Slots:      {(hw.Slots > 0 ? hw.Modules.Count + " used of " + hw.Slots : "not reported")}  (reported by the board, not verified)");
            L($"Board max:  {(hw.BoardMax > 0 ? Fmt.Gb(hw.BoardMax) : "not reported")}  (reported by the board, not verified)");
            foreach (var m in hw.Modules)
                L($"  {m.Slot,-14} {Fmt.Gb(m.Bytes),-7} {m.Type,-7} rated {m.RatedMTs} MT/s, running {m.RunningMTs} MT/s, {m.FormFactor}, {(m.Maker.Length > 0 ? m.Maker : "maker not reported")}, part {(m.PartNumber.Length > 0 ? m.PartNumber : "not reported")}{(m.LikelySoldered ? ", likely soldered" : "")}");

            H("Storage");
            foreach (var d in hw.Disks)
                L($"  Disk {(d.Number >= 0 ? d.Number.ToString() : "?")}: {d.Name}, {d.Kind}, {d.Bus}, {Fmt.Gb(d.Bytes)}, drives {(d.Letters.Count > 0 ? string.Join(" ", d.Letters.Select(c => c + ":")) : "none")}{(d.KindVerified ? "" : " (type not reported)")}");
            foreach (var v in hw.Volumes) L("  " + v.Describe());

            H("Virtual memory");
            if (pf.Disabled) L("Saved setting: no page file (virtual memory is off).");
            foreach (var e in pf.Entries) L("Saved setting: " + e.Describe());
            foreach (var u in pf.InUse) L($"In use now:    {u.Path}, {u.AllocMb:N0} MB set aside, {u.UsedMb:N0} MB used, peak {u.PeakMb:N0} MB");
            L($"Holding now {Fmt.Gb(pf.CommitTotal)}, limit {Fmt.Gb(pf.CommitLimit)}, highest since start-up {Fmt.Gb(pf.CommitPeak)}");
            L(pf.BackupExists ? "Original setting backed up: " + pf.BackupInfo : "No backup saved (nothing changed by Memory Advisor).");

            H("Advice");
            L("RAM:     " + adv.RamVerdict);
            L("Storage: " + adv.StorageVerdict);
            foreach (var a in adv.Items) { L(""); L("* " + a.Title + "  [" + a.Confidence + "]"); L("  " + a.Body); }

            if (adv.Shop.Count > 0)
            {
                H("Shopping list");
                foreach (var i in adv.Shop)
                {
                    L($"{i.Qty} x {i.What}   [{i.Match}]");
                    L("   Search words: " + i.Query);
                    foreach (var shop in Shops.Current) L($"   {shop.Name}: {shop.UrlFor(i.Query)}");
                }
            }

            if (bench != null) { H("Speed test"); L(bench.Describe()); }

            if (hw.Problems.Count > 0) { H("Things Windows wouldn't tell me"); foreach (var p in hw.Problems.Distinct()) L("  " + p); }
            return s.ToString();
        }
    }
}
