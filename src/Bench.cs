using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace MemoryAdvisor
{
    public class BenchResult
    {
        public double RamLatencyNs = double.NaN, RamCopyGBs = double.NaN;
        public double DiskWriteMBs = double.NaN, DiskSeqReadMBs = double.NaN, Disk4kMBs = double.NaN, Disk4kLatencyUs = double.NaN;
        public char Drive;
        public string DiskKind = "", DiskError = "";
        public int Rounds;
        public double LatencyRatio => RamLatencyNs > 0 && Disk4kLatencyUs > 0 ? Disk4kLatencyUs * 1000 / RamLatencyNs : double.NaN;
        public double SpeedRatio => RamCopyGBs > 0 && Disk4kMBs > 0 ? RamCopyGBs * 1024 / Disk4kMBs : double.NaN;
        public BenchResult Clone() => (BenchResult)MemberwiseClone();

        public string Describe()
        {
            var lines = new List<string>
            {
                $"Real RAM, one random read:        {Fmt.Num(RamLatencyNs, "0")} nanoseconds",
                $"Drive {Drive}:, one small random read:  {Fmt.Num(Disk4kLatencyUs, "0")} microseconds"
                    + (double.IsNaN(LatencyRatio) ? "" : $"   ->  about {Ratio(LatencyRatio)} times slower"),
                "",
                $"Real RAM copy speed (one core):   {Fmt.Num(RamCopyGBs, "0.0")} GB/s",
                $"Drive {Drive}:, small random reads:     {Fmt.Num(Disk4kMBs, "0.0")} MB/s"
                    + (double.IsNaN(SpeedRatio) ? "" : $"   ->  about {Ratio(SpeedRatio)} times slower"),
                $"Drive {Drive}:, reading start to end:   {Fmt.Num(DiskSeqReadMBs, "0")} MB/s",
                $"Drive {Drive}:, writing start to end:   {Fmt.Num(DiskWriteMBs, "0")} MB/s",
            };
            if (DiskError.Length > 0) lines.Add("Drive test problem: " + DiskError);
            lines.Add("");
            lines.Add("Virtual memory is mostly small random reads, so the first two lines matter most.");
            return string.Join(Environment.NewLine, lines);
        }

        public static string Ratio(double r) => r >= 100 ? (Math.Round(r / 10) * 10).ToString("N0") : r.ToString("0");
    }

    public static class Bench
    {
        static int[] chain;
        static byte[] src, dst;
        static int sink;

        public static double RamLatency()
        {
            if (chain == null)
            {
                const int n = 1 << 24; // 64 MB, much bigger than CPU cache
                var a = new int[n];
                for (int i = 0; i < n; i++) a[i] = i;
                var rng = new Random(12345);
                for (int i = n - 1; i > 0; i--) { int j = rng.Next(i); int t = a[i]; a[i] = a[j]; a[j] = t; } // one big random loop
                chain = a;
            }
            var c = chain; int p = 0; const int steps = 4000000;
            var sw = Stopwatch.StartNew();
            for (int k = 0; k < steps; k++) p = c[p];
            sw.Stop(); sink = p;
            return sw.Elapsed.TotalMilliseconds * 1e6 / steps;
        }

        public static double RamCopy()
        {
            const int n = 128 << 20;
            if (src == null) { src = new byte[n]; dst = new byte[n]; for (int i = 0; i < n; i += 4096) src[i] = 1; }
            Buffer.BlockCopy(src, 0, dst, 0, n);
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < 4; i++) Buffer.BlockCopy(src, 0, dst, 0, n);
            sw.Stop();
            return 4.0 * n / sw.Elapsed.TotalSeconds / Fmt.GB;
        }

        public static void Free() { chain = null; src = dst = null; GC.Collect(); }

        static double Median(List<double> v)
        {
            if (v.Count == 0) return double.NaN;
            var s = v.OrderBy(x => x).ToList();
            return s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2;
        }

        public static string TestFolder(char drive)
        {
            var temp = Path.GetTempPath();
            if (char.ToUpperInvariant(temp[0]) == char.ToUpperInvariant(drive)) return temp;
            return drive + @":\MemoryAdvisorTest";
        }

        static readonly object gate = new object();

        // Audit P1-12: only one test at a time; they share the test file and the memory buffers.
        public static BenchResult Run(char drive, long freeBytes, TimeSpan duration, CancellationToken ct, Action<BenchResult, string> progress)
        {
            lock (gate) return RunOne(drive, freeBytes, duration, ct, progress);
        }

        static BenchResult RunOne(char drive, long freeBytes, TimeSpan duration, CancellationToken ct, Action<BenchResult, string> progress)
        {
            var r = new BenchResult { Drive = char.ToUpperInvariant(drive) };
            var deadline = DateTime.UtcNow + duration;
            var lat = new List<double>(); var copy = new List<double>(); var rnd = new List<double>(); var rlat = new List<double>(); var seq = new List<double>();

            void Report(string stage)
            {
                r.RamLatencyNs = Median(lat); r.RamCopyGBs = copy.Count > 0 ? copy.Max() : double.NaN;
                r.Disk4kMBs = Median(rnd); r.Disk4kLatencyUs = Median(rlat); r.DiskSeqReadMBs = seq.Count > 0 ? seq.Max() : double.NaN;
                progress?.Invoke(r.Clone(), stage);
            }

            Report("Measuring your real RAM");
            lat.Add(RamLatency()); copy.Add(RamCopy());
            Report("Measured your real RAM");

            DiskTester t = null; string folder = TestFolder(drive); bool madeFolder = false;
            try
            {
                if (!Directory.Exists(folder)) { Directory.CreateDirectory(folder); madeFolder = true; }
                long size = freeBytes > 6 * Fmt.GB ? Fmt.GB : freeBytes > 1536 * Fmt.MB ? 256 * Fmt.MB : 0;
                if (size == 0) throw new IOException("not enough free space for a drive test");
                t = new DiskTester(Path.Combine(folder, "memory-advisor-speedtest.tmp"), size);
                Report("Writing a test file to your drive");
                r.DiskWriteMBs = t.WriteAll(ct);
            }
            catch (Exception e) { r.DiskError = e.Message; t?.Dispose(); t = null; }

            try
            {
                do
                {
                    if (t != null)
                    {
                        Report("Reading small random pieces from your drive");
                        var (mbs, us) = t.Random4k(3, ct);
                        if (mbs > 0) { rnd.Add(mbs); rlat.Add(us); }
                        if (ct.IsCancellationRequested) break;
                        Report("Reading the test file start to end");
                        var s = t.SeqRead(2, ct);
                        if (s > 0) seq.Add(s);
                    }
                    if (ct.IsCancellationRequested) break;
                    Report("Measuring your real RAM again");
                    copy.Add(RamCopy()); lat.Add(RamLatency());
                    r.Rounds++;
                } while (DateTime.UtcNow < deadline && !ct.IsCancellationRequested);
            }
            catch (Exception e) { r.DiskError = e.Message; }
            finally
            {
                t?.Dispose();
                if (madeFolder) try { Directory.Delete(folder, false); } catch { }
            }
            Report("Done");
            return r;
        }
    }

    sealed class DiskTester : IDisposable
    {
        const int Chunk = 1 << 20;
        readonly SafeFileHandle h;
        readonly IntPtr buf;
        readonly long size;
        long written;

        public DiskTester(string path, long size)
        {
            this.size = size;
            h = Native.CreateFile(path, Native.GENERIC_READ | Native.GENERIC_WRITE, 0, IntPtr.Zero, Native.CREATE_ALWAYS,
                Native.FILE_FLAG_NO_BUFFERING | Native.FILE_FLAG_WRITE_THROUGH | Native.FILE_FLAG_DELETE_ON_CLOSE, IntPtr.Zero);
            if (h.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
            buf = Native.VirtualAlloc(IntPtr.Zero, (UIntPtr)Chunk, Native.MEM_COMMIT | Native.MEM_RESERVE, Native.PAGE_READWRITE);
            if (buf == IntPtr.Zero) { h.Dispose(); throw new OutOfMemoryException(); }
            var tmp = new byte[Chunk]; new Random().NextBytes(tmp); Marshal.Copy(tmp, 0, buf, Chunk);
        }

        void Seek(long pos) { if (!Native.SetFilePointerEx(h, pos, out _, 0)) throw new Win32Exception(Marshal.GetLastWin32Error()); }

        public double WriteAll(CancellationToken ct)
        {
            Seek(0); written = 0;
            var sw = Stopwatch.StartNew();
            while (written < size && !ct.IsCancellationRequested)
            {
                if (!Native.WriteFile(h, buf, Chunk, out uint w, IntPtr.Zero)) throw new Win32Exception(Marshal.GetLastWin32Error());
                written += w;
            }
            return written / (double)Fmt.MB / sw.Elapsed.TotalSeconds;
        }

        public double SeqRead(double maxSeconds, CancellationToken ct)
        {
            if (written < Chunk) return 0;
            Seek(0); long done = 0;
            var sw = Stopwatch.StartNew();
            while (done + Chunk <= written && sw.Elapsed.TotalSeconds < maxSeconds && !ct.IsCancellationRequested)
            {
                if (!Native.ReadFile(h, buf, Chunk, out uint n, IntPtr.Zero) || n == 0) break;
                done += n;
            }
            return done / (double)Fmt.MB / sw.Elapsed.TotalSeconds;
        }

        public (double mbs, double latencyUs) Random4k(double seconds, CancellationToken ct)
        {
            long blocks = written / 4096;
            if (blocks < 16) return (0, 0);
            var rng = new Random(); long count = 0;
            var sw = Stopwatch.StartNew();
            while (sw.Elapsed.TotalSeconds < seconds && !ct.IsCancellationRequested)
            {
                Seek((long)(rng.NextDouble() * (blocks - 1)) * 4096);
                if (!Native.ReadFile(h, buf, 4096, out uint n, IntPtr.Zero) || n == 0) break;
                count++;
            }
            double sec = sw.Elapsed.TotalSeconds;
            if (count == 0) return (0, 0);
            return (count * 4096.0 / Fmt.MB / sec, sec * 1e6 / count);
        }

        public void Dispose()
        {
            h.Dispose();
            Native.VirtualFree(buf, UIntPtr.Zero, Native.MEM_RELEASE);
        }
    }
}
