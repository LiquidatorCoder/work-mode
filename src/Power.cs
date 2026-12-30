using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

// What the engine changed to save power, so that it can always be undone. Written by the engine only.
class PowerState
{
    public const string None = "", Work = "work", Game = "game";
    public string Mode = None, Plan = "", Note = "";
    public int Asus = -1;             // the ASUS power mode from before, -1: none
    public long Boot;                 // services start again with Windows, so after a restart the work is done again
    public bool Plugged, GpuFailed, Damaged;
    public List<string> Services = new List<string>(); // stopped by us
    public List<string> Skipped = new List<string>();  // folders that Windows Defender skips because of us
    public bool Paused; public string PauseNote = "";  // Windows Defender does not scan new files because of us, or why it still does

    public static string PathOf(string dir) { return Path.Combine(dir, "power.txt"); }

    public static PowerState Load(string dir)
    {
        string p = PathOf(dir); PowerState s = Parse(SafeFile.Read(p)) ?? Parse(SafeFile.Read(p + ".bak"));
        return s ?? new PowerState { Damaged = File.Exists(p) };
    }

    static PowerState Parse(string text)
    {
        if (text == null) return null;
        var d = new Dictionary<string, string>();
        foreach (string line in text.Split('\n')) { int i = line.IndexOf('='); if (i > 0) d[line.Substring(0, i)] = line.Substring(i + 1).Trim(); }
        if (!d.ContainsKey("end") || !d.ContainsKey("mode") || d["mode"] != Work && d["mode"] != Game) return null;
        Func<string, string> get = k => { string v; return d.TryGetValue(k, out v) ? v : ""; };
        var s = new PowerState { Mode = d["mode"], Plan = get("plan"), Note = get("note"), Plugged = get("plugged") == "1", GpuFailed = get("gpu_failed") == "1", Paused = get("paused") == "1", PauseNote = get("pause_note") };
        if (!int.TryParse(get("asus"), out s.Asus)) s.Asus = -1; long.TryParse(get("boot"), out s.Boot);
        s.Services = get("services").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).ToList();
        s.Skipped = get("skipped").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).ToList(); return s;
    }

    public void Save(string dir)
    {
        SafeFile.Write(PathOf(dir), "mode=" + Mode + "\r\nplan=" + Plan + "\r\nasus=" + Asus + "\r\nboot=" + Boot + "\r\nplugged=" + (Plugged ? "1" : "0") + "\r\ngpu_failed=" + (GpuFailed ? "1" : "0") +
            "\r\nservices=" + string.Join(";", Services) + "\r\nskipped=" + string.Join(";", Skipped) + "\r\npaused=" + (Paused ? "1" : "0") + "\r\npause_note=" + PauseNote + "\r\nnote=" + Note.Replace("\r", "").Replace("\n", " ") + "\r\nend=1\r\n");
    }
    public static void Delete(string dir) { File.Delete(PathOf(dir) + ".bak"); File.Delete(PathOf(dir)); }

    [DllImport("kernel32.dll")] static extern ulong GetTickCount64();
    // When Windows started, in seconds. The clock can be corrected later, so compare with SameBoot.
    public static long BootNow { get { return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds - (long)(GetTickCount64() / 1000); } }
    public bool SameBoot { get { return Math.Abs(Boot - BootNow) < 120; } }
    public static bool PluggedNow { get { return SystemInformation.PowerStatus.PowerLineStatus != PowerLineStatus.Offline; } }
}

// Windows Defender, as far as everybody may look.
static class Defender
{
    public const string Tamper = "Tamper Protection is on";
    static bool Is(string what)
    {
        using (var s = new ManagementObjectSearcher(@"root\Microsoft\Windows\Defender", "SELECT " + what + " FROM MSFT_MpComputerStatus"))
        using (var r = s.Get()) foreach (ManagementBaseObject o in r) return true.Equals(o[what]);
        return false;
    }
    public static bool Scans() { return Is("RealTimeProtectionEnabled"); }
    public static bool Protected() { return Is("IsTamperProtected"); }
}

// The ASUS firmware, through the driver that Armoury Crate also uses. On other PCs every value is -1.
static class Asus
{
    public const uint GpuOff = 0x00090020, GpuSwitch = 0x00090016, PowerMode = 0x00120075;
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateFile(string name, uint access, uint share, IntPtr sec, uint how, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool DeviceIoControl(IntPtr h, uint code, byte[] input, int inSize, byte[] output, int outSize, out int got, IntPtr overlapped);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

    static int Call(string method, params uint[] args)
    {
        IntPtr h = CreateFile(@"\\.\ATKACPI", 0xC0000000, 3, IntPtr.Zero, 3, 0x80, IntPtr.Zero); if (h == (IntPtr)(-1)) return -1;
        try
        {
            var data = new byte[16]; Encoding.ASCII.GetBytes(method).CopyTo(data, 0); BitConverter.GetBytes(8).CopyTo(data, 4);
            for (int i = 0; i < args.Length; i++) BitConverter.GetBytes(args[i]).CopyTo(data, 8 + i * 4);
            var result = new byte[16]; int got; return DeviceIoControl(h, 0x0022240C, data, data.Length, result, result.Length, out got, IntPtr.Zero) && got >= 4 ? BitConverter.ToInt32(result, 0) : -1;
        }
        finally { CloseHandle(h); }
    }
    // The firmware sets bit 16 when it knows this setting.
    public static int Get(uint id) { int v = Call("DSTS", id); return v < 0 || (v & 0x10000) == 0 ? -1 : v & 0xFF; }
    public static bool Set(uint id, int value) { return Call("DEVS", id, (uint)value) == 1; }
}

static class Gpu
{
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Locate_DevNodeW(out uint node, string id, int flags);
    [DllImport("cfgmgr32.dll")] static extern int CM_Get_Parent(out uint parent, uint node, int flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_IDW(uint node, StringBuilder id, int size, int flags);

    static List<ManagementBaseObject> Ask(string scope, string query) { using (var s = new ManagementObjectSearcher(scope, query)) using (var r = s.Get()) return r.Cast<ManagementBaseObject>().ToList(); }

    // The NVIDIA card is there and its driver works.
    public static bool Ready()
    {
        return Ask(@"root\cimv2", "SELECT PNPDeviceID, ConfigManagerErrorCode FROM Win32_VideoController").Any(o => IsNvidia(o["PNPDeviceID"] as string) && Convert.ToInt32(o["ConfigManagerErrorCode"]) == 0);
    }
    static bool IsNvidia(string id) { return id != null && id.StartsWith(@"PCI\VEN_10DE", StringComparison.OrdinalIgnoreCase); }

    // The graphics card that each connected screen is on. This also works for a service, which cannot see the desktop.
    static List<string> ScreensOn()
    {
        var l = new List<string>();
        foreach (var o in Ask(@"root\wmi", "SELECT InstanceName, Active FROM WmiMonitorConnectionParams"))
        {
            if (!(bool)o["Active"]) continue;
            uint node, parent; var id = new StringBuilder(400);
            if (CM_Locate_DevNodeW(out node, Regex.Replace((string)o["InstanceName"], @"_\d+$", ""), 0) != 0 || CM_Get_Parent(out parent, node, 0) != 0 || CM_Get_Device_IDW(parent, id, id.Capacity, 0) != 0) l.Add(""); else l.Add(id.ToString());
        }
        return l;
    }

    // Why the card must stay on, or "" when it can be turned off. When in doubt it stays on: without it a screen would go black.
    public static string Blocker(bool emulator)
    {
        List<string> screens; try { screens = ScreensOn(); } catch (Exception) { screens = null; }
        return Blocker(Asus.Get(Asus.GpuOff), Asus.Get(Asus.GpuSwitch), screens, emulator);
    }
    public static string Blocker(int off, int hybrid, List<string> screens, bool emulator)
    {
        if (off < 0) return "this PC has no switch for it";
        if (hybrid == 0) return "it drives the screen. In Armoury Crate, set the GPU mode to Standard and restart the PC";
        if (screens == null || screens.Count == 0 || screens.Any(x => !x.StartsWith("PCI", StringComparison.OrdinalIgnoreCase))) return "the screens could not be checked";
        if (screens.Any(IsNvidia)) return "a screen is connected to it";
        return emulator ? "the Android emulator is running" : "";
    }
}
