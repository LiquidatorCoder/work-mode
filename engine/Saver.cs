using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Threading;

// Everything that Saver changes on the PC. The tests put stand-ins here.
static class Hw
{
    public const string WorkPlan = "5b1f6d0e-3c52-4a6b-9d0a-776f726b6d64", Balanced = "381b4222-f694-41f0-9685-ff5bb260df2e";
    [DllImport("powrprof.dll")] static extern int PowerGetActiveScheme(IntPtr root, out IntPtr scheme);
    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);

    static bool PowerCfg(string args)
    {
        using (var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "powercfg.exe"), args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true }))
        { p.StandardOutput.ReadToEnd(); p.WaitForExit(); return p.ExitCode == 0; }
    }

    public static Func<string> Plan = () =>
    {
        IntPtr p; if (PowerGetActiveScheme(IntPtr.Zero, out p) != 0) return "";
        try { return ((Guid)Marshal.PtrToStructure(p, typeof(Guid))).ToString(); } finally { LocalFree(p); }
    };
    public static Func<string, bool> UsePlan = id => PowerCfg("/setactive " + id);
    public static Action DeletePlan = () => PowerCfg("/delete " + WorkPlan);
    // A copy of the user's own plan, so sleep, lid and screen times stay as they are. Only what costs power is changed.
    public static Func<string, bool> MakePlan = from =>
    {
        if (!PowerCfg("/query " + WorkPlan))
        {
            if (!PowerCfg("/duplicatescheme " + from + " " + WorkPlan) && !PowerCfg("/duplicatescheme " + Balanced + " " + WorkPlan)) return false;
            PowerCfg("/changename " + WorkPlan + " \"Work mode\" \"Made by Work mode. Saves battery.\"");
        }
        const string cpu = "SUB_PROCESSOR ";
        foreach (string s in new[] {
            "dc " + cpu + "PERFBOOSTMODE 0",   // no turbo speeds: they cost the most power for the least work
            "dc " + cpu + "PERFEPP 80", "dc " + cpu + "PROCTHROTTLEMIN 5", "ac " + cpu + "PROCTHROTTLEMIN 5",
            "dc SUB_PCIEXPRESS ASPM 2", "dc 19cbb8fa-5279-450e-9fac-8a3d5fedd0c1 12bbebe6-58d6-4636-95bb-3217ef867c1a 2", // Wi-Fi: medium saving
            "dc SUB_ENERGYSAVER ESBATTTHRESHOLD 100" }) // Windows' own battery saver, at every charge level
            if (!PowerCfg("/set" + s.Substring(0, 2) + "valueindex " + WorkPlan + s.Substring(2))) Note.Write("power plan: this PC does not have " + s);
        return true;
    };

    public static Func<bool> Plugged = () => PowerState.PluggedNow;
    public static Func<uint, int> Get = Asus.Get;
    public static Func<uint, int, bool> Set = Asus.Set;
    public static Func<bool> GpuReady = Gpu.Ready;
    public static Func<string> GpuBlocker = () => Gpu.Blocker(EngineConfig.EmulatorRoot != "" && Procs.List().Any(p => p.Name.StartsWith("qemu-system-", StringComparison.OrdinalIgnoreCase)));

    // The folders that Windows Defender skips. Only admins may see or change them.
    public static Func<List<string>> Skipped = () =>
    {
        using (var s = new ManagementObjectSearcher(@"root\Microsoft\Windows\Defender", "SELECT ExclusionPath FROM MSFT_MpPreference"))
        using (var r = s.Get()) foreach (ManagementBaseObject o in r) return ((o["ExclusionPath"] as string[]) ?? new string[0]).Select(x => x.TrimEnd('\\')).ToList();
        return new List<string>();
    };
    // The same as Add-MpPreference and Remove-MpPreference.
    public static Action<string, bool> Skip = (folder, on) =>
    {
        using (var c = new ManagementClass(@"root\Microsoft\Windows\Defender", "MSFT_MpPreference", null))
        using (var p = c.GetMethodParameters(on ? "Add" : "Remove"))
        {
            p["ExclusionPath"] = new[] { folder };
            using (c.InvokeMethod(on ? "Add" : "Remove", p, null)) { } // the answer can be empty, so the list tells whether it worked
        }
        for (int i = 0; Skipped().Contains(folder, StringComparer.OrdinalIgnoreCase) != on; i++) { if (i == 10) throw new InvalidOperationException("Windows Defender did not change its list"); Thread.Sleep(300); }
    };

    public static Func<bool> Scans = Defender.Scans, TamperProtected = Defender.Protected;
    // The same as Set-MpPreference -DisableRealtimeMonitoring. Windows can ignore it without an error, so the status tells whether it worked.
    public static Action<bool> Scan = on =>
    {
        using (var c = new ManagementClass(@"root\Microsoft\Windows\Defender", "MSFT_MpPreference", null))
        using (var p = c.GetMethodParameters("Set")) { p["DisableRealtimeMonitoring"] = !on; using (c.InvokeMethod("Set", p, null)) { } }
        for (int i = 0; Scans() != on; i++) { if (i == 30) throw new InvalidOperationException("scanning new files is still " + (on ? "off" : "on")); Thread.Sleep(500); }
    };
    public static Func<bool> AppRuns = () => EngineConfig.AppRoot != "" && Procs.List().Any(p => p.Path.Equals(EngineConfig.AppRoot + "WorkMode.exe", StringComparison.OrdinalIgnoreCase));

    public static Func<string, bool> Runs = name => { using (var s = new ServiceController(name)) try { return s.Status == ServiceControllerStatus.Running; } catch (InvalidOperationException) { return false; } };
    public static Func<string, bool> StartsByItself = name => { using (var s = new ServiceController(name)) try { return s.StartType == ServiceStartMode.Automatic; } catch (InvalidOperationException) { return false; } };
    public static Action<string> Stop = name => { using (var s = new ServiceController(name)) { s.Stop(); s.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(15)); } };
    public static Action<string> Start = name => { using (var s = new ServiceController(name)) { if (s.Status == ServiceControllerStatus.Running) return; s.Start(); s.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(20)); } };
}

// Saves power in Work mode: turns the graphics card and the gaming services off and, on battery, slows the processor down.
static class Saver
{
    // The hotkeys, the battery charge limit and the fans do not need these: they are in ASUS Optimization and in the firmware.
    public static readonly string[] Services = { "ArmouryCrateControlInterface", "ArmouryCrateService", "LightingService", "ROG Live Service", "GamingServicesNet", "GamingServices", "GameInputRedistService", "XboxService" };
    const string Nvidia = "NVDisplay.ContainerLocalSystem";
    public static int GpuTimeoutSec = 45;

    static void Try(string what, Action a) { try { a(); } catch (Exception e) { Note.Write(what + ": " + (e.InnerException ?? e).Message); } }

    static void Stop(PowerState p, string name)
    {
        if (!Hw.Runs(name)) return;
        if (!p.Services.Contains(name)) { p.Services.Add(name); p.Save(EngineConfig.DataDir); } // written down before it is done
        Try("stopping " + name, () => { Hw.Stop(name); Note.Write("stopped " + name); });
    }

    static bool Unskip(PowerState p, string folder)
    {
        bool ok = false; Try("Windows Defender, " + folder, () => { Hw.Skip(folder, false); ok = true; Note.Write("Windows Defender scans again: " + folder); });
        if (ok) { p.Skipped.Remove(folder); if (!p.Damaged) p.Save(EngineConfig.DataDir); }
        return ok;
    }

    // Folders that the user already excluded are left alone, so they are not given back later either.
    static void SkipFolders(PowerState p)
    {
        foreach (string f in p.Skipped.Except(EngineConfig.DefenderSkip, StringComparer.OrdinalIgnoreCase).ToList()) Unskip(p, f); // no longer in the settings
        if (EngineConfig.DefenderSkip.Count == 0) return;
        List<string> now = Hw.Skipped();
        foreach (string f in EngineConfig.DefenderSkip.Except(now, StringComparer.OrdinalIgnoreCase))
        {
            if (!p.Skipped.Contains(f, StringComparer.OrdinalIgnoreCase)) { p.Skipped.Add(f); p.Save(EngineConfig.DataDir); } // written down before it is done
            Try("Windows Defender, " + f, () => { Hw.Skip(f, true); Note.Write("Windows Defender skips " + f); });
        }
    }

    // Scanning of new files, off only while Work mode runs and only when the user asked for it (defender_pause).
    static void Pause(PowerState p)
    {
        if (!EngineConfig.DefenderPause) { if (p.Paused) Resume(p); else p.PauseNote = ""; return; } // no longer in the settings
        p.PauseNote = "";
        if (!Hw.Scans()) { if (!p.Paused) p.PauseNote = "it was already off"; return; } // turned off by somebody else: not ours to turn on later
        if (Hw.TamperProtected()) { p.Paused = false; p.PauseNote = Defender.Tamper; Note.Write("Windows Defender is not paused: " + p.PauseNote); return; }
        p.Paused = true; p.Save(EngineConfig.DataDir); // written down before it is done
        bool ok = false; Try("pausing Windows Defender", () => { Hw.Scan(false); ok = true; Note.Write("Windows Defender is paused"); });
        if (!ok && !Resume(p)) return; // half done counts as paused, so it is tried again
        if (!ok) p.PauseNote = "Windows did not allow it";
    }

    static bool Resume(PowerState p)
    {
        bool ok = false; Try("Windows Defender", () => { Hw.Scan(true); ok = true; Note.Write("Windows Defender scans new files again"); });
        p.Paused = !ok; p.PauseNote = ok ? "" : "it could not be turned on again"; if (!p.Damaged) p.Save(EngineConfig.DataDir);
        return ok;
    }

    // Defender is paused, but Work mode was closed without quitting, crashed, or Windows was restarted.
    static bool Overdue(PowerState p)
    {
        if (p.Damaged) return EngineConfig.DefenderPause && !Hw.AppRuns() && !Hw.Scans();
        return p.Paused && (!EngineConfig.DefenderPause || p.Mode != PowerState.Work || !p.SameBoot || State.Load(EngineConfig.DataDir).Phase != State.Off || !Hw.AppRuns());
    }
    // Every few minutes and when Windows starts.
    public static int Watch()
    {
        if (!Overdue(PowerState.Load(EngineConfig.DataDir))) return 0;
        return Ops.Locked(90, () => { PowerState p = PowerState.Load(EngineConfig.DataDir); return !Overdue(p) || Resume(p) ? 0 : 1; });
    }

    public static int Save()
    {
        return Ops.Locked(90, () =>
        {
            if (State.Load(EngineConfig.DataDir).Phase != State.Off) return 0; // Gaming mode won
            PowerState p = PowerState.Load(EngineConfig.DataDir); bool again = p.Mode == PowerState.Work && p.SameBoot;
            Note.Write("=== SAVE POWER (was " + (p.Mode == "" ? "normal" : p.Mode) + ")");
            if (p.Damaged) p.Paused = EngineConfig.DefenderPause; // cannot be read, so it counts as ours
            if (p.Mode == PowerState.None)
            {
                string plan = Hw.Plan(); p.Plan = plan == Hw.WorkPlan ? Hw.Balanced : plan; p.Asus = Hw.Get(Asus.PowerMode);
            }
            p.Mode = PowerState.Work; p.Boot = PowerState.BootNow; p.Plugged = Hw.Plugged(); if (!again) p.GpuFailed = false; p.Save(EngineConfig.DataDir);

            foreach (string s in Services) Stop(p, s);
            Try("Windows Defender", () => SkipFolders(p)); Try("Windows Defender", () => Pause(p));
            Try("power plan", () => { if (!Hw.MakePlan(p.Plan == "" ? Hw.Balanced : p.Plan) || !Hw.UsePlan(Hw.WorkPlan)) Note.Write("the power plan could not be used"); });
            if (p.Asus >= 0) Try("ASUS power mode", () => { if (!Hw.Set(Asus.PowerMode, p.Plugged ? EngineConfig.WorkPower : EngineConfig.BatteryPower)) Note.Write("the ASUS power mode was refused"); });

            string why = "";
            if (Hw.Get(Asus.GpuOff) != 1)
            {
                why = p.GpuFailed ? "it could not be turned off" : Hw.GpuBlocker();
                if (why == "")
                {
                    Stop(p, Nvidia);
                    bool ok = false; Try("graphics card", () => ok = Hw.Set(Asus.GpuOff, 1) && Hw.Get(Asus.GpuOff) == 1);
                    if (!ok) { why = "it could not be turned off"; p.GpuFailed = true; Try("graphics card", () => Hw.Set(Asus.GpuOff, 0)); Try("starting " + Nvidia, () => { if (p.Services.Contains(Nvidia)) { Hw.Start(Nvidia); p.Services.Remove(Nvidia); } }); }
                }
            }
            p.Note = why; p.Save(EngineConfig.DataDir);
            Note.Write("=== SAVE POWER done. Graphics card: " + (why == "" ? "off" : "on, " + why));
            return 0;
        });
    }

    // Back to full power, for a game or (game = false) exactly as it was before Work mode changed anything. Returns the problems.
    // Does nothing when nothing was changed. The state file is only given up at the end, so a cut-off run is finished by the next one.
    public static List<string> Restore(bool game)
    {
        var problems = new List<string>(); PowerState p = PowerState.Load(EngineConfig.DataDir);
        if (p.Mode == PowerState.None && !p.Damaged) return problems;
        Note.Write("full power, " + (game ? "for a game" : "as before") + (p.Damaged ? ", the power state file is damaged" : ""));
        // Without a readable list, all folders in the settings count as ours. A game keeps them skipped, so Defender has less to do.
        if (p.Damaged) { p.Skipped = EngineConfig.DefenderSkip.ToList(); p.Paused = EngineConfig.DefenderPause; }
        if (p.Paused && !Resume(p)) problems.Add("Windows Defender still does not scan new files. Turn on real-time protection in Windows Security"); // also for a game
        if (!game) foreach (string f in p.Skipped.ToList()) if (!Unskip(p, f)) problems.Add("Windows Defender still skips " + f);
        if (Hw.Get(Asus.GpuOff) == 1)
        {
            bool ok = false; Try("graphics card", () => ok = Hw.Set(Asus.GpuOff, 0));
            var w = Stopwatch.StartNew(); bool ready = false;
            while (ok && !ready && w.Elapsed.TotalSeconds < GpuTimeoutSec) { Try("graphics card", () => ready = Hw.GpuReady()); if (!ready) Thread.Sleep(500); }
            Note.Write("graphics card " + (ready ? "is back after " + w.ElapsedMilliseconds + " ms" : "did not come back"));
            if (!ready) problems.Add("The graphics card did not come back. Restart the PC");
        }
        var start = p.Damaged ? new[] { Nvidia }.Concat(Services).Where(Hw.StartsByItself).ToList() : p.Services.Where(s => s == Nvidia || Services.Contains(s)).OrderByDescending(s => s == Nvidia).ToList();
        foreach (string s in start) Try("starting " + s, () => { Hw.Start(s); Note.Write("started " + s); });

        // After the services, because Armoury Crate sets its own power mode when it starts.
        string old = p.Plan == "" ? Hw.Balanced : p.Plan;
        Try("power plan", () => { if (!(game && Hw.UsePlan(Hw.Balanced)) && !Hw.UsePlan(old)) Note.Write("the power plan could not be set"); if (!game) Hw.DeletePlan(); });
        int mode = game ? EngineConfig.GamingPower : p.Asus;
        if (mode >= 0 && Hw.Get(Asus.PowerMode) >= 0) Try("ASUS power mode", () => { if (!Hw.Set(Asus.PowerMode, mode)) Note.Write("the ASUS power mode was refused"); });

        if (p.Damaged && game) p.Plan = Hw.Balanced;
        if (problems.Count > 0) return problems;
        if (game) { p.Mode = PowerState.Game; p.Damaged = false; p.Services.Clear(); p.Note = ""; p.Save(EngineConfig.DataDir); } else PowerState.Delete(EngineConfig.DataDir);
        return problems;
    }

    public static int Full() { return Ops.Locked(90, () => { Note.Write("=== FULL POWER"); return Restore(false).Count == 0 ? 0 : 1; }); }

    public static string Check()
    {
        PowerState p = PowerState.Load(EngineConfig.DataDir); int off = Hw.Get(Asus.GpuOff); string why = Hw.GpuBlocker();
        return "\r\nTo save power, Work mode stops these services and ON starts them again:\r\n" + string.Concat(Services.Where(s => Hw.Runs(s) || p.Services.Contains(s)).Select(s => "  " + s + (p.Services.Contains(s) ? "  (stopped now)" : "") + "\r\n")) +
            (EngineConfig.DefenderSkip.Count == 0 ? "" : "Windows Defender skips these folders in Work mode and Gaming mode, until you quit Work mode:\r\n" + string.Concat(EngineConfig.DefenderSkip.Select(f => "  " + f + (p.Skipped.Contains(f, StringComparer.OrdinalIgnoreCase) ? "  (skipped now)" : "") + "\r\n"))) +
            (EngineConfig.DefenderPause ? "Windows Defender does not scan new files in Work mode: " + (p.Paused ? "paused now" : p.PauseNote == "" ? "not paused now" : "not paused, " + p.PauseNote) + "\r\n" : "") +
            "Graphics card: " + (off == 1 ? "off now, ON turns it on" : why == "" ? "Work mode turns it off" : "stays on: " + why) + "\r\n" +
            "Power plan now: " + Hw.Plan() + (Hw.Plan() == Hw.WorkPlan ? " (Work mode)" : "") + ", ASUS power mode now: " + Hw.Get(Asus.PowerMode);
    }
}
