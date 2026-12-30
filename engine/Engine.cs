using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

// WorkModeEngine.exe on | off | save | full | watch | check
// Turns Gaming mode on (stops the coding tools) and off (starts them again). It runs with admin rights, started by the
// scheduled tasks \WorkMode\On, \Off, \Save, \Full, \Watch and \Check, so its only settings are in engine.ini, in a folder that only admins can change.
static class EngineConfig
{
    // Fields are writable only so that the tests can point them at dummy tasks and folders. Empty means: not on this PC.
    public static string WslTask = "", T3Task = "", EmulatorTask = "", T3Root = "", EmulatorRoot = "", Distro = "", LinuxServices = "";
    public static bool StopLinux;
    public static int WorkPower = 1, BatteryPower = 2, GamingPower = 0; // ASUS power modes: 0 performance, 1 turbo, 2 silent. WorkPower is for plugged in
    public static List<string> DefenderSkip = new List<string>(); // folders that Windows Defender skips in Work mode
    public static bool DefenderPause; public static string AppRoot = ""; // stop scanning new files in Work mode; the folder of WorkMode.exe
    public static string[] ProtectedRoots = Protected(""); // never killed, even when started by something that is being stopped
    public static string DataDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data");
    public static int StopTimeoutSec = 45, ForceWslAfterSec = 10, StartTimeoutSec = 150;
    public static string[] Tasks { get { return new[] { WslTask, T3Task, EmulatorTask }.Where(t => t != "").ToArray(); } }

    static string[] Protected(string workMode)
    {
        string x86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        return new[] { AppDomain.CurrentDomain.BaseDirectory, x86 + @"\Steam\", pf + @"\Epic Games\", x86 + @"\Epic Games\", workMode }.Where(x => x != "").ToArray();
    }

    public static void Load()
    {
        string file = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "engine.ini");
        if (!File.Exists(file)) throw new FileNotFoundException("engine.ini is missing. Run gaming-mode.ps1 again.");
        var d = Ini.Read(file, new[] { "keep", "t3_task", "t3_folder", "stop_linux", "linux_distro", "linux_task", "linux_services", "emulator_task", "emulator_folder", "work_power", "battery_power", "gaming_power", "defender_skip", "defender_pause" });
        Func<string, string> get = k => { string v; return d.TryGetValue(k, out v) ? v : ""; };
        string keep = get("keep"); // Work mode itself: it must live on to show the icon
        AppRoot = keep == "" ? "" : keep.TrimEnd('\\') + "\\"; ProtectedRoots = Protected(AppRoot);
        T3Task = get("t3_task"); T3Root = T3Task == "" ? "" : Ini.SafeRoot(get("t3_folder"));
        EmulatorTask = get("emulator_task"); EmulatorRoot = Ini.SafeRoot(get("emulator_folder"));
        Distro = get("linux_distro"); LinuxServices = get("linux_services");
        StopLinux = get("stop_linux") == "1" && Regex.IsMatch(Distro, @"^[\w.-]+$") && Regex.IsMatch(LinuxServices, @"^[\w@. -]*$");
        WslTask = StopLinux ? get("linux_task") : "";
        Func<string, int, int> power = (k, none) => { int i = Array.IndexOf(new[] { "performance", "turbo", "silent" }, get(k).ToLowerInvariant()); return i < 0 ? none : i; };
        WorkPower = power("work_power", WorkPower); BatteryPower = power("battery_power", BatteryPower); GamingPower = power("gaming_power", GamingPower);
        DefenderSkip = Ini.SkipFolders(get("defender_skip")); DefenderPause = get("defender_pause") == "1";
    }
}

static class EngineMain
{
    static int Main(string[] args)
    {
        string cmd = args.Length == 1 ? args[0] : "";
        Note.Dir = EngineConfig.DataDir;
        try
        {
            EngineConfig.Load();
            if (cmd == "check")
            {
                Directory.CreateDirectory(EngineConfig.DataDir);
                File.WriteAllText(Path.Combine(EngineConfig.DataDir, "check.txt"), Ops.Check());
                return 0;
            }
            if (cmd != "on" && cmd != "off" && cmd != "save" && cmd != "full" && cmd != "watch") return 2;
            if (!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator)) return 5;
            return cmd == "on" ? Ops.On() : cmd == "off" ? Ops.Off() : cmd == "save" ? Saver.Save() : cmd == "watch" ? Saver.Watch() : Saver.Full();
        }
        catch (Exception e)
        {
            Note.Write("FAILED " + cmd + ": " + e);
            if (cmd != "on" && cmd != "off") return 1;
            try
            {
                // After a crash the tray must offer "off", so the tasks can always be restored.
                State s = State.Load(EngineConfig.DataDir);
                if (s.Busy && s.Pid == Process.GetCurrentProcess().Id)
                {
                    s.Phase = State.On; s.Ok = false; s.Message = "Something went wrong: " + e.Message;
                    s.Save(EngineConfig.DataDir);
                }
            }
            catch (Exception) { }
            return 1;
        }
    }
}

// ---------------------------------------------------------------- what is stopped

// Picks the processes to stop: those that match by path or command line, plus everything they started.
// It remembers processes it saw before, so children are still found after their parent has been killed.
class Tracker
{
    readonly Dictionary<int, List<Proc>> known = new Dictionary<int, List<Proc>>();

    static bool Under(string path, string root) { return root != "" && path.StartsWith(root, StringComparison.OrdinalIgnoreCase); }
    static bool Has(string text, string part) { return text.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0; }
    static bool Is(Proc p, string name) { return p.Name.Equals(name, StringComparison.OrdinalIgnoreCase); }

    public static bool IsProtected(Proc p)
    {
        return p.Pid <= 4 || Is(p, "explorer.exe") || EngineConfig.ProtectedRoots.Any(r => Under(p.Path, r));
    }

    // An empty setting means that this tool is not here. It must match nothing: every path starts with an empty one.
    public static bool IsRoot(Proc p)
    {
        string t3 = EngineConfig.T3Root, emu = EngineConfig.EmulatorRoot;
        if (t3 != "" && (Under(p.Path, t3 + @"runtime\") || Under(p.Path, t3 + @"tools\"))) return true;
        if (t3 != "" && Is(p, "conhost.exe") && Has(p.Cmd, t3 + @"runtime\") && Has(p.Cmd, "__service-launcher")) return true;
        if (Under(p.Path, emu)) return true;
        if (emu != "" && (Is(p, "powershell.exe") || Is(p, "pwsh.exe")) && Has(p.Cmd, "-File") && Has(p.Cmd, emu + "start-emulator.ps1")
            && !Has(p.Cmd, "-Command")) return true;
        return EngineConfig.StopLinux && Is(p, "wsl.exe") && Has(p.Cmd, "-d " + EngineConfig.Distro + " ") && Has(p.Cmd, "sleep infinity");
    }

    // Result is oldest first, so a parent that restarts its child is stopped before the child.
    public List<Proc> Select(List<Proc> all)
    {
        var live = new Dictionary<int, Proc>();
        foreach (var p in all) live[p.Pid] = p;
        var hit = new Dictionary<int, Proc>();
        bool more = true;
        while (more)
        {
            more = false;
            foreach (var p in all)
            {
                if (hit.ContainsKey(p.Pid) || IsProtected(p)) continue;
                if (!IsRoot(p) && !StartedByKnown(p, live)) continue;
                hit[p.Pid] = p;
                List<Proc> l;
                if (!known.TryGetValue(p.Pid, out l)) known[p.Pid] = l = new List<Proc>();
                if (!l.Any(k => k.Created == p.Created)) l.Add(p);
                more = true;
            }
        }
        return hit.Values.OrderBy(p => p.Created).ToList();
    }

    bool StartedByKnown(Proc p, Dictionary<int, Proc> live)
    {
        List<Proc> l;
        if (p.Parent == 0 || !known.TryGetValue(p.Parent, out l)) return false;
        Proc now;
        live.TryGetValue(p.Parent, out now);
        // If the parent's pid was reused by another program before p started, p belongs to that program.
        return l.Any(k => k.Created <= p.Created &&
            (now == null || now.Created == k.Created || now.Created > p.Created));
    }
}

// ---------------------------------------------------------------- WSL and T3 checks

static class Wsl
{
    // Returns the exit code, or -1 on timeout.
    static int Exec(string args, int timeoutMs, out string output)
    {
        var i = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "wsl.exe"), args)
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardInput = true, StandardOutputEncoding = Encoding.UTF8 };
        i.EnvironmentVariables["WSL_UTF8"] = "1";
        var sb = new StringBuilder();
        using (var p = new Process { StartInfo = i })
        {
            p.OutputDataReceived += (o, e) => { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
            p.Start();
            p.BeginOutputReadLine();
            p.StandardInput.Close();
            bool done = p.WaitForExit(timeoutMs);
            if (!done) try { p.Kill(); } catch (Exception) { }
            Thread.Sleep(50);
            lock (sb) output = sb.ToString().Trim();
            return done ? p.ExitCode : -1;
        }
    }

    public static Action<bool> Shutdown = force =>
    {
        if (!EngineConfig.StopLinux) return;
        string o;
        int rc = Exec(force ? "--shutdown --force" : "--shutdown", 20000, out o);
        Note.Write("wsl --shutdown" + (force ? " --force" : "") + " -> " + (rc == -1 ? "timeout" : "exit " + rc) + " " + o);
    };

    public static Func<List<Proc>, bool> VmRunning = all => EngineConfig.StopLinux && all.Any(p => p.Name.StartsWith("vmmemWSL", StringComparison.OrdinalIgnoreCase));

    public static Func<bool> Healthy = () =>
    {
        // The task must be running first: the command below would otherwise start WSL by itself and hide a problem.
        if (!Sched.Running(EngineConfig.WslTask)) return false;
        string o;
        return Exec("-d " + EngineConfig.Distro + " -u root -- " + (EngineConfig.LinuxServices == "" ? "true" : "systemctl is-active " + EngineConfig.LinuxServices), 20000, out o) == 0;
    };

    public static string RunningDistros()
    {
        string o;
        Exec("--list --running --quiet", 10000, out o);
        return o.Replace("\r", "").Replace("\n", ", ");
    }
}

static class T3
{
    [DllImport("iphlpapi.dll")]
    static extern int GetExtendedTcpTable(IntPtr table, ref int size, bool order, int family, int tableClass, int reserved);

    static bool Listens(int pid)
    {
        int size = 0;
        GetExtendedTcpTable(IntPtr.Zero, ref size, false, 2, 3, 0); // IPv4, listeners with owner pid
        size += 4096;
        IntPtr buf = Marshal.AllocHGlobal(size);
        try
        {
            if (GetExtendedTcpTable(buf, ref size, false, 2, 3, 0) != 0) return false;
            int n = Marshal.ReadInt32(buf);
            for (int i = 0; i < n; i++) if (Marshal.ReadInt32(buf, 4 + i * 24 + 20) == pid) return true;
            return false;
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    // The T3 server process exists and accepts connections.
    public static Func<bool> Healthy = () => Procs.List().Any(p => p.Name.Equals("t3.exe", StringComparison.OrdinalIgnoreCase)
        && p.Path.StartsWith(EngineConfig.T3Root + @"runtime\", StringComparison.OrdinalIgnoreCase)
        && p.Cmd.TrimEnd().EndsWith(" serve", StringComparison.OrdinalIgnoreCase) && Listens(p.Pid));
}

// ---------------------------------------------------------------- the switch

static class Ops
{
    public static string MutexName = @"Global\WorkModeEngine";

    public static T Locked<T>(int waitSec, Func<T> body)
    {
        using (var m = new Mutex(false, MutexName))
        {
            bool got;
            try { got = m.WaitOne(waitSec * 1000); } catch (AbandonedMutexException) { got = true; }
            if (!got) throw new TimeoutException("another switch run is still busy");
            try { return body(); } finally { m.ReleaseMutex(); }
        }
    }

    static string Short(string task) { return task == EngineConfig.WslTask ? "Linux" : task == EngineConfig.T3Task ? "T3 Code" : task == EngineConfig.EmulatorTask ? "Android emulator" : task; }

    public static int On()
    {
        return Locked(90, () =>
        {
            var watch = Stopwatch.StartNew();
            var problems = new List<string>();
            State s = State.Load(EngineConfig.DataDir);
            Note.Write("=== ON (was " + s.Phase + ")");
            if (s.Phase == State.Off || s.Since == "") s.Since = DateTime.Now.ToString("s");
            s.Phase = State.TurningOn;
            s.OpId = Guid.NewGuid().ToString("N"); // also tells a still-checking OFF run to give up
            s.Pid = Process.GetCurrentProcess().Id;
            s.Ok = true;
            s.Message = "Stopping everything...";
            s.Save(EngineConfig.DataDir);

            foreach (string t in EngineConfig.Tasks)
            {
                try
                {
                    if (!Sched.Exists(t)) { Note.Write("task not found, skipped: " + t); continue; }
                    if (!Sched.Enabled(t)) { Note.Write("already disabled: " + t); continue; }
                    // Write it down before doing it, so a crash in between can still be undone.
                    if (!s.Disabled.Contains(t)) { s.Disabled.Add(t); s.Save(EngineConfig.DataDir); }
                    Sched.SetEnabled(t, false);
                    Note.Write("disabled " + t);
                }
                catch (Exception e) { Note.Write("disable failed " + t + ": " + e); problems.Add("Could not disable " + Short(t) + ": " + e.Message); }
            }

            // Look at the process trees before ending the tasks; afterwards the links between them are gone.
            var tracker = new Tracker();
            tracker.Select(Procs.List());
            foreach (string t in EngineConfig.Tasks)
                try { Sched.Stop(t); } catch (Exception e) { Note.Write("end failed " + t + ": " + e.Message); }
            Note.Write("tasks ended after " + watch.ElapsedMilliseconds + " ms");

            var shutdown = StartShutdown(false);
            bool forced = false;
            int clean = 0;
            List<string> left;
            while (true)
            {
                var all = Procs.List();
                var targets = tracker.Select(all);
                foreach (var p in targets) Procs.Kill(p);
                left = targets.Select(p => p.ToString()).ToList();
                if (Wsl.VmRunning(all)) left.Add("WSL virtual machine");
                foreach (string t in EngineConfig.Tasks) if (Sched.Running(t)) { left.Add("task " + t); Sched.Stop(t); }
                // Two clean looks in a row, so something that is just restarting is noticed.
                clean = left.Count == 0 ? clean + 1 : 0;
                if (clean >= 2 && !shutdown.IsAlive) break;
                if (watch.Elapsed.TotalSeconds > EngineConfig.StopTimeoutSec) break;
                if (!forced && Wsl.VmRunning(all) && watch.Elapsed.TotalSeconds > EngineConfig.ForceWslAfterSec) { forced = true; shutdown = StartShutdown(true); }
                else if (!shutdown.IsAlive && Wsl.VmRunning(all) && !forced) shutdown = StartShutdown(false);
                Thread.Sleep(left.Count == 0 ? 700 : 200);
            }
            problems.AddRange(left.Select(x => "Still running: " + x));
            problems.AddRange(Saver.Restore(true));

            s.Phase = State.On;
            s.Ok = problems.Count == 0;
            s.Message = s.Ok ? "Ready to play" : string.Join("\n", problems.Take(6));
            s.Save(EngineConfig.DataDir);
            Note.Write("=== ON done in " + watch.ElapsedMilliseconds + " ms: " + s.Message.Replace("\n", " | "));
            return s.Ok ? 0 : 1;
        });
    }

    static Thread StartShutdown(bool force)
    {
        var t = new Thread(() => { try { Wsl.Shutdown(force); } catch (Exception e) { Note.Write("wsl shutdown failed: " + e.Message); } });
        t.IsBackground = true;
        t.Start();
        return t;
    }

    public static int Off()
    {
        string op = Guid.NewGuid().ToString("N");
        var problems = new List<string>();
        List<string> mine = null;
        int early = Locked(90, () =>
        {
            State s = State.Load(EngineConfig.DataDir);
            Note.Write("=== OFF (was " + s.Phase + ", disabled by gaming mode: " + string.Join(";", s.Disabled) + ")");
            if (s.Phase == State.Off && s.Disabled.Count == 0)
            {
                var d = EngineConfig.Tasks.Where(t => Sched.Exists(t) && !Sched.Enabled(t)).Select(Short).ToList();
                Note.Write("already off" + (d.Count > 0 ? "; disabled, but not by gaming mode: " + string.Join(", ", d) : ""));
                return 0;
            }
            s.Phase = State.TurningOff;
            s.OpId = op;
            s.Pid = Process.GetCurrentProcess().Id;
            s.Message = "Starting your work tools...";
            s.Ok = true;
            s.Save(EngineConfig.DataDir);
            mine = s.Disabled.ToList();

            bool failed = false;
            foreach (string t in mine)
            {
                // Only ever touch the known tasks, whatever the state file says.
                if (!EngineConfig.Tasks.Contains(t)) { Note.Write("ignored unknown task " + t); continue; }
                try
                {
                    if (!Sched.Exists(t)) { problems.Add(Short(t) + ": its scheduled task no longer exists"); Note.Write("missing " + t); continue; }
                    Sched.SetEnabled(t, true);
                    Note.Write("enabled " + t);
                }
                catch (Exception e) { failed = true; Note.Write("enable failed " + t + ": " + e); problems.Add("Could not enable " + Short(t) + ": " + e.Message); }
            }
            foreach (string t in new[] { EngineConfig.WslTask, EngineConfig.T3Task })
            {
                if (!mine.Contains(t) || !Sched.Enabled(t)) continue;
                try { if (!Sched.Running(t)) Sched.Run(t); Note.Write("started " + t); }
                catch (Exception e) { Note.Write("start failed " + t + ": " + e.Message); } // its 1-minute trigger will try again
            }
            if (!failed) return -1;
            // Stay "on" and keep the list, so the next click tries again.
            s.Phase = State.On; s.Ok = false; s.Message = string.Join("\n", problems); s.Save(EngineConfig.DataDir);
            Note.Write("=== OFF failed: " + string.Join(" | ", problems));
            return 1;
        });
        if (early >= 0) return early;

        // Checking takes a while and is done without the lock, so gaming mode can be switched on again at any moment.
        var watch = Stopwatch.StartNew();
        bool wsl = !mine.Contains(EngineConfig.WslTask) || !Sched.Exists(EngineConfig.WslTask);
        bool t3 = !mine.Contains(EngineConfig.T3Task) || !Sched.Exists(EngineConfig.T3Task);
        while (true)
        {
            if (State.Load(EngineConfig.DataDir).OpId != op) { Note.Write("OFF check given up: switched again"); return 0; }
            if (!t3 && T3.Healthy()) { t3 = true; Note.Write("T3 is up after " + watch.ElapsedMilliseconds + " ms"); }
            if (!wsl && Wsl.Healthy()) { wsl = true; Note.Write("WSL is up after " + watch.ElapsedMilliseconds + " ms"); }
            if ((wsl && t3) || watch.Elapsed.TotalSeconds > EngineConfig.StartTimeoutSec) break;
            Thread.Sleep(1000);
        }
        if (!wsl) problems.Add("Linux did not come up");
        if (!t3) problems.Add("T3 Code did not come up");

        return Locked(90, () =>
        {
            State s = State.Load(EngineConfig.DataDir);
            if (s.OpId != op) { Note.Write("OFF result dropped: switched again"); return 0; }
            s.Phase = State.Off;
            s.Disabled.Clear();
            s.Since = "";
            s.Ok = problems.Count == 0;
            s.Message = s.Ok ? "Your work tools are running again" : string.Join("\n", problems);
            s.Save(EngineConfig.DataDir);
            Note.Write("=== OFF done: " + s.Message.Replace("\n", " | "));
            return s.Ok ? 0 : 1;
        });
    }

    // Prints what ON and OFF would do. Changes nothing.
    public static string Check()
    {
        var b = new StringBuilder();
        State s = State.Load(EngineConfig.DataDir);
        b.AppendLine("DRY RUN " + DateTime.Now.ToString("s") + " - nothing was changed. Gaming mode is: " + s.Phase);
        b.AppendLine("\r\nON would disable and end these tasks:");
        foreach (string t in EngineConfig.Tasks)
            b.AppendLine("  " + t + "  " + (!Sched.Exists(t) ? "NOT FOUND" : (Sched.Enabled(t) ? "enabled" : "already disabled") + (Sched.Running(t) ? ", running" : ", not running")));
        var all = Procs.List();
        var hit = new Tracker().Select(all);
        b.AppendLine("\r\nON would kill these " + hit.Count + " processes:");
        foreach (var p in hit) b.AppendLine("  " + p + (Tracker.IsRoot(p) ? "" : "   [child of " + p.Parent + "]"));
        if (EngineConfig.StopLinux) b.AppendLine("\r\nON would run wsl --shutdown. Virtual machine running: " + Wsl.VmRunning(all) + ". Running distros: " + Wsl.RunningDistros());
        b.AppendLine("\r\nProcesses with similar names that would be left alone:");
        foreach (var p in all.Where(p => !hit.Contains(p) && System.Text.RegularExpressions.Regex.IsMatch(p.Name, @"^(adb|scrcpy|t3.*|emulator|qemu.*|wsl|claude|node|codex)\.exe$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)))
            b.AppendLine("  " + p);
        b.AppendLine("\r\nOFF would enable the tasks that ON disabled" + (s.Disabled.Count > 0 ? " (" + string.Join(", ", s.Disabled) + ")" : "") + " and start: " + string.Join(", ", new[] { EngineConfig.WslTask, EngineConfig.T3Task }.Where(t => t != "")) + ".");
        b.AppendLine("Health checks used by OFF, right now: Linux " + (EngineConfig.WslTask == "" ? "not checked" : Wsl.Healthy() ? "up" : "NOT up") + ", T3 Code " + (EngineConfig.T3Task == "" ? "not checked" : T3.Healthy() ? "up" : "NOT up"));
        b.AppendLine(Saver.Check());
        return b.ToString();
    }
}
