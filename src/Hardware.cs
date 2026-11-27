using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;

namespace MemoryAdvisor
{
    public class MemModule
    {
        public string Slot = "", Bank = "", Maker = "", PartNumber = "", Type = "Unknown", FormFactor = "Unknown";
        public long Bytes;
        public int RatedMTs, RunningMTs, VoltageMv, FormFactorCode;
        public bool LikelySoldered, TypeVerified;
    }

    public class DiskInfo
    {
        public int Number = -1;
        public string Name = "", Kind = "Unknown (Windows didn't say)", Bus = "Unknown";
        public long Bytes;
        public bool IsSsd, IsHdd, IsNvme, IsUsb, IsCard, KindVerified;
        public bool IsRemovable => IsUsb || IsCard;   // audit P1-11: SD and MMC cards too
        public List<char> Letters = new List<char>();
    }

    public class VolumeInfo
    {
        public char Letter;
        public long Free, Total;
        public string Label = "";
        public bool IsSystem;
        public DiskInfo Disk;
        public string KindText => Disk == null ? "drive type unknown" : Disk.Kind;
        public string Describe() => $"{Letter}:  {KindText}, {Fmt.Gb(Free)} free of {Fmt.Gb(Total)}";
    }

    public static class Wmi
    {
        public const string Cim = @"root\cimv2", Storage = @"root\Microsoft\Windows\Storage";

        public static List<ManagementObject> Query(string scope, string wql, List<string> problems)
        {
            var list = new List<ManagementObject>();
            try
            {
                // Audit P1-16: a hung WMI service gives up after 20 seconds instead of waiting for ever.
                var opts = new EnumerationOptions { Timeout = TimeSpan.FromSeconds(20), ReturnImmediately = true, Rewindable = false };
                using (var s = new ManagementObjectSearcher(new ManagementScope(scope), new ObjectQuery(wql), opts))
                    foreach (ManagementObject o in s.Get()) list.Add(o);
            }
            catch (Exception e)
            {
                var cls = wql.Split(' ').LastOrDefault() ?? wql;
                problems?.Add($"Could not read {cls}: {e.Message.Trim()}");
            }
            return list;
        }

        public static object Raw(ManagementBaseObject o, string p) { try { return o[p]; } catch { return null; } }
        public static string Str(ManagementBaseObject o, string p) { var v = Raw(o, p); return v == null ? "" : v.ToString().Trim(); }
        public static long Long(ManagementBaseObject o, string p)
        {
            var v = Raw(o, p);
            if (v == null) return 0;
            try { return Convert.ToInt64(v); } catch { return 0; }
        }
    }

    public class HardwareInfo
    {
        public string Cpu = "Unknown", PcMaker = "", PcModel = "", BoardMaker = "", BoardModel = "", Bios = "", BiosDate = "", Os = "", OsBuild = "";
        public int Cores, Threads, BiosYear;
        public double UptimeHours;
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern ulong GetTickCount64();
        public bool IsLaptop;
        public long VisibleRam;
        public int Slots = -1;
        public long BoardMax = -1;
        public char SystemDrive = 'C';
        public List<MemModule> Modules = new List<MemModule>();
        public List<DiskInfo> Disks = new List<DiskInfo>();
        public List<VolumeInfo> Volumes = new List<VolumeInfo>();
        public List<string> Problems = new List<string>();

        public long InstalledRam => Modules.Sum(m => m.Bytes);
        public string MainType => Modules.Count == 0 ? "Unknown" : Modules.GroupBy(m => m.Type).OrderByDescending(g => g.Count()).First().Key;
        public string BoardName => (BoardMaker + " " + BoardModel).Trim().Length > 0 ? (BoardMaker + " " + BoardModel).Trim() : (PcMaker + " " + PcModel).Trim();
        public VolumeInfo Vol(char c) => Volumes.FirstOrDefault(v => v.Letter == char.ToUpperInvariant(c));

        public VolumeInfo BestSsd(char except = '\0') => Volumes
            .Where(v => v.Letter != except && v.Disk != null && v.Disk.IsSsd && !v.Disk.IsRemovable)
            .OrderByDescending(v => v.Disk.IsNvme).ThenByDescending(v => v.Free).FirstOrDefault();

        public static HardwareInfo Detect()
        {
            var h = new HardwareInfo();
            var P = h.Problems;
            try { h.SystemDrive = char.ToUpperInvariant(Path.GetPathRoot(Environment.SystemDirectory)[0]); } catch { }

            try { h.UptimeHours = GetTickCount64() / 3600000.0; } catch { }
            var cpus = Wmi.Query(Wmi.Cim, "SELECT Name, NumberOfCores, NumberOfLogicalProcessors FROM Win32_Processor", P);
            if (cpus.Count > 0)
            {
                h.Cpu = Wmi.Str(cpus[0], "Name");
                h.Cores = (int)cpus.Sum(c => Wmi.Long(c, "NumberOfCores"));
                h.Threads = (int)cpus.Sum(c => Wmi.Long(c, "NumberOfLogicalProcessors"));
                if (cpus.Count > 1) h.Cpu = cpus.Count + " x " + h.Cpu;
            }

            foreach (var o in Wmi.Query(Wmi.Cim, "SELECT Manufacturer, Model, PCSystemType FROM Win32_ComputerSystem", P))
            {
                h.PcMaker = Wmi.Str(o, "Manufacturer"); h.PcModel = Wmi.Str(o, "Model");
                if (h.PcMaker.Length > 0 && h.PcModel.StartsWith(h.PcMaker, StringComparison.OrdinalIgnoreCase)) h.PcMaker = "";
                if (Wmi.Long(o, "PCSystemType") == 2) h.IsLaptop = true;
            }
            foreach (var o in Wmi.Query(Wmi.Cim, "SELECT ChassisTypes FROM Win32_SystemEnclosure", P))
            {
                var laptopTypes = new[] { 8, 9, 10, 11, 14, 30, 31, 32 };
                if (Wmi.Raw(o, "ChassisTypes") is Array arr)
                    foreach (var t in arr) if (laptopTypes.Contains(Convert.ToInt32(t))) h.IsLaptop = true;
            }
            foreach (var o in Wmi.Query(Wmi.Cim, "SELECT Manufacturer, Product FROM Win32_BaseBoard", P))
            { h.BoardMaker = Wmi.Str(o, "Manufacturer"); h.BoardModel = Wmi.Str(o, "Product"); }
            foreach (var o in Wmi.Query(Wmi.Cim, "SELECT SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS", P))
            {
                h.Bios = Wmi.Str(o, "SMBIOSBIOSVersion");
                try { var d = Wmi.Str(o, "ReleaseDate"); if (d.Length > 0) { var dt = ManagementDateTimeConverter.ToDateTime(d); h.BiosDate = dt.ToString("d MMM yyyy"); h.BiosYear = dt.Year; } } catch { }
            }
            foreach (var o in Wmi.Query(Wmi.Cim, "SELECT Caption, BuildNumber, TotalVisibleMemorySize FROM Win32_OperatingSystem", P))
            {
                h.Os = Wmi.Str(o, "Caption").Replace("Microsoft ", ""); h.OsBuild = Wmi.Str(o, "BuildNumber");
                h.VisibleRam = Wmi.Long(o, "TotalVisibleMemorySize") * 1024;
            }

            // Memory sticks
            foreach (var o in Wmi.Query(Wmi.Cim, "SELECT * FROM Win32_PhysicalMemory", P))
            {
                var m = new MemModule
                {
                    Slot = Wmi.Str(o, "DeviceLocator"),
                    Bank = Wmi.Str(o, "BankLabel"),
                    Bytes = Wmi.Long(o, "Capacity"),
                    RatedMTs = (int)Wmi.Long(o, "Speed"),
                    RunningMTs = (int)Wmi.Long(o, "ConfiguredClockSpeed"),
                    VoltageMv = (int)Wmi.Long(o, "ConfiguredVoltage"),
                    FormFactorCode = (int)Wmi.Long(o, "FormFactor"),
                    Maker = MakerName(Wmi.Str(o, "Manufacturer")),
                    PartNumber = CleanPart(Wmi.Str(o, "PartNumber")),
                };
                m.Type = TypeName((int)Wmi.Long(o, "SMBIOSMemoryType"), (int)Wmi.Long(o, "MemoryType"), out m.TypeVerified);
                m.FormFactor = FormName(m.FormFactorCode);
                m.LikelySoldered = m.Type.StartsWith("LPDDR") || m.FormFactorCode == 4 || m.FormFactorCode == 10 || m.FormFactorCode == 15;
                h.Modules.Add(m);
            }

            // Slots and board-reported maximum (Use 3 = system memory)
            int slots = 0; long max = 0;
            foreach (var o in Wmi.Query(Wmi.Cim, "SELECT * FROM Win32_PhysicalMemoryArray", P))
            {
                long use = Wmi.Long(o, "Use");
                if (use != 3 && use != 0) continue;
                slots += (int)Wmi.Long(o, "MemoryDevices");
                long kb = Wmi.Long(o, "MaxCapacityEx");
                if (kb <= 0) kb = Wmi.Long(o, "MaxCapacity");
                max += kb * 1024;
            }
            h.Slots = slots > 0 ? slots : -1;
            h.BoardMax = max > 0 ? max : -1;

            // Physical disks
            foreach (var o in Wmi.Query(Wmi.Storage, "SELECT * FROM MSFT_PhysicalDisk", P))
            {
                var d = new DiskInfo { Name = Wmi.Str(o, "FriendlyName"), Bytes = Wmi.Long(o, "Size") };
                if (int.TryParse(Wmi.Str(o, "DeviceId"), out var n)) d.Number = n;
                int media = (int)Wmi.Long(o, "MediaType"), bus = (int)Wmi.Long(o, "BusType");
                d.Bus = BusName(bus);
                d.IsUsb = bus == 7;
                d.IsCard = bus == 12 || bus == 13;
                if (bus == 17) { d.IsSsd = d.IsNvme = true; d.Kind = "NVMe SSD"; d.KindVerified = true; }
                else if (media == 4) { d.IsSsd = true; d.Kind = bus == 11 ? "SATA SSD" : d.IsUsb ? "SSD" : "SSD (" + d.Bus + ")"; d.KindVerified = true; }
                else if (media == 3) { d.IsHdd = true; d.Kind = "Mechanical HDD"; d.KindVerified = true; }
                else if (media == 5) { d.IsSsd = true; d.Kind = "Storage-class memory"; d.KindVerified = true; }
                if (d.IsUsb) d.Kind += " on USB";
                h.Disks.Add(d);
            }
            foreach (var o in Wmi.Query(Wmi.Storage, "SELECT DiskNumber, DriveLetter FROM MSFT_Partition", P))
            {
                var raw = Wmi.Raw(o, "DriveLetter");
                char c = '\0';
                try { c = raw is char ch ? ch : raw == null ? '\0' : Convert.ToChar(Convert.ToUInt16(raw)); } catch { }
                if (!char.IsLetter(c)) continue;
                var disk = h.Disks.FirstOrDefault(x => x.Number == (int)Wmi.Long(o, "DiskNumber"));
                if (disk != null) disk.Letters.Add(char.ToUpperInvariant(c));
            }
            if (h.Disks.Count == 0)
                foreach (var o in Wmi.Query(Wmi.Cim, "SELECT Model, Size, Index FROM Win32_DiskDrive", P))
                    h.Disks.Add(new DiskInfo { Name = Wmi.Str(o, "Model"), Bytes = Wmi.Long(o, "Size"), Number = (int)Wmi.Long(o, "Index") });

            try
            {
                foreach (var di in DriveInfo.GetDrives())
                {
                    // Audit P1-15: one drive that errors (locked, ejected, BitLocker) must not hide the rest.
                    try
                    {
                        if (di.DriveType != DriveType.Fixed || !di.IsReady) continue;
                        var v = new VolumeInfo { Letter = char.ToUpperInvariant(di.Name[0]), Free = di.AvailableFreeSpace, Total = di.TotalSize };
                        try { v.Label = di.VolumeLabel; } catch { }
                        v.IsSystem = v.Letter == h.SystemDrive;
                        v.Disk = h.Disks.FirstOrDefault(d => d.Letters.Contains(v.Letter));
                        h.Volumes.Add(v);
                    }
                    catch (Exception e) { P.Add($"Could not read drive {di.Name}: {e.Message}"); }
                }
            }
            catch (Exception e) { P.Add("Could not list drives: " + e.Message); }
            return h;
        }

        static string TypeName(int smbios, int legacy, out bool known)
        {
            known = true;
            switch (smbios)
            {
                case 18: return "DDR"; case 19: return "DDR2"; case 24: return "DDR3"; case 26: return "DDR4";
                case 27: return "LPDDR"; case 28: return "LPDDR2"; case 29: return "LPDDR3"; case 30: return "LPDDR4";
                case 34: return "DDR5"; case 35: return "LPDDR5";
            }
            switch (legacy) { case 20: return "DDR"; case 21: return "DDR2"; case 24: return "DDR3"; case 26: return "DDR4"; case 34: return "DDR5"; }
            known = false;
            return smbios > 2 ? $"Unknown (code {smbios})" : "Unknown";
        }

        static string FormName(int ff)
        {
            switch (ff)
            {
                case 8: return "DIMM (desktop)";
                case 12: return "SO-DIMM (laptop)";
                case 4: case 10: case 15: return "Soldered chips";
                case 0: return "Unknown";
                default: return "Other (code " + ff + ")";
            }
        }

        static string BusName(int b)
        {
            switch (b)
            {
                case 1: return "SCSI"; case 3: return "ATA"; case 7: return "USB"; case 8: return "RAID"; case 10: return "SAS";
                case 11: return "SATA"; case 12: return "SD card"; case 13: return "MMC"; case 15: return "Virtual"; case 16: return "Storage Spaces";
                case 17: return "NVMe"; default: return "Unknown";
            }
        }

        static readonly Dictionary<string, string> Jedec = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            {"80CE","Samsung"},{"CE00","Samsung"},{"80AD","SK hynix"},{"AD00","SK hynix"},{"802C","Micron"},{"2C00","Micron"},
            {"859B","Crucial"},{"9B05","Crucial"},{"0198","Kingston"},{"9801","Kingston"},{"04CD","G.Skill"},{"CD04","G.Skill"},
            {"029E","Corsair"},{"9E02","Corsair"},{"04CB","ADATA"},{"CB04","ADATA"},{"8551","Qimonda"},{"0443","Ramaxel"},{"4304","Ramaxel"},
            {"8C4F","Hyundai"},{"0215","Transcend"},{"014F","Transcend"},{"8A76","Patriot"},{"0B70","Lexar"},{"8632","Team"},{"04EF","Team"},
        };

        static string MakerName(string raw)
        {
            var r = raw.Trim();
            if (r.Length == 0 || r.Equals("Undefined", StringComparison.OrdinalIgnoreCase) || r.Trim('0').Length == 0) return "";
            var key = r.Replace("0x", "").Replace(" ", "");
            if (key.Length >= 4 && Jedec.TryGetValue(key.Substring(0, 4), out var name)) return name;
            return r;
        }

        static string CleanPart(string p)
        {
            p = p.Trim();
            var u = p.ToUpperInvariant();
            if (p.Length < 4 || u.Contains("UNDEFINED") || u.Contains("NOT SPECIFIED") || u.Contains("UNKNOWN") || u.Distinct().Count() <= 2) return "";
            return p;
        }
    }
}
