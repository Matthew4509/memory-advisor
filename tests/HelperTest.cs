// Runs the real HelperApply / HelperRestore code against a THROWAWAY registry key.
// "HKLM" is PageFileState.TestRoot, a throwaway key at HKCU\Software\MemoryAdvisorAudit\HKLM,
// and the test stops unless a marker proves it is in use. The process is not elevated, so a real HKLM write would fail anyway.
// Based on the 27 Nov 2026 audit tests (H1-H12), updated now that the backup lives in HKLM\SOFTWARE\MemoryAdvisor.
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Win32;
using MemoryAdvisor;

static class HelperTest
{
    [DllImport("advapi32.dll")] static extern int RegOverridePredefKey(IntPtr hKey, IntPtr hNewKey);
    static readonly IntPtr HKLM = new IntPtr(unchecked((int)0x80000002));
    const string Fake = @"Software\MemoryAdvisorAudit\HKLM";
    static int pass, fail;
    static RegistryKey fakeKey;

    static void Check(string n, bool ok, string d = "") { if (ok) pass++; else fail++; Console.WriteLine((ok ? "PASS " : "FAIL ") + n + (d.Length > 0 ? "  | " + d : "")); }
    static RegistryKey MM() => Registry.CurrentUser.CreateSubKey(Fake + @"\" + PageFileState.Key);
    static RegistryKey App() => Registry.CurrentUser.CreateSubKey(Fake + @"\" + PageFileState.AppKey);
    static void SetReg(params string[] lines) { using (var k = MM()) k.SetValue("PagingFiles", lines, RegistryValueKind.MultiString); }
    static string GetReg() { using (var k = MM()) { var v = k.GetValue("PagingFiles"); return v is string[] a ? (a.Length == 0 ? "(empty: virtual memory OFF)" : string.Join(" | ", a)) : "(" + (v?.GetType().Name ?? "missing") + ")"; } }
    static void ClearBackup() { using (var a = App()) foreach (var n in a.GetValueNames()) a.DeleteValue(n, false); }
    static void Reset(params string[] orig) { SetReg(orig); ClearBackup(); }
    static string BakText() { using (var a = App()) return a.GetValue("BackupSaved") == null ? "(no backup)" : string.Join(" | ", a.GetValue("BackupLines") as string[] ?? new string[0]); }

    static int Main()
    {
        // The page file code reads and writes "HKLM" through PageFileState.TestRoot, pointed here at a throwaway HKCU key.
        fakeKey = Registry.CurrentUser.CreateSubKey(Fake);
        PageFileState.TestRoot = fakeKey;
        using (var k = MM()) k.SetValue("AuditMarker", "fake");
        if (PageFileState.TestRoot.OpenSubKey(PageFileState.Key)?.GetValue("AuditMarker") as string != "fake") { Console.WriteLine("ABORT: test root is not the throwaway key"); return 9; }
        Console.WriteLine("Test root confirmed: HKLM -> HKCU\\" + Fake + "\n");

        const string AUTO = @"?:\pagefile.sys";
        var oldDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "MemoryAdvisor");
        bool oldDirBefore = Directory.Exists(oldDir);

        // H1/H2 round trip
        Reset(AUTO);
        int a = PageFileState.HelperApply(@"C:\pagefile.sys 8192 16619");
        Check("H1 apply returns 0 and writes the new line", a == 0 && GetReg() == @"C:\pagefile.sys 8192 16619", $"code {a}, reg {GetReg()}, backup {BakText()}");
        int r = PageFileState.HelperRestore();
        Check("H2 restore puts the original back and removes the backup", r == 0 && GetReg() == AUTO && BakText() == "(no backup)", $"code {r}, reg {GetReg()}");

        // H3/H8 (P0-1): no backup or error file in the shared ProgramData folder, so nothing to plant and no link to follow.
        Check("H3/H8 the helper writes no files to ProgramData", Directory.Exists(oldDir) == oldDirBefore, "backup now lives in HKLM\\" + PageFileState.AppKey + " (admins only)");

        // H4 (P1-1) a backup marked saved but with no lines must not turn virtual memory off
        Reset(AUTO);
        using (var k = App()) { k.SetValue("BackupSaved", "test"); k.SetValue("BackupLines", new string[0], RegistryValueKind.MultiString); k.SetValue("BackupWasOff", 0, RegistryValueKind.DWord); }
        r = PageFileState.HelperRestore();
        Check("H4 an empty backup does not turn virtual memory off", GetReg() == AUTO && r != 0, $"code {r}, reg {GetReg()}");

        // H4b backup marker with the lines missing altogether
        Reset(AUTO);
        using (var k = App()) k.SetValue("BackupSaved", "test");
        r = PageFileState.HelperRestore();
        Check("H4b a backup with no lines does not turn virtual memory off", GetReg() == AUTO && r != 0, $"code {r}, reg {GetReg()}");

        // H5 (D1, owner's call) stale backup: still returns the first-ever original. Shown, not counted.
        Reset(AUTO);
        PageFileState.HelperApply(@"C:\pagefile.sys 4096 8192");
        SetReg(@"C:\pagefile.sys 0 0");
        PageFileState.HelperApply(@"C:\pagefile.sys 6144 12288");
        PageFileState.HelperRestore();
        Console.WriteLine($"INFO H5 (D1, your call) restore after a change made in Windows returns: {GetReg()}");

        // H9 two saves at once keep the true original
        int lost = 0, rounds = 200;
        for (int i = 0; i < rounds; i++)
        {
            Reset(AUTO);
            var t1 = Task.Run(() => PageFileState.HelperApply(@"C:\pagefile.sys 4096 8192"));
            var t2 = Task.Run(() => PageFileState.HelperApply(@"C:\pagefile.sys 6144 12288"));
            Task.WaitAll(t1, t2);
            if (BakText() != AUTO) lost++;
        }
        Check($"H9 two saves at once keep the true original ({rounds} rounds)", lost == 0, $"original lost in {lost} of {rounds}");

        // H10 original stored as a single string (REG_SZ)
        using (var k = MM()) { k.DeleteValue("PagingFiles", false); k.SetValue("PagingFiles", @"C:\pagefile.sys 2048 4096", RegistryValueKind.String); }
        ClearBackup();
        PageFileState.HelperApply(@"C:\pagefile.sys 8192 16619");
        PageFileState.HelperRestore();
        Check("H10 a single-string original restores", GetReg() == @"C:\pagefile.sys 2048 4096", $"reg {GetReg()}");

        // H11 (P1-2) originals in shapes Windows accepts
        foreach (var orig in new[] { @"C:\pagefile.sys", @"c:\Pagefile.sys  0  0", @"E:\swap folder\pagefile.sys 1024 2048" })
        {
            Reset(orig);
            a = PageFileState.HelperApply(@"C:\pagefile.sys 8192 16619");
            r = PageFileState.HelperRestore();
            Check($"H11 original [{orig}] restores exactly", a == 0 && r == 0 && GetReg() == orig, $"apply {a}, restore {r}, reg {GetReg()}, error '{PageFileState.LastError()}'");
        }

        // H12 (P1-6) error text is fresh
        Reset(AUTO);
        PageFileState.HelperApply("bad line");
        PageFileState.HelperApply(@"C:\pagefile.sys 8192 16619");
        ClearBackup();
        r = PageFileState.HelperRestore();
        Check("H12 a failed restore doesn't show an old, unrelated error", r == 3 && !PageFileState.LastError().Contains("unexpected page file line"), $"code {r}, shown: 'Couldn't restore: {PageFileState.LastError()}'");

        // H13 an original that really was "off" restores to off
        Reset(new string[0]);
        PageFileState.HelperApply(@"C:\pagefile.sys 8192 16619");
        r = PageFileState.HelperRestore();
        Check("H13 an original with virtual memory off restores to off", r == 0 && GetReg() == "(empty: virtual memory OFF)", $"code {r}, reg {GetReg()}");

        // H14 apply refuses empty and hostile lines
        Reset(AUTO);
        Check("H14 apply refuses an empty setting", PageFileState.HelperApply("") != 0 && GetReg() == AUTO, $"reg {GetReg()}");
        Check("H14b apply refuses a non-page-file path", PageFileState.HelperApply(@"C:\Windows\System32\config\SAM 1 1") != 0 && GetReg() == AUTO, $"reg {GetReg()}");
        Check("H14c apply refuses a .. path", PageFileState.HelperApply(@"C:\x\..\pagefile.sys 1 1") != 0 && GetReg() == AUTO, $"reg {GetReg()}");

        // H15 (P1-3) lines the app builds with an unusual entry on another drive are accepted
        Reset(@"C:\pagefile.sys 0 0", @"E:\swap\Pagefile.sys 0 0");
        a = PageFileState.HelperApply(@"C:\pagefile.sys 4096 8192|E:\swap\Pagefile.sys 0 0");
        Check("H15 a custom-folder entry on another drive doesn't block Save", a == 0, $"code {a}, error '{PageFileState.LastError()}'");

        // H16 an original the app couldn't restore later blocks the change, so nothing is lost
        Reset(@"C:\pagefile.sys 1024");
        a = PageFileState.HelperApply(@"C:\pagefile.sys 4096 8192");
        Check("H16 an unrestorable original blocks the change", a != 0 && GetReg() == @"C:\pagefile.sys 1024" && BakText() == "(no backup)", $"code {a}, reg {GetReg()}, error '{PageFileState.LastError()}'");

        Registry.CurrentUser.DeleteSubKeyTree(@"Software\MemoryAdvisorAudit", false);
        Console.WriteLine($"\n{pass} passed, {fail} failed");
        return fail == 0 ? 0 : 1;
    }
}
