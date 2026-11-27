using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MemoryAdvisor
{
    public class PageFileEntry
    {
        public string Path = "";
        public int InitMb, MaxMb;
        public char Drive => Path.Length > 1 && Path[1] == ':' ? char.ToUpperInvariant(Path[0]) : '?';
        public bool WindowsSized => InitMb == 0 && MaxMb == 0;
        public string Line => $"{Path} {InitMb} {MaxMb}";

        public static PageFileEntry Parse(string line)
        {
            var parts = (line ?? "").Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return null;
            var e = new PageFileEntry();
            if (parts.Length >= 3 && int.TryParse(parts[parts.Length - 1], out var mx) && int.TryParse(parts[parts.Length - 2], out var ini))
            { e.Path = string.Join(" ", parts.Take(parts.Length - 2)); e.InitMb = ini; e.MaxMb = mx; }
            else e.Path = string.Join(" ", parts);
            return e;
        }

        public string Describe()
        {
            if (Drive == '?') return "Windows manages virtual memory on all drives automatically.";
            return WindowsSized ? $"{Drive}:  Windows picks the size" : $"{Drive}:  {InitMb:N0} MB to {MaxMb:N0} MB (custom)";
        }
    }

    public class PageFileUse
    {
        public string Path = "";
        public int AllocMb, UsedMb, PeakMb;
        public char Drive => Path.Length > 1 && Path[1] == ':' ? char.ToUpperInvariant(Path[0]) : '?';
    }

    public class PageFileState
    {
        public const string Key = @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management";
        // The app's own key. Only admins can write under HKLM\SOFTWARE, so a standard user can't plant a backup
        // (audit P0-1). There are no files, so there are no folder links to follow either.
        public const string AppKey = @"SOFTWARE\MemoryAdvisor";
        const string MutexName = @"Global\MemoryAdvisorPagefile";

        // Tests only: a throwaway key to stand in for HKLM. It is internal, so only code compiled into the same
        // program can set it, and the shipped app never does. Everything else always uses the real HKLM.
#pragma warning disable 0649   // set only by the tests
        internal static RegistryKey TestRoot;
#pragma warning restore 0649
        static RegistryKey Lm => TestRoot ?? Registry.LocalMachine;

        public bool Automatic, Disabled;
        public bool ReadFailed;   // the setting couldn't be read: never build a new setting from this
        public List<PageFileEntry> Entries = new List<PageFileEntry>();
        public string[] Raw = new string[0];
        public List<PageFileUse> InUse = new List<PageFileUse>();
        public long CommitTotal, CommitLimit, CommitPeak, PhysTotal, PhysAvail;
        public bool BackupExists;
        public string BackupInfo = "";

        public int InUseMbOn(char d) => InUse.Where(u => u.Drive == char.ToUpperInvariant(d)).Sum(u => u.AllocMb);
        public List<char> Drives(char sys) => Automatic ? new List<char> { sys } : Entries.Select(e => e.Drive).Where(c => c != '?').Distinct().ToList();

        public static PageFileState Read(List<string> problems)
        {
            var s = new PageFileState();
            try
            {
                using (var k = Lm.OpenSubKey(Key, false))
                    s.Raw = ReadRaw(k);
            }
            catch (Exception e) { s.ReadFailed = true; problems?.Add("Could not read the page file setting: " + e.Message); }
            s.Entries = s.Raw.Select(PageFileEntry.Parse).Where(e => e != null).ToList();
            s.Automatic = s.Entries.Any(e => e.Drive == '?');
            s.Disabled = s.Entries.Count == 0;

            foreach (var o in Wmi.Query(Wmi.Cim, "SELECT Name, AllocatedBaseSize, CurrentUsage, PeakUsage FROM Win32_PageFileUsage", problems))
                s.InUse.Add(new PageFileUse { Path = Wmi.Str(o, "Name"), AllocMb = (int)Wmi.Long(o, "AllocatedBaseSize"), UsedMb = (int)Wmi.Long(o, "CurrentUsage"), PeakMb = (int)Wmi.Long(o, "PeakUsage") });

            if (Native.GetPerformanceInfo(out var pi, (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.PERFORMANCE_INFORMATION))))
            {
                long page = (long)pi.PageSize.ToUInt64();
                s.CommitTotal = (long)pi.CommitTotal.ToUInt64() * page;
                s.CommitLimit = (long)pi.CommitLimit.ToUInt64() * page;
                s.CommitPeak = (long)pi.CommitPeak.ToUInt64() * page;
                s.PhysTotal = (long)pi.PhysicalTotal.ToUInt64() * page;
                s.PhysAvail = (long)pi.PhysicalAvailable.ToUInt64() * page;
            }
            else problems?.Add("Could not read memory usage from Windows.");

            try
            {
                using (var k = Lm.OpenSubKey(AppKey, false))
                {
                    var saved = k?.GetValue("BackupSaved") as string;
                    s.BackupExists = saved != null;
                    if (s.BackupExists) s.BackupInfo = "Original setting saved by Memory Advisor on " + saved;
                }
            }
            catch { }
            return s;
        }

        static string[] ReadRaw(RegistryKey k)
        {
            var v = k?.GetValue("PagingFiles");
            if (v is string[] arr) return arr.Where(x => !string.IsNullOrWhiteSpace(x)).ToArray();
            if (v is string one && one.Trim().Length > 0) return new[] { one };
            return new string[0];
        }

        // A page file line: "?:\pagefile.sys", or a drive, an optional folder, "pagefile.sys" in any case,
        // and optionally two sizes. Spacing is free, as Windows allows (audit P1-2, P1-3).
        static readonly Regex Safe = new Regex(
            @"^(?:\?|[A-Za-z]):\\(?:[^\\/:*?""<>|\x00-\x1f]+\\)*pagefile\.sys(?:\s+\d{1,7}\s+\d{1,7})?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static bool IsSafeLine(string l) => l != null && Safe.IsMatch(l.Trim()) && !l.Contains(@"\..\") && !l.Contains("|");

        static void Validate(string[] lines, bool allowEmpty)
        {
            if (lines.Length == 0 && !allowEmpty) throw new ArgumentException("Refusing to write an empty page file setting: that would turn virtual memory off.");
            foreach (var l in lines)
                if (!IsSafeLine(l)) throw new ArgumentException("Refusing an unexpected page file line: " + l);
        }

        // Extra checks for what the app itself writes (the original is restored exactly as Windows had it).
        static void ValidateNew(string[] lines)
        {
            Validate(lines, allowEmpty: false);
            var entries = lines.Select(PageFileEntry.Parse).ToList();
            if (entries.Any(e => e.Drive == '?') && entries.Count > 1) throw new ArgumentException("Refusing to mix \"all drives automatically\" with single drives.");
            if (entries.Select(e => e.Drive).Distinct().Count() != entries.Count) throw new ArgumentException("Refusing two page files on the same drive.");
            foreach (var e in entries.Where(x => x.Drive != '?' && !x.WindowsSized))
                if (e.InitMb < 16 || e.MaxMb < e.InitMb) throw new ArgumentException($"Refusing sizes {e.InitMb}-{e.MaxMb} MB: the starting size must be at least 16 MB and no bigger than the largest size.");
        }

        static Mutex Lock()
        {
            var m = new Mutex(false, MutexName);
            try { if (!m.WaitOne(TimeSpan.FromSeconds(30))) throw new TimeoutException("Another Memory Advisor change is still running."); }
            catch (AbandonedMutexException) { }
            return m;
        }

        // ---------- Runs in the elevated helper process ----------

        public static int HelperApply(string packed)
        {
            ClearError();
            try
            {
                var lines = (packed ?? "").Split('|').Select(x => x.Trim()).Where(x => x.Length > 0).ToArray();
                ValidateNew(lines);
                var m = Lock();
                try
                {
                    using (var k = Lm.OpenSubKey(Key, true))
                    using (var app = Lm.CreateSubKey(AppKey))
                    {
                        if (k == null) throw new InvalidOperationException("Windows memory settings key not found.");
                        if (app.GetValue("BackupSaved") == null)
                        {
                            // First change: keep Windows' own lines exactly as they were. If they couldn't be restored later,
                            // don't change anything (a backup that can't be restored is no backup).
                            var cur = ReadRaw(k);
                            foreach (var l in cur)
                                if (!IsSafeLine(l)) throw new InvalidOperationException("The current page file setting has a line Memory Advisor can't restore later, so it won't change anything: " + l);
                            app.SetValue("BackupLines", cur, RegistryValueKind.MultiString);
                            app.SetValue("BackupWasOff", cur.Length == 0 ? 1 : 0, RegistryValueKind.DWord);
                            app.SetValue("BackupSaved", DateTime.Now.ToString("d MMM yyyy, HH:mm"), RegistryValueKind.String);   // written last: marks the backup complete
                        }
                        k.SetValue("PagingFiles", lines, RegistryValueKind.MultiString);
                    }
                }
                finally { m.ReleaseMutex(); m.Dispose(); }
                return 0;
            }
            catch (Exception e) { WriteError(e); return 2; }
        }

        public static int HelperRestore()
        {
            ClearError();
            try
            {
                var m = Lock();
                try
                {
                    using (var app = Lm.OpenSubKey(AppKey, true))
                    {
                        if (app?.GetValue("BackupSaved") == null) { WriteError(new InvalidOperationException("There's no saved setting to go back to.")); return 3; }
                        var lines = (app.GetValue("BackupLines") as string[] ?? new string[0]).Select(x => x.Trim()).Where(x => x.Length > 0).ToArray();
                        bool wasOff = Convert.ToInt32(app.GetValue("BackupWasOff") ?? 0) == 1;
                        // An empty backup only counts when the original really had virtual memory off (audit P1-1).
                        Validate(lines, allowEmpty: wasOff);
                        using (var k = Lm.OpenSubKey(Key, true))
                        {
                            if (k == null) throw new InvalidOperationException("Windows memory settings key not found.");
                            k.SetValue("PagingFiles", lines, RegistryValueKind.MultiString);
                        }
                        // The restore has worked. Tidying the backup is best effort and never turns success into failure (audit P1-5).
                        try { app.DeleteValue("BackupSaved", false); app.DeleteValue("BackupLines", false); app.DeleteValue("BackupWasOff", false); } catch { }
                    }
                }
                finally { m.ReleaseMutex(); m.Dispose(); }
                return 0;
            }
            catch (Exception e) { WriteError(e); return 2; }
        }

        static void ClearError()
        {
            try { using (var app = Lm.CreateSubKey(AppKey)) app.DeleteValue("LastError", false); } catch { }
        }

        static void WriteError(Exception e)
        {
            try { using (var app = Lm.CreateSubKey(AppKey)) app.SetValue("LastError", e.Message, RegistryValueKind.String); } catch { }
        }

        public static string LastError()
        {
            try { using (var app = Lm.OpenSubKey(AppKey, false)) return app?.GetValue("LastError") as string ?? "unknown error"; }
            catch { return "unknown error"; }
        }

        public static bool IsAdmin()
        {
            try { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); } catch { return false; }
        }

        /// <summary>
        /// Runs this exe again with admin rights. Returns -1 when the user says no to the admin prompt.
        /// Call it from a background thread: it waits for the prompt and the helper (audit P1-13).
        /// The owner window keeps the admin prompt in front of the app.
        /// </summary>
        public static int RunElevated(string args, IntPtr owner)
        {
            var psi = new ProcessStartInfo(Application.ExecutablePath, args) { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden, ErrorDialogParentHandle = owner };
            if (!IsAdmin()) psi.Verb = "runas";
            try
            {
                using (var p = Process.Start(psi)) { p.WaitForExit(); return p.ExitCode; }
            }
            catch (Win32Exception e) when (e.NativeErrorCode == 1223) { return -1; }
        }

        public static Task<int> ApplyAsync(string[] lines, IWin32Window owner)
        {
            var h = owner?.Handle ?? IntPtr.Zero;
            var args = "--apply \"" + string.Join("|", lines) + "\"";
            return Task.Run(() => RunElevated(args, h));
        }

        public static Task<int> RestoreAsync(IWin32Window owner)
        {
            var h = owner?.Handle ?? IntPtr.Zero;
            return Task.Run(() => RunElevated("--restore", h));
        }
    }
}
