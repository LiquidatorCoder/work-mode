using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

// ---------------------------------------------------------------- what the dashboard shows

static class Words
{
    // Titles come from other programs. Line breaks, signs that turn the reading direction around and endless names have no place on this screen.
    public static string Clean(string t)
    {
        if (string.IsNullOrEmpty(t)) return ""; bool ok = t.Length <= 200; for (int i = 0; ok && i < t.Length; i++) ok = !Odd(t[i]); if (ok) return t.Trim();
        var b = new StringBuilder(); foreach (char c in t) { if (b.Length >= 200) break; if (!Odd(c)) b.Append(c); else if (char.IsControl(c) && b.Length > 0 && b[b.Length - 1] != ' ') b.Append(' '); }
        if (b.Length > 0 && char.IsHighSurrogate(b[b.Length - 1])) b.Length--; return b.ToString().Trim();
    }
    static bool Odd(char c) { return char.IsControl(c) || c == '\u2028' || c == '\u2029' || c >= '\u202A' && c <= '\u202E' || c >= '\u2066' && c <= '\u2069'; }
}
// The last minute and a half of one number.
class Past
{
    readonly float[] v = new float[90]; int at; public int Count;
    public void Add(double x) { v[at] = double.IsNaN(x) ? 0 : (float)x; at = (at + 1) % v.Length; if (Count < v.Length) Count++; }
    float Back(int n) { return v[(at - 1 - n + 2 * v.Length) % v.Length]; }
    public float[] ToArray() { var a = new float[Count]; for (int i = 0; i < Count; i++) a[i] = Back(Count - 1 - i); return a; }
    public double Average(int last) { int n = Math.Min(last, Count); double s = 0; for (int i = 0; i < n; i++) s += Back(i); return n == 0 ? 0 : s / n; }
}
class AppUse { public string Name; public double Cpu; public long Bytes; public int Count; }
class Chat { public string Id = "", Title, Project, State; public DateTime Since; public bool NeedsYou; }
// One AI account. Extra: another weekly limit of the same account, such as one model's own.
class Limit { public string Name, Driver = "", Extra = ""; public double Used, ExtraUsed; public DateTime Resets, Checked; public bool Monthly; }
class Win { public IntPtr Handle; public string Title; public System.Drawing.Bitmap Icon; }
enum Emu { Off, Starting, Ready, Stuck }

class Snap
{
    public double Cpu, DiskBusy; public long RamUsed, RamTotal, DiskFree, DiskTotal;
    public List<AppUse> Apps = new List<AppUse>();
    public List<Win> Windows = new List<Win>();
    public bool T3Up, Tunnel, ChatsKnown; public List<Chat> Chats = new List<Chat>(); public int Helpers; public List<Limit> Limits = new List<Limit>();
    public bool Linux; public int CiJobs = -1; public List<Job> Jobs = new List<Job>(); public DateTime JobsAt; public long LinuxBytes;
    public Emu Emulator; public long EmulatorBytes; public string EmulatorApp = ""; public bool Remote;
    public string Network = ""; public int Battery = -1; public bool Charging;
    public float Volume = -1; public bool Muted;
}

// ---------------------------------------------------------------- CPU, memory, disk, processes

class Meter
{
    [StructLayout(LayoutKind.Sequential)] struct MemStatus { public int Len, Load; public ulong Total, Avail, a, b, c, d, e; }
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MemStatus m);
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    [DllImport("ntdll.dll")] static extern int NtQuerySystemInformation(int cls, IntPtr buf, int len, out int need);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhOpenQuery(string src, IntPtr user, out IntPtr q);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhAddEnglishCounter(IntPtr q, string path, IntPtr user, out IntPtr c);
    [DllImport("pdh.dll")] static extern int PdhCollectQueryData(IntPtr q);
    [StructLayout(LayoutKind.Explicit)] struct PdhValue { [FieldOffset(0)] public int Status; [FieldOffset(8)] public double Value; }
    [DllImport("pdh.dll")] static extern int PdhGetFormattedCounterValue(IntPtr c, int fmt, IntPtr type, out PdhValue v);

    long idle0, total0; IntPtr query; volatile object idleTime; // the disk counter, once Windows has loaded it
    IntPtr buf = Marshal.AllocHGlobal(1 << 20); int bufLen = 1 << 20;
    Dictionary<long, long> before = new Dictionary<long, long>(); DateTime beforeAt;

    public Meter()
    {
        // The first time this takes a second or more, so the other numbers do not wait for it.
        System.Threading.ThreadPool.QueueUserWorkItem(o =>
        {
            IntPtr c; if (PdhOpenQuery(null, IntPtr.Zero, out query) != 0 || PdhAddEnglishCounter(query, @"\PhysicalDisk(_Total)\% Idle Time", IntPtr.Zero, out c) != 0) return;
            PdhCollectQueryData(query); idleTime = c;
        });
        long i, k, u; GetSystemTimes(out i, out k, out u); idle0 = i; total0 = k + u;
    }

    public void Totals(Snap s)
    {
        long i, k, u; GetSystemTimes(out i, out k, out u);
        long t = k + u - total0; // kernel time includes idle time
        s.Cpu = t > 0 ? Math.Max(0, Math.Min(100, 100.0 * (t - (i - idle0)) / t)) : 0;
        idle0 = i; total0 = k + u;
        var m = new MemStatus { Len = Marshal.SizeOf(typeof(MemStatus)) };
        GlobalMemoryStatusEx(ref m);
        s.RamTotal = (long)m.Total; s.RamUsed = (long)(m.Total - m.Avail);
        PdhValue v;
        if (idleTime != null && PdhCollectQueryData(query) == 0 && PdhGetFormattedCounterValue((IntPtr)idleTime, 0x200, IntPtr.Zero, out v) == 0)
            s.DiskBusy = Math.Max(0, Math.Min(100, 100 - v.Value));
        try { var d = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)); s.DiskFree = d.AvailableFreeSpace; s.DiskTotal = d.TotalSize; } catch (IOException) { }
    }

    // One call returns every process with its private memory and CPU time, also those of other users.
    public List<AppUse> Processes()
    {
        int need;
        while (NtQuerySystemInformation(5, buf, bufLen, out need) == unchecked((int)0xC0000004))
        {
            Marshal.FreeHGlobal(buf); bufLen = need + 65536; buf = Marshal.AllocHGlobal(bufLen);
        }
        var now = new Dictionary<long, long>(); DateTime at = DateTime.UtcNow;
        double span = (at - beforeAt).TotalSeconds * 1e7 * Environment.ProcessorCount;
        var sum = new Dictionary<string, AppUse>(StringComparer.OrdinalIgnoreCase);
        for (IntPtr p = buf; ; )
        {
            long pid = Marshal.ReadInt64(p, 80);
            if (pid != 0)
            {
                IntPtr n = Marshal.ReadIntPtr(p, 64); int len = Marshal.ReadInt16(p, 56) / 2;
                string name = n == IntPtr.Zero ? "System" : Marshal.PtrToStringUni(n, len);
                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 4);
                long cpu = Marshal.ReadInt64(p, 40) + Marshal.ReadInt64(p, 48), key = pid ^ (Marshal.ReadInt64(p, 32) << 20);
                now[key] = cpu;
                AppUse a;
                if (!sum.TryGetValue(name, out a)) sum[name] = a = new AppUse { Name = name };
                a.Bytes += Marshal.ReadInt64(p, 8); a.Count++;
                long old;
                if (before.Count > 0 && span > 0) a.Cpu += 100.0 * (cpu - (before.TryGetValue(key, out old) ? old : 0)) / span;
            }
            int next = Marshal.ReadInt32(p);
            if (next == 0) break;
            p = IntPtr.Add(p, next);
        }
        before = now; beforeAt = at;
        return sum.Values.ToList();
    }
}

static class Names
{
    static readonly Dictionary<string, string> Nice = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        { "qemu-system-x86_64-headless", "Android emulator" }, { "qemu-system-x86_64", "Android emulator" }, { "vmmemWSL", "Linux" }, { "vmmem", "Linux" }, { "MsMpEng", "Windows Defender" },
        { "Memory Compression", "Compressed memory" }, { "svchost", "Windows services" }, { "t3", "T3 Code" }, { "claude", "Claude" },
        { "node", "Node.js" }, { "java", "Java" }, { "explorer", "Windows desktop" }, { "dwm", "Windows display" }, { "msedgewebview2", "Web views" },
        { "msedge", "Edge" }, { "chrome", "Chrome" }, { "firefox", "Firefox" }, { "powershell", "PowerShell" }, { "Code", "VS Code" }, { "WorkMode", "This screen" }, { "Secure System", "Windows security core" },
        { "WindowsTerminal", "Terminal" }, { "System", "Windows core" }, { "NVDisplay.Container", "NVIDIA driver" }, { "WmiPrvSE", "Windows management" },
    };
    public static string Of(string n) { string v; return Nice.TryGetValue(n, out v) ? v : n; }
}

// ---------------------------------------------------------------- T3 Code (read only)

static class T3Data
{
    const string Dll = "winsqlite3.dll";
    [DllImport(Dll)] static extern int sqlite3_open_v2(byte[] name, out IntPtr db, int flags, IntPtr vfs);
    [DllImport(Dll)] static extern int sqlite3_busy_timeout(IntPtr db, int ms);
    [DllImport(Dll)] static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int len, out IntPtr st, IntPtr tail);
    [DllImport(Dll)] static extern int sqlite3_step(IntPtr st);
    [DllImport(Dll)] static extern IntPtr sqlite3_column_text(IntPtr st, int i);
    [DllImport(Dll)] static extern int sqlite3_finalize(IntPtr st);
    [DllImport(Dll)] static extern int sqlite3_close(IntPtr db);

    static byte[] Z(string s) { return Encoding.UTF8.GetBytes(s + "\0"); }
    static string Text(IntPtr st, int i)
    {
        IntPtr p = sqlite3_column_text(st, i); if (p == IntPtr.Zero) return "";
        int n = 0; while (n < 4096 && Marshal.ReadByte(p, n) != 0) n++;
        var b = new byte[n]; Marshal.Copy(p, b, 0, n); return Encoding.UTF8.GetString(b);
    }
    static bool Query(IntPtr db, string sql, Action<IntPtr> row)
    {
        IntPtr st;
        if (sqlite3_prepare_v2(db, Z(sql), -1, out st, IntPtr.Zero) != 0) return false;
        int rc; while ((rc = sqlite3_step(st)) == 100) row(st);
        sqlite3_finalize(st); return rc == 101;
    }

    // Where the code is: the folder of every project, and the one for worktrees.
    public static List<string> Folders()
    {
        var l = new List<string> { Path.Combine(Path.GetDirectoryName(Config.T3Data.TrimEnd('\\')), "worktrees") }; IntPtr db;
        if (sqlite3_open_v2(Z(Config.T3Data + "statev2.sqlite"), out db, 1, IntPtr.Zero) == 0)
        {
            sqlite3_busy_timeout(db, 2000);
            if (!Query(db, "SELECT workspace_root FROM projection_projects WHERE deleted_at IS NULL ORDER BY workspace_root", st => l.Add(Text(st, 0)))) Note.Write("the projects of T3 Code could not be read");
        }
        if (db != IntPtr.Zero) sqlite3_close(db);
        return l.Where(x => !x.Contains(";")).ToList();
    }

    // T3 Code's name for this PC. It is part of the address of every chat. Empty when it is not known.
    public static string Environment_()
    {
        try { string id = File.ReadAllText(Config.T3Data + "environment-id").Trim(); return Regex.IsMatch(id, @"^[\w-]+\z") ? id : ""; } catch (IOException) { return ""; } catch (UnauthorizedAccessException) { return ""; }
    }

    // Opens, reads and closes each time, so T3's own database upkeep is never held up.
    public static void Read(Snap s)
    {
        s.T3Up = Ports.Open(Config.T3Port); s.ChatsKnown = false; s.Chats = new List<Chat>(); s.Helpers = 0; // never show old chats
        if (!s.T3Up) return; // after a hard stop the database can still say "running"
        try { string j = File.ReadAllText(Config.T3Data + "server-runtime.json"); s.Tunnel = j.Contains("\"connectTunnel\":{") && j.Contains("\"unreachable\":false"); } catch (Exception) { }
        IntPtr db;
        if (sqlite3_open_v2(Z(Config.T3Data + "statev2.sqlite"), out db, 1, IntPtr.Zero) == 0)
        {
            sqlite3_busy_timeout(db, 300);
            var list = new List<Chat>(); int helpers = 0;
            bool ok = Query(db, @"SELECT t.title, coalesce(p.title,''), r.status, r.requested_at,
                  (SELECT count(*) FROM orchestration_v2_projection_runtime_requests q WHERE q.thread_id=r.thread_id AND q.resolved_at IS NULL), t.thread_id
                FROM orchestration_v2_projection_runs r JOIN orchestration_v2_projection_threads t ON t.thread_id=r.thread_id
                LEFT JOIN projection_projects p ON p.project_id=t.project_id
                WHERE r.status IN ('queued','preparing','starting','running','waiting') AND t.deleted_at IS NULL ORDER BY r.requested_at", st =>
            {
                DateTime at; DateTime.TryParse(Text(st, 3), null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out at);
                list.Add(new Chat { Title = Words.Clean(Text(st, 0)), Project = Words.Clean(Text(st, 1)), State = Text(st, 2), Since = at, NeedsYou = Text(st, 4) != "0", Id = Text(st, 5) });
            });
            ok &= Query(db, "SELECT count(*) FROM orchestration_v2_projection_subagents WHERE status='running'", st => int.TryParse(Text(st, 0), out helpers));
            if (ok) { s.Chats = list; s.Helpers = helpers; s.ChatsKnown = true; }
        }
        if (db != IntPtr.Zero) sqlite3_close(db);
    }
}

// ---------------------------------------------------------------- weekly limits of the AI accounts in T3 Code (read only)

// T3 Code asks every account that is turned on for its limits and keeps the answers in one file per account. So no logins are needed here.
static class Limits
{
    class Seen { public DateTime Written; public Limit Limit; }
    static Dictionary<string, Seen> seen = new Dictionary<string, Seen>();

    public static List<Limit> Read(string dir)
    {
        var now = new Dictionary<string, Seen>(); if (!Directory.Exists(dir)) return new List<Limit>();
        foreach (string f in Directory.GetFiles(dir, "*.json"))
        {
            Seen old; seen.TryGetValue(f, out old); DateTime at = File.GetLastWriteTimeUtc(f);
            if (old != null && old.Written == at) { now[f] = old; continue; }
            // A file that is just being written is read again the next time.
            try { now[f] = new Seen { Written = at, Limit = Parse(Text(f)) }; } catch (Exception) { if (old != null) now[f] = old; }
        }
        seen = now;
        // An account that was removed from T3 Code can leave its file behind.
        return now.Values.Select(x => x.Limit).Where(l => l != null && (DateTime.UtcNow - l.Checked).TotalDays < 7).OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }
    static string Text(string f) { using (var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) { if (s.Length > 5000000) throw new InvalidDataException("too large"); using (var r = new StreamReader(s)) return r.ReadToEnd(); } }

    static object Get(object o, string key) { var d = o as Dictionary<string, object>; object v; return d != null && d.TryGetValue(key, out v) ? v : null; }
    static string Str(object o, string key) { return Get(o, key) as string ?? ""; }
    static DateTime Time(object o, string key)
    {
        DateTime t; DateTime.TryParse(Str(o, key), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out t); return t;
    }
    static double Used(object w) { return Math.Max(0, Math.Min(100, Convert.ToDouble(Get(w, "usedPercent"), System.Globalization.CultureInfo.InvariantCulture))); }

    // Null when the account is turned off or has no weekly or monthly limit.
    public static Limit Parse(string json)
    {
        object o = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(json), u = Get(o, "usageLimits");
        var all = Get(u, "windows") as object[]; if (all == null || !true.Equals(Get(o, "enabled"))) return null;
        var l = all.Where(w => Str(w, "kind") == "weekly" && Get(w, "usedPercent") != null).ToList(); bool monthly = l.Count == 0;
        if (monthly) l = all.Where(w => Str(w, "kind") == "monthly" && Get(w, "usedPercent") != null).ToList(); if (l.Count == 0) return null;
        object main = l.FirstOrDefault(w => Str(w, "label") == (monthly ? "Monthly" : "Weekly")) ?? l[0], more = l.Where(w => w != main).OrderByDescending(Used).FirstOrDefault();
        string name = Str(o, "displayName"); var r = new Limit { Name = Words.Clean(name != "" ? name : Str(o, "driver")), Driver = Str(o, "driver"), Used = Used(main), Resets = Time(main, "resetsAt"), Checked = Time(u, "checkedAt"), Monthly = monthly };
        if (more != null && Used(more) > 0) { r.Extra = Words.Clean(Regex.Replace(Str(more, "label"), " (weekly|monthly)$", "")); r.ExtraUsed = Used(more); }
        return r;
    }
}

static class Ports
{
    public static bool Open(int port)
    {
        return IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(e => e.Port == port);
    }
}

// ---------------------------------------------------------------- emulator, over the adb server that is already running

static class Adb
{
    static byte[] raw = new byte[0]; static int[] last, spare; public static int Same; // Same: how many pictures in a row looked alike
    public static void Forget() { raw = new byte[0]; last = spare = null; Same = 0; } // only from the thread that calls Screen

    static void Ask(Socket s, string x)
    {
        s.Send(Encoding.ASCII.GetBytes(x.Length.ToString("x4") + x));
        var r = new byte[4]; int n = 0;
        while (n < 4) { int k = s.Receive(r, n, 4 - n, SocketFlags.None); if (k == 0) throw new IOException("adb closed the connection"); n += k; }
        if (Encoding.ASCII.GetString(r) != "OKAY") throw new IOException("adb refused");
    }
    // Never starts an adb server: when none is running this fails, and the emulator counts as not ready.
    static int Run(string cmd, ref byte[] b, int most)
    {
        var since = System.Diagnostics.Stopwatch.StartNew();
        using (var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { ReceiveTimeout = 6000, SendTimeout = 3000 })
        {
            s.Connect(IPAddress.Loopback, Config.AdbPort);
            Ask(s, "host:transport:" + Config.AdbDevice); Ask(s, "exec:" + cmd);
            int n = 0;
            while (true)
            {
                if (n == b.Length) Array.Resize(ref b, Math.Max(65536, b.Length * 2)); if (n > most || since.Elapsed.TotalSeconds > 12) throw new IOException("adb does not stop talking");
                int k = s.Receive(b, n, b.Length - n, SocketFlags.None);
                if (k == 0) return n;
                n += k;
            }
        }
    }
    public static string Shell(string cmd) { var b = new byte[4096]; int n = Run(cmd, ref b, 1 << 20); return Encoding.UTF8.GetString(b, 0, n).Trim(); }

    // The screen of the emulator in this size, or null when there is none or when it still looks the same.
    public static System.Drawing.Bitmap Picture(System.Drawing.Size z, bool always)
    {
        if (raw.Length == 0) raw = new byte[4700000];
        int n = Run("screencap", ref raw, 1 << 26); if (n < 16) return null;
        int w = BitConverter.ToInt32(raw, 0), h = BitConverter.ToInt32(raw, 4), fmt = BitConverter.ToInt32(raw, 8);
        if (fmt != 1 || w <= 0 || h <= 0 || w > 4000 || h > 4000 || n < 16 + w * h * 4) return null;
        if (z.Width < 1 || z.Height < 1 || z.Width > w || z.Height > h) z = new System.Drawing.Size(w, h);
        int[] now = Shrink(raw, 16, w, h, z.Width, z.Height, spare); spare = null;
        if (last != null && last.Length == now.Length) { int i = 0; while (i < now.Length && now[i] == last[i]) i++; if (i == now.Length) { Same++; if (!always) { spare = now; return null; } } else Same = 0; }
        spare = last; last = now; // two buffers take turns, so nothing is thrown away every few seconds
        var bmp = new System.Drawing.Bitmap(z.Width, z.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        var d = bmp.LockBits(new System.Drawing.Rectangle(0, 0, z.Width, z.Height), System.Drawing.Imaging.ImageLockMode.WriteOnly, bmp.PixelFormat);
        for (int y = 0; y < z.Height; y++) Marshal.Copy(now, y * z.Width, IntPtr.Add(d.Scan0, y * d.Stride), z.Width);
        bmp.UnlockBits(d); return bmp;
    }
    // Every pixel becomes the average of what it covers, in one pass. b holds red, green, blue and alpha. The new size is never larger.
    public static int[] Shrink(byte[] b, int at, int w, int h, int tw, int th, int[] r = null)
    {
        int[] to = new int[w], part = new int[w], over = new int[w]; for (int x = 0; x < w; x++) Share(x, w, tw, out to[x], out part[x], out over[x]);
        int[] row = new int[tw * 3 + 3], sum = new int[tw * 3]; if (r == null || r.Length != tw * th) r = new int[tw * th];
        for (int y = 0, p = at; y < h; y++)
        {
            Array.Clear(row, 0, row.Length);
            for (int x = 0; x < w; x++, p += 4)
            {
                int o = to[x] * 3, a = part[x], red = b[p], green = b[p + 1], blue = b[p + 2]; row[o] += red * a; row[o + 1] += green * a; row[o + 2] += blue * a;
                a = over[x]; if (a > 0) { row[o + 3] += red * a; row[o + 4] += green * a; row[o + 5] += blue * a; }
            }
            int line, here, next; Share(y, h, th, out line, out here, out next); for (int i = 0; i < sum.Length; i++) sum[i] += row[i] * here;
            if ((long)(y + 1) * th * 256 / h < (line + 1) * 256L) continue; // this line still gets more
            for (int i = 0, q = line * tw; i < sum.Length; i += 3, q++) { r[q] = 255 << 24 | (sum[i] + 32768 >> 16) << 16 | (sum[i + 1] + 32768 >> 16) << 8 | sum[i + 2] + 32768 >> 16; }
            for (int i = 0; i < sum.Length; i++) sum[i] = row[i] * next;
        }
        return r;
    }
    // Which new pixel this one belongs to, and how much of it goes there and to the one after. All shares of a new pixel add up to 256.
    static void Share(int i, int n, int m, out int to, out int part, out int over)
    {
        int from = (int)((long)i * m * 256 / n), end = (int)((long)(i + 1) * m * 256 / n); to = from / 256; int edge = (to + 1) * 256; part = Math.Min(end, edge) - from; over = Math.Max(0, end - edge);
    }

    public static string AppName(string focus)
    {
        Match m = Regex.Match(focus, @"u\d+ ([\w.]+)/");
        if (!m.Success) return "";
        string p = m.Groups[1].Value;
        return p.EndsWith("nexuslauncher") ? "Home screen" : p;
    }
}

static class EmulatorSwitch
{
    public static bool IsEmulator(string process) { return process.StartsWith("qemu-system-", StringComparison.OrdinalIgnoreCase); }
    static bool Ours(Proc p)
    {
        if (Config.EmulatorRoot == "") return false; // every path starts with an empty one
        if (p.Path.StartsWith(Config.EmulatorRoot, StringComparison.OrdinalIgnoreCase)) return true;
        return p.Name.Equals("powershell.exe", StringComparison.OrdinalIgnoreCase) && p.Cmd.IndexOf("-File", StringComparison.OrdinalIgnoreCase) >= 0
            && p.Cmd.IndexOf(Config.EmulatorRoot + "start-emulator.ps1", StringComparison.OrdinalIgnoreCase) >= 0
            && p.Cmd.IndexOf("-Command", StringComparison.OrdinalIgnoreCase) < 0;
    }
    static void Launch()
    {
        string adb = Path.GetFullPath(Config.EmulatorRoot + @"..\platform-tools\adb.exe");
        if (!Ports.Open(Config.AdbPort) && File.Exists(adb))
            using (var p = Hidden(adb, "-P " + Config.AdbPort + " start-server")) p.WaitForExit(15000);
        using (Hidden(Config.EmulatorExe, "-avd " + Config.Avd)) { }
    }
    static System.Diagnostics.Process Hidden(string file, string args)
    {
        return System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file, args) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(file) });
    }

    // Without the permission from install.ps1, Windows asks for admin rights each time.
    public static void Start()
    {
        if (Config.EmulatorTask == "") { Launch(); return; }
        try { Sched.Run(Config.EmulatorTask); }
        catch (UnauthorizedAccessException)
        {
            using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), "/run /tn \"" + Config.EmulatorTask + "\"") { Verb = "runas", UseShellExecute = true, WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden })) p.WaitForExit(15000);
        }
    }

    // The start script restarts the emulator whenever it ends, so the script goes first. Oldest first does that.
    public static bool Stop()
    {
        if (Config.EmulatorTask != "") try { Sched.Stop(Config.EmulatorTask); } catch (Exception) { } // the processes are ended below in any case
        if (Config.EmulatorTask == "")
        {
            // Android shuts down by itself first, so that no data is lost.
            try { Adb.Shell("reboot -p"); for (int i = 0; i < 40 && Procs.List().Any(p => Ours(p) && IsEmulator(p.Name)); i++) System.Threading.Thread.Sleep(500); }
            catch (Exception e) { Note.Write("Android did not shut down by itself: " + e.Message); }
        }
        for (int i = 0; i < 20; i++)
        {
            var left = Procs.List().Where(Ours).OrderBy(p => p.Created).ToList();
            if (left.Count == 0) return true;
            foreach (var p in left) Procs.Kill(p);
            System.Threading.Thread.Sleep(500);
        }
        return !Procs.List().Any(Ours);
    }
}

// ---------------------------------------------------------------- sound

static class Sound
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class Enumerator { }
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IEnumerator { int NotImpl1(); [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IDevice dev); }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevice { [PreserveSig] int Activate(ref Guid id, int ctx, IntPtr prm, [MarshalAs(UnmanagedType.IUnknown)] out object o); }
    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IVolume
    {
        int a(); int b(); int c(); int d();
        [PreserveSig] int SetMasterVolumeLevelScalar(float v, ref Guid ctx); int e();
        [PreserveSig] int GetMasterVolumeLevelScalar(out float v); int f(); int g(); int h(); int i();
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool m, ref Guid ctx);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool m);
    }
    static T With<T>(Func<IVolume, T> f, T none)
    {
        object en = null, vol = null; IDevice dev = null;
        try
        {
            en = new Enumerator(); if (((IEnumerator)en).GetDefaultAudioEndpoint(0, 1, out dev) != 0) return none;
            Guid id = typeof(IVolume).GUID; if (dev.Activate(ref id, 23, IntPtr.Zero, out vol) != 0) return none;
            return f((IVolume)vol);
        }
        catch (COMException) { return none; }
        finally { if (vol != null) Marshal.ReleaseComObject(vol); if (dev != null) Marshal.ReleaseComObject(dev); if (en != null) Marshal.ReleaseComObject(en); }
    }
    static Guid none = Guid.Empty;
    public static void Read(Snap s) { With(v => { v.GetMasterVolumeLevelScalar(out s.Volume); v.GetMute(out s.Muted); return 0; }, 0); }
    public static void Set(float x) { With(v => { v.SetMasterVolumeLevelScalar(Math.Max(0, Math.Min(1, x)), ref none); v.SetMute(false, ref none); return 0; }, 0); }
    public static void ToggleMute() { With(v => { bool m; v.GetMute(out m); v.SetMute(!m, ref none); return 0; }, 0); }
}
