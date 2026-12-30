using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

// Decides when to save power in Work mode. The engine does the part that needs admin rights (engine\Saver.cs);
// this does the part that belongs to the signed-in user: Windows' power mode, the refresh rate of the built-in screen and game launchers.
static class Saving
{
    static DateTime next, checkGpu, checkPause; static long seen; static bool known; static string message;
    // What to tell the user, once each time it changes.
    public static string News() { string m = message; message = null; return m; }

    // True when the engine has something to do. gpuCanGo is only asked when nothing else is.
    public static bool Needed(PowerState p, bool plugged, bool newSettings, Func<bool> gpuCanGo)
    {
        return p.Mode != PowerState.Work || !p.SameBoot || p.Plugged != plugged || newSettings || !p.GpuFailed && gpuCanGo();
    }

    // Every few seconds, in the background, while no switch is going on.
    public static void Step(bool gaming, Func<bool> emulator)
    {
        PowerState p = PowerState.Load(Config.DataDir); bool plugged = PowerState.PluggedNow; string file = PowerState.PathOf(Config.DataDir);
        if (gaming || !Config.SavePower) Launchers.Open();
        if (!gaming && DateTime.UtcNow >= next)
        {
            if (Config.SavePower)
            {
                bool newSettings = File.Exists(file) && File.GetLastWriteTimeUtc(Config.EngineRoot + "engine.ini") > File.GetLastWriteTimeUtc(file);
                if (Needed(p, plugged, newSettings || PauseCanGo(p), () => GpuCanGo(emulator)) && Games.Running(Games.Roots(Config.GameFolders.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))) == null)
                {
                    next = DateTime.UtcNow.AddMinutes(2);
                    if (!Sched.Exists(@"\WorkMode\Save")) { if (told != "old") message = "To save battery, click Show desktop, right-click the Work mode icon and choose Update Gaming mode."; told = "old"; }
                    else { if (p.Mode != PowerState.Work || !p.SameBoot) Launchers.Close(); known = false; Sched.Run(@"\WorkMode\Save"); }
                }
            }
            else if (p.Mode != PowerState.None || p.Damaged) { next = DateTime.UtcNow.AddMinutes(1); Sched.Run(@"\WorkMode\Full"); }
        }
        if (File.Exists(file))
        {
            long at = File.GetLastWriteTimeUtc(file).Ticks; if (at != seen) { seen = at; known = false; }
            // The engine writes the file several times. It is finished when nothing changed for a while.
            else if (!known && p.Mode == PowerState.Work && DateTime.UtcNow.Ticks - at > TimeSpan.TicksPerSecond * 20) { known = true; Tell(p); }
        }
        PowerMode.Follow(p.Mode, plugged); Screen_.Slow(p.Mode == PowerState.Work && !plugged);
    }

    static string told = "";
    static void Tell(PowerState p)
    {
        string now = p.Note + (p.PauseNote == "" ? "" : "|" + p.PauseNote); if (now == told) return; told = now;
        message = p.Note == "" ? "Saving power: the graphics card is off." : "Saving power, but the graphics card stays on: " + p.Note + ".";
        if (p.PauseNote != "") message += (p.Paused ? " Windows Defender is still paused: " : " Windows Defender was not paused: ") + p.PauseNote + ".";
    }

    // Asked once a minute, because looking for the screens takes a moment.
    static bool GpuCanGo(Func<bool> emulator)
    {
        if (DateTime.UtcNow < checkGpu) return false; checkGpu = DateTime.UtcNow.AddMinutes(1);
        return Asus.Get(Asus.GpuOff) == 0 && Gpu.Blocker(emulator()) == "";
    }

    // The engine did not try to pause Defender yet, or Tamper Protection was in the way and is off now. Its own settings count, not config.ini.
    public static bool PauseWaits(PowerState p, Func<bool> tamper) { return !p.Paused && (p.PauseNote == "" || p.PauseNote == Defender.Tamper && !tamper()); }
    static bool PauseCanGo(PowerState p)
    {
        if (DateTime.UtcNow < checkPause) return false; checkPause = DateTime.UtcNow.AddMinutes(1);
        try { return File.ReadAllLines(Config.EngineRoot + "engine.ini").Contains("defender_pause=1") && PauseWaits(p, Defender.Protected); } catch (Exception) { return false; }
    }

    public static void Changed() { next = checkGpu = checkPause = DateTime.MinValue; told = ""; known = false; } // the switch was clicked: react at once
    // Without Work mode nothing would bring the graphics card back for a game.
    public static void Quit() { if (PowerState.Load(Config.DataDir).Mode == PowerState.Work) Sched.Run(@"\WorkMode\Full"); PowerMode.Follow(PowerState.None, PowerState.PluggedNow); Screen_.Slow(false); }

    public static string Status()
    {
        if (!Config.SavePower) return "Work mode does not save power";
        PowerState p = PowerState.Load(Config.DataDir); if (p.Mode != PowerState.Work) return p.Mode == PowerState.Game ? "Full power" : "Not saving power yet";
        return "Graphics card: " + (Asus.Get(Asus.GpuOff) == 1 ? "off" : "on" + (p.Note == "" ? "" : ", " + p.Note)) + (p.Paused ? ". Windows Defender: paused" : "");
    }
}

// The power mode in Windows Settings. Windows keeps one for battery and one for plugged in, and only the one in use can be set.
static class PowerMode
{
    static readonly Guid Saver = new Guid("961cc777-2547-4f9d-8174-7d86181b8a7a"), Best = new Guid("ded574b5-45a0-4f42-8737-46345c09c238");
    [DllImport("powrprof.dll")] static extern int PowerSetActiveOverlayScheme(Guid g);
    [DllImport("powrprof.dll")] static extern int PowerGetActualOverlayScheme(out Guid g);
    static string last;
    static string Memory { get { return Path.Combine(Note.Dir, "power-mode.txt"); } } // "ac=..." and "dc=...": the user's own choices

    public static Guid Wanted(string mode, bool plugged) { return mode == PowerState.Game || plugged ? Best : Saver; }

    // Sets it once after each change, so another choice by the user is kept until the next one.
    public static void Follow(string mode, bool plugged)
    {
        string now = mode + plugged; if (now == last) return;
        string line = plugged ? "ac=" : "dc="; Guid g;
        var own = File.Exists(Memory) ? File.ReadAllLines(Memory).ToList() : new List<string>(); string mine = own.FirstOrDefault(x => x.StartsWith(line));
        if (mode == PowerState.None)
        {
            if (mine != null) { if (Guid.TryParse(mine.Substring(3), out g)) PowerSetActiveOverlayScheme(g); own.Remove(mine); if (own.Count == 0) File.Delete(Memory); else File.WriteAllLines(Memory, own); }
        }
        else
        {
            if (mine == null && PowerGetActualOverlayScheme(out g) == 0) { own.Add(line + g); File.WriteAllLines(Memory, own); }
            int rc = PowerSetActiveOverlayScheme(Wanted(mode, plugged)); if (rc != 0) Note.Write("power mode: error " + rc);
        }
        last = now;
    }
}

// On battery the built-in screen runs at about 60 Hz. The change is not stored, so Windows goes back to the user's own rate by itself.
static class Screen_
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Device { public int Size; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Text; public int Flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Mode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName; public short SpecVersion, DriverVersion, Size, DriverExtra; public int Fields, X, Y, Orientation, FixedOutput; public short Color, Duplex, YResolution, TTOption, Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FormName; public short LogPixels; public int Bits, Width, Height, DisplayFlags, Rate, IcmMethod, IcmIntent, MediaType, DitherType, Reserved1, Reserved2, PanningWidth, PanningHeight;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevicesW(string device, int i, ref Device d, int flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettingsW(string device, int i, ref Mode m);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsExW(string device, ref Mode m, IntPtr h, int flags, IntPtr p);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsExW(string device, IntPtr none, IntPtr h, int flags, IntPtr p);
    static bool? last;

    static Mode New() { return new Mode { Size = (short)Marshal.SizeOf(typeof(Mode)) }; }

    // The Windows name of the built-in screen, such as \\.\DISPLAY1, or null.
    static string BuiltIn()
    {
        var ids = new List<string>();
        using (var s = new System.Management.ManagementObjectSearcher(@"root\wmi", "SELECT InstanceName, Active, VideoOutputTechnology FROM WmiMonitorConnectionParams"))
        using (var r = s.Get()) foreach (var o in r)
        { uint t = Convert.ToUInt32(o["VideoOutputTechnology"]); if ((bool)o["Active"] && (t == 0x80000000 || t == 6 || t == 11 || t == 13)) ids.Add(System.Text.RegularExpressions.Regex.Replace((string)o["InstanceName"], @"_\d+$", "")); }
        if (ids.Count == 0) return null;
        var a = new Device { Size = Marshal.SizeOf(typeof(Device)) };
        for (int i = 0; EnumDisplayDevicesW(null, i, ref a, 0); i++)
        {
            var m = new Device { Size = a.Size };
            // \\?\DISPLAY#NCP004D#5&33222b31&0&UID4354#{...}
            for (int n = 0; EnumDisplayDevicesW(a.Name, n, ref m, 1); n++) if (ids.Any(id => m.Id.IndexOf(id.Replace('\\', '#') + "#", StringComparison.OrdinalIgnoreCase) >= 0)) return a.Name;
        }
        return null;
    }

    // The rate to use on battery: 60 Hz, or the lowest one from 59 Hz up, or 0 when there is nothing to gain.
    public static int Pick(int now, IEnumerable<int> rates) { int r = rates.Contains(60) ? 60 : rates.Where(x => x >= 59).DefaultIfEmpty(0).Min(); return r > 0 && r < now - 1 ? r : 0; }

    public static void Slow(bool on)
    {
        if (last == on) return; last = on;
        string name = BuiltIn(); if (name == null) { if (on) last = null; return; } // the lid is closed
        Mode now = New(), own = New(); if (!EnumDisplaySettingsW(name, -1, ref now) || !EnumDisplaySettingsW(name, -2, ref own)) return;
        if (!on)
        {
            if (now.Rate < own.Rate && now.Rate <= 60) { Note.Write("screen back to " + own.Rate + " Hz: " + ChangeDisplaySettingsExW(name, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero)); }
            return;
        }
        var rates = new List<int>(); var m = New(); for (int i = 0; EnumDisplaySettingsW(name, i, ref m); i++) if (m.Width == now.Width && m.Height == now.Height && m.Bits == now.Bits) rates.Add(m.Rate);
        int rate = Pick(now.Rate, rates); if (rate == 0) return;
        now.Rate = rate; now.Fields = 0x400000; Note.Write("screen to " + rate + " Hz: " + ChangeDisplaySettingsExW(name, ref now, IntPtr.Zero, 0, IntPtr.Zero));
    }
}

// Steam and the others are closed in Work mode. Those that were open start again with Gaming mode.
static class Launchers
{
    static readonly string[] Names = { "steam", "EpicGamesLauncher", "EADesktop", "upc", "Battle.net", "GalaxyClient" };
    static string Memory { get { return Path.Combine(Note.Dir, "launchers.txt"); } }

    public static void Close()
    {
        var closed = File.Exists(Memory) ? File.ReadAllLines(Memory).ToList() : new List<string>();
        foreach (string n in Names) foreach (Process p in Process.GetProcessesByName(n)) using (p)
        try
        {
            string exe = p.MainModule.FileName;
            if (n == "steam") Process.Start(exe, "-shutdown").Dispose(); else p.Kill();
            if (!closed.Contains(exe, StringComparer.OrdinalIgnoreCase)) closed.Add(exe); Note.Write("closed " + exe);
        }
        catch (Exception e) { Note.Write("could not close " + n + ": " + e.Message); }
        if (closed.Count > 0) File.WriteAllLines(Memory, closed);
    }

    public static void Open()
    {
        if (!File.Exists(Memory)) return; string[] l = File.ReadAllLines(Memory); File.Delete(Memory); // first, so a problem cannot repeat every few seconds
        foreach (string exe in l.Where(File.Exists))
            try { string n = Path.GetFileNameWithoutExtension(exe); using (Process.Start(new ProcessStartInfo(exe, n.Equals("steam", StringComparison.OrdinalIgnoreCase) || n == "EpicGamesLauncher" ? "-silent" : "") { WindowStyle = ProcessWindowStyle.Minimized })) { } Note.Write("opened " + exe); }
            catch (Exception e) { Note.Write("could not open " + exe + ": " + e.Message); }
    }
}
