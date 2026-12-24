using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

// Finds out what this PC has. Everything can be set by hand in %LOCALAPPDATA%\WorkMode\config.ini, and nothing has to be.
static class Config
{
    // Parts of the screen. A part that this PC does not have is left out.
    public static bool HasChats, HasLinux, HasEmulator, HasGaming;

    public static bool Updates = true;
    public static string T3Data = "";
    public static int T3Port = 3773;
    public static string Browser = "", Editor = "", EditorName = "", Terminal = "powershell.exe";
    public static string Distro = "", CiUser = "";
    public static string EmulatorRoot = "", EmulatorTask = "", EmulatorExe = "", Avd = "", AdbDevice = "emulator-5554", RelayProcess = "";
    public static int AdbPort = 5037;
    public const string GamingRoot = @"C:\Program Files\GamingMode\";
    public static string DataDir = GamingRoot + "data"; // Gaming mode's state file, read only

    static readonly string[] Keys = { "hide", "t3_data", "t3_port", "browser", "editor", "linux_distro", "ci_user", "emulator_folder", "emulator_task", "avd", "adb_port", "adb_device", "relay_process", "updates" };
    static string Home { get { return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); } }
    static string Local { get { return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData); } }

    public static void Load(string dir)
    {
        var set = Read(Path.Combine(dir, "config.ini"));
        Func<string, string, string> get = (key, none) => { string v; return set.TryGetValue(key, out v) && v != "" ? Environment.ExpandEnvironmentVariables(v) : none; };
        var hide = get("hide", "").ToLowerInvariant().Split(',').Select(x => x.Trim()).ToList();
        Updates = !get("updates", "on").Equals("off", StringComparison.OrdinalIgnoreCase);
        // One part that cannot be read must not keep the others from showing.
        Part("chats", hide, () => LoadChats(get));
        Part("linux", hide, () => LoadLinux(get));
        Part("emulator", hide, () => LoadEmulator(get));
        Part("gaming", hide, () => HasGaming = File.Exists(GamingRoot + "GamingMode.exe"));
        Part("apps", hide, () => LoadApps(get));
        if (hide.Contains("chats")) HasChats = false;
        if (hide.Contains("linux")) HasLinux = false;
        if (hide.Contains("emulator")) HasEmulator = false;
        if (hide.Contains("gaming")) HasGaming = false;
        Note.Write("found: " + Found());
    }

    static void Part(string name, List<string> hide, Action load)
    {
        if (hide.Contains(name)) return;
        try { load(); } catch (Exception e) { Note.Write("looking for " + name + ": " + e.Message); }
    }

    public static string Found()
    {
        var l = new List<string>();
        if (HasChats) l.Add("T3 Code"); if (HasLinux) l.Add("Linux (WSL)"); if (HasEmulator) l.Add("Android emulator"); if (HasGaming) l.Add("Gaming mode"); if (Editor != "") l.Add(EditorName);
        return string.Join(", ", l);
    }

    public static Dictionary<string, string> Read(string file)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!File.Exists(file)) return d;
            foreach (string raw in File.ReadAllLines(file))
            {
                string line = raw.Trim(); int i = line.IndexOf('=');
                if (line == "" || line[0] == ';' || line[0] == '#' || line[0] == '[') continue;
                string key = i > 0 ? line.Substring(0, i).Trim().ToLowerInvariant() : line;
                if (i <= 0 || !Keys.Contains(key)) { Note.Write("config.ini: not understood: " + line); continue; }
                d[key] = line.Substring(i + 1).Trim().Trim('"');
            }
        }
        catch (Exception e) { Note.Write("config.ini could not be read: " + e.Message); }
        return d;
    }

    static int Number(string text, int none) { int n; return int.TryParse(text, out n) && n > 0 && n < 65536 ? n : none; }

    static void LoadChats(Func<string, string, string> get)
    {
        T3Data = get("t3_data", Path.Combine(Home, @".t3\userdata")).TrimEnd('\\') + "\\";
        HasChats = File.Exists(T3Data + "statev2.sqlite");
        try { var m = Regex.Match(File.ReadAllText(T3Data + "server-runtime.json"), "\"port\"\\s*:\\s*(\\d+)"); if (m.Success) T3Port = Number(m.Groups[1].Value, T3Port); } catch (IOException) { }
        T3Port = Number(get("t3_port", ""), T3Port);
    }

    static void LoadLinux(Func<string, string, string> get)
    {
        string first = "";
        using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Lxss"))
            if (k != null) using (var d = k.OpenSubKey(k.GetValue("DefaultDistribution") as string ?? "-")) if (d != null) first = d.GetValue("DistributionName") as string ?? "";
        Distro = get("linux_distro", first); CiUser = get("ci_user", "");
        // Both end up in a command line.
        if (!Regex.IsMatch(Distro, @"^[\w.-]+$")) Distro = "";
        if (!Regex.IsMatch(CiUser, @"^[a-z_][a-z0-9_-]*$")) CiUser = "";
        HasLinux = Distro != "";
    }

    static void LoadEmulator(Func<string, string, string> get)
    {
        EmulatorTask = get("emulator_task", ""); RelayProcess = get("relay_process", ""); AdbDevice = get("adb_device", AdbDevice);
        AdbPort = Number(get("adb_port", ""), Number(Environment.GetEnvironmentVariable("ANDROID_ADB_SERVER_PORT"), AdbPort));
        string sdk = new[] { Environment.GetEnvironmentVariable("ANDROID_HOME"), Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT"), Path.Combine(Local, @"Android\Sdk") }
            .FirstOrDefault(p => !string.IsNullOrEmpty(p) && File.Exists(Path.Combine(p, @"emulator\emulator.exe")));
        EmulatorRoot = SafeRoot(get("emulator_folder", sdk == null ? "" : Path.Combine(sdk, "emulator")));
        if (EmulatorRoot == "") return;
        if (EmulatorTask != "") { HasEmulator = true; return; }
        string avds = Environment.GetEnvironmentVariable("ANDROID_AVD_HOME"); if (string.IsNullOrEmpty(avds)) avds = Path.Combine(Home, @".android\avd");
        Avd = get("avd", Directory.Exists(avds) ? Directory.GetFiles(avds, "*.ini").Select(Path.GetFileNameWithoutExtension).OrderBy(x => x).FirstOrDefault() ?? "" : "");
        EmulatorExe = EmulatorRoot + "emulator.exe";
        HasEmulator = File.Exists(EmulatorExe) && Regex.IsMatch(Avd, @"^[\w.-]+$");
    }

    // Turning the emulator off ends every program in this folder, so a folder that holds anything else is refused.
    public static string SafeRoot(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathRooted(folder)) return "";
        string root = Path.GetFullPath(folder).TrimEnd('\\') + "\\";
        if (!Directory.Exists(root)) return "";
        var keep = new[] { Environment.SpecialFolder.Windows, Environment.SpecialFolder.System, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.UserProfile }
            .Select(f => Environment.GetFolderPath(f)).Concat(new[] { Path.Combine(Local, "Programs"), AppDomain.CurrentDomain.BaseDirectory });
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";
        if (root.StartsWith(windows, StringComparison.OrdinalIgnoreCase) || keep.Any(p => (p.TrimEnd('\\') + "\\").StartsWith(root, StringComparison.OrdinalIgnoreCase)))
        { Note.Write("emulator_folder is refused, it holds more than the emulator: " + root); return ""; }
        return root;
    }

    static void LoadApps(Func<string, string, string> get)
    {
        Browser = get("browser", DefaultBrowser());
        string wt = Path.Combine(Local, @"Microsoft\WindowsApps\wt.exe"); if (File.Exists(wt)) Terminal = wt;
        string programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var known = new[] {
            new[] { "VS Code", Path.Combine(Local, @"Programs\Microsoft VS Code\Code.exe") }, new[] { "VS Code", Path.Combine(programs, @"Microsoft VS Code\Code.exe") },
            new[] { "Cursor", Path.Combine(Local, @"Programs\cursor\Cursor.exe") }, new[] { "Windsurf", Path.Combine(Local, @"Programs\Windsurf\Windsurf.exe") } };
        string own = get("editor", ""); var hit = known.FirstOrDefault(e => own == "" ? File.Exists(e[1]) : e[1].Equals(own, StringComparison.OrdinalIgnoreCase));
        Editor = own != "" ? own : hit == null ? "" : hit[1]; EditorName = hit != null ? hit[0] : "Editor";
    }

    // Empty when the default browser is a Store app. Windows then picks it when a page is opened.
    static string DefaultBrowser()
    {
        using (var c = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice"))
        {
            string id = c == null ? null : c.GetValue("ProgId") as string; if (string.IsNullOrEmpty(id)) return "";
            using (var k = Registry.ClassesRoot.OpenSubKey(id + @"\shell\open\command"))
            {
                Match m = Regex.Match(k == null ? "" : k.GetValue("") as string ?? "", "^\\s*(?:\"([^\"]+)\"|(\\S+))"); string exe = m.Groups[1].Value + m.Groups[2].Value;
                return File.Exists(exe) ? exe : "";
            }
        }
    }
}
