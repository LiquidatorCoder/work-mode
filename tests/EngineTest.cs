using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

// Unit tests, plus a real ON/OFF run against dummy tasks and dummy processes. Needs no admin rights.
// It never touches the real tasks, T3, the emulator or WSL.
static class EngineTest
{
    static int failed, passed;
    static void Check(string name, bool ok) { if (ok) passed++; else failed++; Console.WriteLine((ok ? "ok    " : "FAIL  ") + name); }

    static readonly DateTime T0 = new DateTime(2026, 1, 1);
    static Proc P(int pid, int parent, int t, string path, string cmd = "")
    { return new Proc { Pid = pid, Parent = parent, Created = T0.AddSeconds(t), Path = path, Name = Path.GetFileName(path), Cmd = cmd }; }
    static string Pids(IEnumerable<Proc> l) { return string.Join(",", l.Select(p => p.Pid)); }

    static int Main(string[] args)
    {
        DateTime began = DateTime.Now; string dir = Path.Combine(Path.GetTempPath(), "wmtest-" + Process.GetCurrentProcess().Id);
        Directory.CreateDirectory(dir);
        EngineConfig.DataDir = Path.Combine(dir, "data"); Note.Dir = EngineConfig.DataDir; Directory.CreateDirectory(Note.Dir);
        try { Matching(); StateFile(); GameFolders(); AutoOffRules(); Power(); Integration(dir); }
        finally
        {
            foreach (string t in new[] { "WMTest-wsl", "WMTest-t3", "WMTest-emu" }) Schtasks("/delete /f /tn \\" + t);
            // Ending the stand-in for Linux ends only conhost, not the ping it started.
            foreach (var p in Procs.List().Where(p => p.Path.StartsWith(dir, StringComparison.OrdinalIgnoreCase) || p.Created >= began && p.Name.Equals("ping.exe", StringComparison.OrdinalIgnoreCase) && p.Cmd.EndsWith("-n 9999 127.0.0.1"))) Procs.Kill(p);
            Console.WriteLine("--- engine log of the dummy run\r\n" + (File.Exists(Path.Combine(Note.Dir, "log.txt")) ? File.ReadAllText(Path.Combine(Note.Dir, "log.txt")) : "(none)"));
            Thread.Sleep(500);
            try { Directory.Delete(dir, true); } catch (Exception e) { Console.WriteLine("cleanup: " + e.Message); }
        }
        Console.WriteLine(passed + " passed, " + failed + " failed");
        return failed == 0 ? 0 : 1;
    }

    static void Matching()
    {
        const string t3 = @"C:\Users\me\.t3\runtime\versions\9.9.9\t3.exe", emu = @"C:\Users\me\android-emulator\";
        var all = new List<Proc>
        {
            P(10, 1, 0, @"C:\WINDOWS\System32\conhost.exe", "conhost.exe --headless \"" + t3 + "\" \"__service-launcher\""),
            P(11, 10, 1, t3, t3 + " __service-launcher"), P(12, 11, 2, t3, t3 + " serve"),
            P(13, 12, 3, @"C:\Users\me\.local\bin\claude.exe"), P(14, 13, 4, @"C:\Windows\System32\cmd.exe"),
            P(20, 1, 0, @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe", "powershell.exe -File " + emu + "start-emulator.ps1"),
            P(21, 20, 1, emu + @"sdk\emulator\emulator.exe"), P(22, 999, 2, emu + @"sdk\platform-tools\adb.exe"),
            P(30, 1, 0, @"C:\WINDOWS\System32\wsl.exe", "wsl.exe -d Ubuntu-24.04 -u root -- sleep infinity"),
            // must be left alone:
            P(50, 1, 0, @"C:\tools\scrcpy\adb.exe"), P(51, 1, 0, @"C:\tools\scrcpy\scrcpy.exe"),
            P(52, 1, 0, @"C:\Users\me\AppData\Local\Programs\t3code\t3.exe", "t3.exe serve"),
            P(53, 1, 0, @"C:\WINDOWS\System32\wsl.exe", "wsl.exe -d Ubuntu-22.04"),
            P(54, 1, 0, @"C:\Users\me\.local\bin\claude.exe"),
            P(55, 12, 5, @"C:\Program Files (x86)\Steam\steam.exe"), P(56, 55, 6, @"C:\Games\x.exe"),
            P(57, 12, 5, @"C:\Program Files\WorkMode\WorkModeEngine.exe"),
            P(58, 1, 0, @"C:\Windows\System32\notepad.exe", "notepad " + emu + "start-emulator.ps1"),
            P(59, 12, 1, @"C:\old\started-before-pid-12.exe"),
            P(60, 12, 5, @"C:\Users\me\AppData\Local\WorkMode\WorkMode.exe"), P(61, 60, 6, @"C:\Users\me\AppData\Local\WorkMode\WorkMode.exe", "WorkMode.exe --guard 60"),
        };
        Check("without settings nothing is stopped", !all.Any(Tracker.IsRoot));
        EngineConfig.T3Root = @"C:\Users\me\.t3\"; EngineConfig.EmulatorRoot = emu; EngineConfig.Distro = "Ubuntu-24.04"; EngineConfig.StopLinux = true;
        EngineConfig.ProtectedRoots = new[] { @"C:\Program Files\WorkMode\", @"C:\Users\me\AppData\Local\WorkMode\", @"C:\Program Files (x86)\Steam\" };
        var tr = new Tracker();
        var hit = tr.Select(all);
        Check("kills exactly the remote work", Pids(hit.OrderBy(p => p.Pid)) == "10,11,12,13,14,20,21,22,30");
        Check("stops the restart loop before the emulator", hit.FindIndex(p => p.Pid == 20) < hit.FindIndex(p => p.Pid == 21));
        Check("still finds a child after its parents are gone", Pids(tr.Select(new List<Proc> { P(14, 13, 4, @"C:\Windows\System32\cmd.exe") })) == "14");
        Check("a new child of a dead parent is found", Pids(tr.Select(new List<Proc> { P(70, 14, 9, @"C:\x.exe") })) == "70");
        Check("a reused parent pid does not count", Pids(tr.Select(new List<Proc> { P(13, 1, 100, @"C:\other.exe"), P(71, 13, 101, @"C:\y.exe") })) == "");
    }

    static void StateFile()
    {
        var s = new State { Phase = State.On, OpId = "a", Since = "x", Ok = false, Message = "one\ntwo=2" };
        s.Disabled.Add(@"\t1"); s.Disabled.Add(@"\t2");
        s.Save(EngineConfig.DataDir);
        var r = State.Load(EngineConfig.DataDir);
        Check("state round trip", r.Phase == State.On && r.Disabled.Count == 2 && !r.Ok && r.Message == "one\ntwo=2");
        s.OpId = "b"; s.Save(EngineConfig.DataDir);
        File.WriteAllText(State.PathOf(EngineConfig.DataDir), "phase=off\r\n"); // cut off while writing
        Check("a cut-off state file falls back to the backup", State.Load(EngineConfig.DataDir).Disabled.Count == 2);
        File.Delete(State.PathOf(EngineConfig.DataDir) + ".bak");
        bool threw = false;
        try { State.Load(EngineConfig.DataDir); } catch (IOException) { threw = true; }
        Check("an unreadable state is an error, not 'off'", threw);
        File.Delete(State.PathOf(EngineConfig.DataDir));
        Check("no state file means off", State.Load(EngineConfig.DataDir).Phase == State.Off);
    }

    static void GameFolders()
    {
        var r = Games.Roots(null);
        const string steam = @"C:\Program Files (x86)\Steam\steamapps\common\";
        Check("Steam game", Games.GameOf(steam + @"Titanfall2\Titanfall2.exe", r) == "Titanfall2");
        Check("Steam game, deep folder and other case", Games.GameOf(steam.ToUpper() + @"Counter-Strike Global Offensive\game\bin\win64\cs2.exe", r) == "Counter-Strike Global Offensive");
        Check("Epic game", Games.GameOf(@"C:\Program Files\Epic Games\GTAVEnhanced\GTA5_Enhanced.exe", r) == "GTAVEnhanced");
        Check("ScreenPlay is not a game", Games.GameOf(steam + @"ScreenPlay\ScreenPlay.exe", r) == null);
        Check("crash helper is not a game", Games.GameOf(steam + @"Party Animals\UnityCrashHandler64.exe", r) == null);
        Check("Steam itself is not a game", Games.GameOf(@"C:\Program Files (x86)\Steam\steam.exe", r) == null);
        Check("Epic launcher is not a game", Games.GameOf(@"C:\Program Files (x86)\Epic Games\Launcher\Portal\Binaries\Win64\EpicGamesLauncher.exe", r) == null);
        Console.WriteLine("      game running right now: " + (Games.Running(r) ?? "none") + "; folders: " + string.Join(" ", r));
    }

    static void AutoOffRules()
    {
        var a = new AutoOff();
        DateTime t = T0;
        Func<int, bool, bool, bool> run = (min, game, enabled) =>
        { bool fired = false; for (int i = 0; i < min; i++) { t = t.AddMinutes(1); fired |= a.Tick(t, "s1", game, enabled, 30); } return fired; };
        Check("no game seen: never switches off", !run(300, false, true));
        Check("game running: stays on", !run(300, true, true));
        Check("29 minutes after the game: stays on", !run(29, false, true));
        Check("30 minutes after the game: switches off", run(1, false, true));
        run(5, true, true); run(20, false, true);
        Check("a new game restarts the count", !run(1, true, true) && !run(29, false, true));
        t = t.AddHours(8);
        Check("after sleep the count starts again", !run(29, false, true) && run(2, false, true));
        run(5, true, true);
        Check("disabled: stays on", !run(120, false, false));
        Check("enabled again: full wait", !run(29, false, true) && run(1, false, true));
        Check("a new session forgets the old game", !a.Tick(t.AddHours(1), "s2", false, true, 30) && !a.Seen);
    }

    static void Power()
    {
        // Which screens allow the card to be turned off.
        var amd = new List<string> { @"PCI\VEN_1002&DEV_1681\1" }; var both = new List<string> { amd[0], @"PCI\VEN_10DE&DEV_25A2\1" };
        Check("graphics card: can go", Gpu.Blocker(0, 1, amd, false) == "" && Gpu.Blocker(0, -1, amd, false) == "");
        Check("graphics card: stays when it drives a screen", Gpu.Blocker(0, 1, both, false) != "" && Gpu.Blocker(0, 0, amd, false).Contains("Armoury Crate"));
        Check("graphics card: stays when in doubt", Gpu.Blocker(0, 1, null, false) != "" && Gpu.Blocker(0, 1, new List<string>(), false) != "" && Gpu.Blocker(0, 1, new List<string> { "" }, false) != "" && Gpu.Blocker(-1, -1, amd, false) != "");
        Check("graphics card: stays for the emulator", Gpu.Blocker(0, 1, amd, true) != "");

        string plan = "mine", dir = EngineConfig.DataDir, block = ""; bool made = false, back = true, refuse = false, plugged = false; var on = new HashSet<string> { "ArmouryCrateService", "GamingServices", "NVDisplay.ContainerLocalSystem", "Other" };
        var fw = new Dictionary<uint, int> { { Asus.GpuOff, 0 }, { Asus.PowerMode, 1 } }; int nvidiaBeforeCard = 0;
        Hw.Plugged = () => plugged; Hw.Plan = () => plan; Hw.UsePlan = id => { if (id == Hw.WorkPlan && !made) return false; plan = id; return true; }; Hw.MakePlan = from => made = true; Hw.DeletePlan = () => made = false;
        Hw.Get = id => fw[id]; Hw.Set = (id, v) => { if (id == Asus.GpuOff && v == 1 && refuse) return false; fw[id] = v; return true; }; Hw.GpuReady = () => back && fw[Asus.GpuOff] == 0; Hw.GpuBlocker = () => block;
        Hw.Runs = on.Contains; Hw.StartsByItself = n => n != "Other"; Hw.Stop = n => on.Remove(n); Hw.Start = n => { if (n.StartsWith("NV") && fw[Asus.GpuOff] == 1) nvidiaBeforeCard++; on.Add(n); };
        Ops.MutexName = @"Local\WMTestEngine"; Saver.GpuTimeoutSec = 1;
        Func<bool> normal = () => plan == "mine" && !made && on.Count == 4 && fw[Asus.GpuOff] == 0 && fw[Asus.PowerMode] == 1 && !File.Exists(PowerState.PathOf(dir));

        Check("full power with nothing to undo changes nothing", Saver.Restore(true).Count == 0 && normal());
        Saver.Save(); PowerState p = PowerState.Load(dir);
        Check("saving power", plan == Hw.WorkPlan && on.SetEquals(new[] { "Other" }) && fw[Asus.GpuOff] == 1 && fw[Asus.PowerMode] == 2 && p.Mode == PowerState.Work && p.Services.Count == 3 && p.Plan == "mine" && p.Asus == 1 && p.Note == "" && p.SameBoot);
        Saver.Save(); p = PowerState.Load(dir); Check("saving twice keeps what was before", p.Plan == "mine" && p.Asus == 1 && p.Services.Count == 3);
        plugged = true; Saver.Save(); Check("plugged in: the processor gets full power", fw[Asus.PowerMode] == 1 && PowerState.Load(dir).Plugged && fw[Asus.GpuOff] == 1);
        plugged = false; Saver.Save(); Check("on battery: slower again", fw[Asus.PowerMode] == 2 && !PowerState.Load(dir).Plugged && PowerState.Load(dir).Asus == 1);
        Check("Windows power mode", PowerMode.Wanted(PowerState.Work, true) == PowerMode.Wanted(PowerState.Game, false) && PowerMode.Wanted(PowerState.Work, false) != PowerMode.Wanted(PowerState.Work, true));
        Check("full power for a game", Saver.Restore(true).Count == 0 && plan == Hw.Balanced && on.Count == 4 && fw[Asus.GpuOff] == 0 && fw[Asus.PowerMode] == 0 && PowerState.Load(dir).Mode == PowerState.Game && nvidiaBeforeCard == 0);
        Saver.Save(); Check("and back to saving", fw[Asus.GpuOff] == 1 && plan == Hw.WorkPlan && PowerState.Load(dir).Plan == "mine");
        Check("undo everything", Saver.Full() == 0 && normal());

        var skipped = new List<string> { @"C:\own" }; bool stuck = false;
        Hw.Skipped = () => skipped.ToList(); Hw.Skip = (f, add) => { if (stuck) throw new Exception("refused"); if (add) skipped.Add(f); else skipped.Remove(f); };
        Func<string> now = () => string.Join(";", skipped); EngineConfig.DefenderSkip = new List<string> { @"C:\OWN", @"C:\a", @"C:\b" };
        Saver.Save(); Saver.Save(); Check("Defender skips the folders, once", now() == @"C:\own;C:\a;C:\b" && PowerState.Load(dir).Skipped.Count == 2);
        EngineConfig.DefenderSkip.Remove(@"C:\b"); Saver.Save(); Check("a folder taken out of the settings is scanned again", now() == @"C:\own;C:\a");
        Check("a game: the folders stay skipped", Saver.Restore(true).Count == 0 && now() == @"C:\own;C:\a" && PowerState.Load(dir).Skipped.Count == 1);
        Saver.Save(); Check("and after the game", now() == @"C:\own;C:\a" && PowerState.Load(dir).Skipped.Count == 1);
        stuck = true; Check("Defender does not answer: reported and kept", Saver.Restore(false).Count == 1 && PowerState.Load(dir).Skipped.Count == 1); stuck = false;
        Check("quitting: everything is scanned, except the user's own", Saver.Full() == 0 && now() == @"C:\own" && normal());
        EngineConfig.DefenderSkip = new List<string> { @"C:\a" }; Saver.Save(); foreach (string f in new[] { "", ".bak" }) File.WriteAllText(PowerState.PathOf(dir) + f, "garbage");
        Check("a damaged file and a game: still known as ours", Saver.Restore(true).Count == 0 && now() == @"C:\own;C:\a" && PowerState.Load(dir).Skipped.Count == 1);
        foreach (string f in new[] { "", ".bak" }) File.WriteAllText(PowerState.PathOf(dir) + f, "garbage");
        Check("a damaged file: the folders are scanned again", Saver.Full() == 0 && now() == @"C:\own");
        EngineConfig.DefenderSkip = new List<string>(); plan = "mine"; fw[Asus.PowerMode] = 1; made = false; on.IntersectWith(new[] { "ArmouryCrateService", "GamingServices", "NVDisplay.ContainerLocalSystem", "Other" }); PowerState.Delete(dir);

        // Pausing Defender.
        bool scans = true, tamper = false, deaf = false, app = true; int asked = 0; Func<PowerState> st = () => PowerState.Load(dir); Action garbage = () => { foreach (string f in new[] { "", ".bak" }) File.WriteAllText(PowerState.PathOf(dir) + f, "garbage"); };
        Hw.Scans = () => scans; Hw.TamperProtected = () => tamper; Hw.AppRuns = () => app; Hw.Scan = v => { asked++; if (deaf) throw new Exception("refused"); scans = v; };
        Saver.Save(); Check("Defender is not paused by itself", scans && asked == 0 && !st().Paused); Saver.Full();
        EngineConfig.DefenderPause = true; Check("Defender: to do", Saving.PauseWaits(st(), () => false)); Saver.Save(); Check("Defender is paused", !scans && st().Paused && st().PauseNote == "" && !Saving.PauseWaits(st(), () => false));
        Saver.Save(); Check("pausing twice asks once and stays ours", !scans && asked == 1 && st().Paused); Check("the watch leaves it while Work mode runs", Saver.Watch() == 0 && !scans);
        Check("quitting: Defender scans again", Saver.Full() == 0 && scans && normal());
        Saver.Save(); Check("a game: Defender scans again", Saver.Restore(true).Count == 0 && scans && !st().Paused && st().Mode == PowerState.Game); Saver.Save(); Check("and is paused after the game", !scans);
        app = false; Check("Work mode crashed: Defender scans again", Saver.Watch() == 0 && scans && !st().Paused && st().Mode == PowerState.Work); app = true; Check("and is paused again when it runs", Saving.PauseWaits(st(), () => false)); Saver.Save();
        p = st(); p.Boot -= 9999; p.Save(dir); Check("after a restart: Defender scans again", !scans && Saver.Watch() == 0 && scans); Saver.Save();
        app = false; deaf = true; Check("Defender does not come back: reported and kept", Saver.Watch() == 1 && st().Paused && st().PauseNote != "" && Saver.Restore(false).Count == 1 && st().Paused); deaf = false; Check("Defender: the next try works", Saver.Watch() == 0 && scans); app = true; Saver.Save();
        garbage(); app = false; Check("a damaged file and no Work mode: Defender scans again", Saver.Watch() == 0 && scans); app = true; scans = false; Saver.Save(); Check("a damaged file: still known as paused by us", st().Paused); garbage(); Check("a damaged file: quitting turns Defender on", Saver.Full() == 0 && scans); plan = "mine"; fw[Asus.PowerMode] = 1; made = false; on.IntersectWith(new[] { "ArmouryCrateService", "GamingServices", "NVDisplay.ContainerLocalSystem", "Other" });
        Saver.Save(); EngineConfig.DefenderPause = false; Check("taken out of the settings: the watch turns Defender on", Saver.Watch() == 0 && scans); EngineConfig.DefenderPause = true; Saver.Save(); EngineConfig.DefenderPause = false; Saver.Save(); Check("taken out of the settings: saving turns Defender on", scans && !st().Paused); EngineConfig.DefenderPause = true; Saver.Full();
        asked = 0; tamper = true; Saver.Save(); Check("Tamper Protection: not tried, but told", scans && asked == 0 && !st().Paused && st().PauseNote == Defender.Tamper && !Saving.PauseWaits(st(), () => true)); Check("Tamper Protection is off now: to do", Saving.PauseWaits(st(), () => false)); tamper = false; Saver.Full();
        scans = false; Saver.Save(); Check("Defender was already off: not ours", !st().Paused && !Saving.PauseWaits(st(), () => false)); Check("and stays off", Saver.Full() == 0 && !scans); scans = true;
        Hw.Scan = v => { if (!v) throw new Exception("refused"); scans = v; }; Saver.Save(); Check("Windows refuses the pause: told, not repeated", scans && !st().Paused && st().PauseNote != "" && !Saving.PauseWaits(st(), () => false)); Saver.Full();
        EngineConfig.DefenderPause = false; Check("Defender: all undone", scans && normal());

        block = "a screen is connected to it"; Saver.Save(); p = PowerState.Load(dir);
        Check("a card in use stays on, the rest is saved", fw[Asus.GpuOff] == 0 && on.Contains("NVDisplay.ContainerLocalSystem") && p.Note == block && fw[Asus.PowerMode] == 2);
        Check("nothing to do while it is in use", !Saving.Needed(p, p.Plugged, false, () => false)); Check("work to do when the screen is gone", Saving.Needed(p, p.Plugged, false, () => true));
        Check("work to do after unplugging", Saving.Needed(p, !p.Plugged, false, () => false));
        p.Boot -= 9999; Check("work to do after a restart", Saving.Needed(p, p.Plugged, false, () => false));
        block = ""; Saver.Save(); Check("the card goes off later", fw[Asus.GpuOff] == 1); Saver.Full();
        refuse = true; Saver.Save(); p = PowerState.Load(dir); Check("a card that cannot be turned off is left alone", p.GpuFailed && on.Contains("NVDisplay.ContainerLocalSystem") && !p.Services.Contains("NVDisplay.ContainerLocalSystem") && !Saving.Needed(p, p.Plugged, false, () => true));
        refuse = false; Saver.Full();

        Saver.Save(); back = false; var bad = Saver.Restore(true); Check("a card that does not come back is reported and tried again", bad.Count == 1 && PowerState.Load(dir).Mode == PowerState.Work); back = true;
        Check("the next try works", Saver.Full() == 0 && normal());
        Saver.Save(); foreach (string f in new[] { "", ".bak" }) File.WriteAllText(PowerState.PathOf(dir) + f, "garbage");
        Check("a damaged file: the card and the services still come back", Saver.Restore(true).Count == 0 && fw[Asus.GpuOff] == 0 && on.Count >= 4 && plan == Hw.Balanced && PowerState.Load(dir).Mode == PowerState.Game);
        new State { Phase = State.On }.Save(dir); Saver.Save(); Check("never saves power in Gaming mode", fw[Asus.GpuOff] == 0);
        File.Delete(State.PathOf(dir)); File.Delete(State.PathOf(dir) + ".bak"); PowerState.Delete(dir);
        Check("refresh rate on battery", Screen_.Pick(144, new[] { 144, 60, 48 }) == 60 && Screen_.Pick(143, new[] { 143, 59, 60 }) == 60 && Screen_.Pick(143, new[] { 143, 59 }) == 59 && Screen_.Pick(60, new[] { 60, 59 }) == 0 && Screen_.Pick(144, new[] { 144 }) == 0);
        Saver.Save(); // the switch below must bring full power back as part of ON
        powerIsFull = () => fw[Asus.GpuOff] == 0 && plan == Hw.Balanced;
    }
    static Func<bool> powerIsFull;

    static void Schtasks(string args)
    {
        using (var p = Process.Start(new ProcessStartInfo("schtasks.exe", args) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true }))
        { p.StandardOutput.ReadToEnd(); p.WaitForExit(); }
    }

    static bool wslUp;
    static int Count(string dir) { return Procs.List().Count(p => p.Path.StartsWith(dir, StringComparison.OrdinalIgnoreCase)); }
    static bool Wait(Func<bool> f) { for (int i = 0; i < 60; i++) { if (f()) return true; Thread.Sleep(250); } return false; }

    static void Integration(string dir)
    {
        // Dummy "t3" tree: cmd.exe copy > ping copy, started by a real scheduled task. Same for the emulator.
        EngineConfig.WslTask = @"\WMTest-wsl"; EngineConfig.T3Task = @"\WMTest-t3"; EngineConfig.EmulatorTask = @"\WMTest-emu";
        EngineConfig.T3Root = dir + @"\t3\"; EngineConfig.EmulatorRoot = dir + @"\emu\";
        EngineConfig.Distro = "WMTest-none"; // otherwise the real CI wsl.exe matches when this runs with admin rights
        EngineConfig.ProtectedRoots = new[] { dir + @"\steam\" };
        EngineConfig.StopTimeoutSec = 30; EngineConfig.StartTimeoutSec = 30;
        Ops.MutexName = @"Local\WMTestEngine";
        Wsl.Shutdown = force => { wslUp = false; };
        Wsl.VmRunning = all => wslUp;
        Wsl.Healthy = () => { wslUp = Sched.Running(EngineConfig.WslTask); return wslUp; };
        T3.Healthy = () => Count(dir + @"\t3\") >= 2;
        string sys = Environment.SystemDirectory;
        foreach (string d in new[] { @"t3\runtime", "emu", "mine", "steam" }) Directory.CreateDirectory(Path.Combine(dir, d));
        File.Copy(sys + @"\cmd.exe", dir + @"\t3\runtime\t3.exe");
        File.Copy(sys + @"\ping.exe", dir + @"\t3\runtime\agent.exe");
        File.Copy(sys + @"\ping.exe", dir + @"\emu\adb.exe");
        File.Copy(sys + @"\ping.exe", dir + @"\mine\adb.exe");
        Schtasks("/create /f /sc minute /mo 1 /tn \\WMTest-wsl /tr \"" + sys + "\\conhost.exe --headless " + sys + "\\ping.exe -n 9999 127.0.0.1\"");
        Schtasks("/create /f /sc minute /mo 1 /tn \\WMTest-t3 /tr \"" + sys + "\\conhost.exe --headless " + dir + "\\t3\\runtime\\t3.exe /c " + dir + "\\t3\\runtime\\agent.exe -n 9999 127.0.0.1\"");
        Schtasks("/create /f /sc once /st 00:00 /tn \\WMTest-emu /tr \"" + sys + "\\conhost.exe --headless " + dir + "\\emu\\adb.exe -n 9999 127.0.0.1\"");
        foreach (string t in EngineConfig.Tasks) Sched.Run(t);
        wslUp = true;
        var mine = Process.Start(new ProcessStartInfo(dir + @"\mine\adb.exe", "-n 9999 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true });
        Check("dummies started", Wait(() => T3.Healthy() && Count(dir + @"\emu\") == 1));

        Ops.Check();
        Check("the dry run changes nothing", EngineConfig.Tasks.All(Sched.Enabled) && T3.Healthy() && State.Load(EngineConfig.DataDir).Phase == State.Off);

        var w = Stopwatch.StartNew();
        int rc = Ops.On();
        State s = State.Load(EngineConfig.DataDir);
        Check("ON works (" + w.ElapsedMilliseconds + " ms)", rc == 0 && s.Phase == State.On && s.Message == "Ready to play" && s.Disabled.Count == 3);
        Check("ON brings full power", powerIsFull());
        Check("everything is gone", Count(dir + @"\t3\") + Count(dir + @"\emu\") == 0 && !EngineConfig.Tasks.Any(Sched.Enabled) && !EngineConfig.Tasks.Any(Sched.Running));
        Check("my own adb still runs", !mine.HasExited);
        string since = s.Since;
        Check("ON twice is safe", Ops.On() == 0 && State.Load(EngineConfig.DataDir).Disabled.Count == 3 && State.Load(EngineConfig.DataDir).Since == since);
        Action<bool> quick = Wsl.Shutdown;
        Wsl.Shutdown = force => Thread.Sleep(4000); // slow, although nothing is running any more
        w.Restart();
        Check("a slow WSL shutdown does not hold ON up to the time limit", Ops.On() == 0 && w.Elapsed.TotalSeconds < 15);
        Wsl.Shutdown = quick;
        Console.WriteLine("      waiting 65 s: the 1-minute triggers must not bring anything back");
        Thread.Sleep(65000);
        Check("nothing came back", Count(dir + @"\t3\") == 0 && !EngineConfig.Tasks.Any(Sched.Running));

        rc = Ops.Off();
        s = State.Load(EngineConfig.DataDir);
        Check("OFF works", rc == 0 && s.Phase == State.Off && s.Disabled.Count == 0 && EngineConfig.Tasks.All(Sched.Enabled) && T3.Healthy());
        Check("OFF does not start the emulator", Count(dir + @"\emu\") == 0 && !Sched.Running(EngineConfig.EmulatorTask));
        Check("OFF twice is safe", Ops.Off() == 0);

        Sched.SetEnabled(EngineConfig.EmulatorTask, false); // disabled by the user, not by gaming mode
        Ops.On();
        Check("a task the user disabled is not recorded", !State.Load(EngineConfig.DataDir).Disabled.Contains(EngineConfig.EmulatorTask));
        Ops.Off();
        Check("and stays disabled after OFF", !Sched.Enabled(EngineConfig.EmulatorTask) && Sched.Enabled(EngineConfig.T3Task));
        Sched.SetEnabled(EngineConfig.EmulatorTask, true);

        // ON was cut off after writing the first task down and disabling it.
        new State { Phase = State.TurningOn, OpId = "x", Since = "y", Disabled = { EngineConfig.WslTask } }.Save(EngineConfig.DataDir);
        Sched.SetEnabled(EngineConfig.WslTask, false);
        Check("a half-finished ON can be finished", Ops.On() == 0 && State.Load(EngineConfig.DataDir).Disabled.Count == 3);
        // OFF was cut off after enabling the first task.
        s = State.Load(EngineConfig.DataDir); s.Phase = State.TurningOff; s.Save(EngineConfig.DataDir);
        Sched.SetEnabled(EngineConfig.WslTask, true);
        Check("a half-finished OFF can be finished", Ops.Off() == 0 && EngineConfig.Tasks.All(Sched.Enabled) && T3.Healthy());

        // Switching on while OFF is still checking must win at once.
        Ops.On();
        Func<bool> healthy = T3.Healthy;
        T3.Healthy = () => false;
        var off = new Thread(() => Ops.Off());
        off.Start();
        Wait(() => State.Load(EngineConfig.DataDir).Phase == State.TurningOff && Sched.Enabled(EngineConfig.T3Task));
        Thread.Sleep(1500);
        Ops.On();
        off.Join();
        s = State.Load(EngineConfig.DataDir);
        Check("ON during OFF wins", s.Phase == State.On && s.Disabled.Count == 3 && Count(dir + @"\t3\") == 0);
        T3.Healthy = healthy;

        // Something that cannot be stopped is named.
        EngineConfig.StopTimeoutSec = 4;
        Wsl.Shutdown = force => { }; wslUp = true;
        Check("a leftover is reported", Ops.On() == 1 && State.Load(EngineConfig.DataDir).Message.Contains("Still running: WSL virtual machine"));
        mine.Kill();
    }
}
