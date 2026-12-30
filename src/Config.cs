using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

// Finds out what this PC has. Everything can be set by hand in %LOCALAPPDATA%\WorkMode\config.ini, and nothing has to be.
static class Config
{
    // Tools on this PC. One that is not found is left out of the screen.
    public static bool FoundChats, FoundLinux, FoundEmulator, FoundGaming;
    // Panels the user turned off. The list is replaced, never changed, because the background thread reads it too.
    static volatile List<string> hidden = new List<string>();
    public static bool Shown(string panel) { return !hidden.Contains(panel); }
    public static bool HasChats { get { return FoundChats && Shown("chats"); } }
    public static bool HasLimits { get { return FoundChats && Shown("limits"); } }
    public static bool HasLinux { get { return FoundLinux && Shown("linux"); } }
    public static bool HasEmulator { get { return FoundEmulator && Shown("emulator"); } }
    public static bool HasGaming { get { return FoundGaming && Shown("gaming"); } }
    // Colors as in config.ini. Empty: the theme decides.
    public static string Theme = "", Accent = "", Background = "", TextColor = "";

    // Every panel that can be turned on and off here: its name in config.ini and on the screen.
    public static List<string[]> Panels()
    {
        var l = new List<string[]> { new[] { "meters", "CPU, memory and disk" }, new[] { "memory", "Apps using the most memory" }, new[] { "windows", "Open windows" } };
        if (FoundChats) { l.Add(new[] { "chats", "T3 Code chats" }); l.Add(new[] { "limits", "Weekly usage of AI accounts" }); } if (FoundLinux) l.Add(new[] { "linux", "Linux" });
        if (FoundEmulator) l.Add(new[] { "emulator", "Android emulator" }); if (FoundGaming) l.Add(new[] { "gaming", "Gaming mode" });
        return l;
    }

    public static bool Updates = true, FreeMemory = true;
    public static string T3Data = "";
    public static int T3Port = 3773;
    public static string Browser = "", Editor = "", EditorName = "", Terminal = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
    public static string Distro = "", CiUser = "";
    public static string EmulatorRoot = "", EmulatorTask = "", EmulatorExe = "", Avd = "", AdbDevice = "emulator-5554", RelayProcess = "";
    public static int AdbPort = 5037;
    // Gaming mode: the engine that stops the coding tools. Set up by gaming-mode.ps1, in a folder that only admins can change.
    public static readonly string EngineRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"WorkMode\");
    public static string DataDir = EngineRoot + "data"; // the state file, read only
    public static string LinuxTask = "", LinuxServices = "", GameFolders = "";
    public static int AutoOffMinutes = 30;
    public static bool SavePower = true; public static string WorkPower = "", BatteryPower = "", GamingPower = "";
    // Folders that Windows Defender skips in Work mode: "auto" stands for the code folders that T3 Code knows, "off" for none.
    public static bool DefenderPause; // stop scanning new files while Work mode runs. Only on when the user asks for it
    public static string DefenderSkip = "auto"; public static Func<List<string>> CodeFolders = () => new List<string>();
    // Looking through the scheduled tasks takes half a second, so that happens when somebody asks. The dashboard asks early, in the background.
    static Lazy<string> t3Task = new Lazy<string>(() => "");
    public static string T3Task { get { return t3Task.Value; } }
    // T3 Code is only stopped when a scheduled task can start it again.
    public static bool StopsChats { get { return FoundChats && T3Task != ""; } }

    static readonly string[] Keys = { "hide", "theme", "accent", "background", "text", "t3_data", "t3_port", "browser", "editor", "linux_distro", "ci_user", "emulator_folder", "emulator_task", "avd", "adb_port", "adb_device", "relay_process", "t3_task", "linux_task", "linux_services", "auto_off_minutes", "game_folders", "free_memory", "updates", "save_power", "work_power", "battery_power", "gaming_power", "defender_skip", "defender_pause" };
    static string Home { get { return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); } }
    static string Local { get { return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData); } }

    public static void Load(string dir)
    {
        var set = Ini.Read(Path.Combine(dir, "config.ini"), Keys);
        Func<string, string, string> get = (key, none) => { string v; return set.TryGetValue(key, out v) && v != "" ? Environment.ExpandEnvironmentVariables(v) : none; };
        hidden = get("hide", "").ToLowerInvariant().Split(',').Select(x => x.Trim()).Where(x => x != "").Distinct().ToList();
        Color c;
        Func<string, string[], bool, string> look = (key, names, free) =>
        {
            string v = get(key, "").ToLowerInvariant(); if (v == "" || names.Contains(v) || free && Look.Parse(v, out c)) return v;
            Note.Write("config.ini: " + key + " is not known: " + v); return "";
        };
        Theme = look("theme", Look.Themes.Select(x => x.Id).ToArray(), false); Accent = look("accent", Look.Accents.Select(x => x.Id).ToArray(), true);
        Background = look("background", new string[0], true); TextColor = look("text", new string[0], true); UseLook();
        Updates = !get("updates", "on").Equals("off", StringComparison.OrdinalIgnoreCase);
        FreeMemory = !get("free_memory", "on").Equals("off", StringComparison.OrdinalIgnoreCase);
        // One part that cannot be read must not keep the others from showing.
        Part("chats", () => LoadChats(get));
        Part("linux", () => LoadLinux(get));
        Part("emulator", () => LoadEmulator(get));
        Part("gaming", () =>
        {
            FoundGaming = File.Exists(EngineRoot + "WorkModeEngine.exe"); GameFolders = get("game_folders", ""); AutoOffMinutes = Number(get("auto_off_minutes", ""), AutoOffMinutes);
            SavePower = !get("save_power", "on").Equals("off", StringComparison.OrdinalIgnoreCase);
            Func<string, string> power = key => { string v = get(key, "").ToLowerInvariant(); if (v == "" || v == "silent" || v == "performance" || v == "turbo") return v; Note.Write("config.ini: " + key + " is not known: " + v); return ""; };
            WorkPower = power("work_power"); BatteryPower = power("battery_power"); GamingPower = power("gaming_power");
            DefenderSkip = get("defender_skip", "auto"); DefenderPause = get("defender_pause", "off").Equals("on", StringComparison.OrdinalIgnoreCase);
        });
        Part("apps", () => LoadApps(get));
        Note.Write("found: " + Found());
    }

    public static void UseLook() { Look.Now = Look.Make(Theme, Accent, Background, TextColor); }

    // Names that this version does not know stay in the list.
    public static string Show(string panel, bool on)
    {
        var l = hidden.Where(x => x != panel).ToList(); if (!on) l.Add(panel);
        hidden = l; return string.Join(", ", l);
    }

    // Changes these lines of config.ini and keeps everything else in it, also notes. An empty value removes the line.
    public static void Save(string dir, params string[] keysAndValues)
    {
        Directory.CreateDirectory(dir); string file = Path.Combine(dir, "config.ini"); var lines = new List<string>(); Encoding enc = new UTF8Encoding(false, true); // strict: a file in another encoding is left alone, not damaged
        if (File.Exists(file)) using (var r = new StreamReader(file, enc, true)) { string x; while ((x = r.ReadLine()) != null) lines.Add(x); enc = r.CurrentEncoding; }
        for (int n = 0; n < keysAndValues.Length; n += 2)
        {
            string key = keysAndValues[n], value = keysAndValues[n + 1]; Predicate<string> mine = x => Regex.IsMatch(x, @"^\s*" + key + @"\s*=", RegexOptions.IgnoreCase);
            int at = lines.FindIndex(mine); lines.RemoveAll(mine);
            if (value != "") lines.Insert(at < 0 ? lines.Count : at, key + " = " + value);
        }
        string temp = file + ".new"; File.WriteAllLines(temp, lines, enc);
        if (File.Exists(file)) File.Replace(temp, file, null); else File.Move(temp, file);
    }

    static void Part(string name, Action load)
    {
        try { load(); } catch (Exception e) { Note.Write("looking for " + name + ": " + e.Message); }
    }

    public static string Found()
    {
        var l = new List<string>();
        if (HasChats) l.Add("T3 Code"); if (HasLinux) l.Add("Linux (WSL)"); if (HasEmulator) l.Add("Android emulator"); if (HasGaming) l.Add("Gaming mode"); if (Editor != "") l.Add(EditorName);
        return string.Join(", ", l);
    }

    static int Number(string text, int none) { int n; return int.TryParse(text, out n) && n > 0 && n < 65536 ? n : none; }

    static void LoadChats(Func<string, string, string> get)
    {
        T3Data = get("t3_data", Path.Combine(Home, @".t3\userdata")).TrimEnd('\\') + "\\";
        FoundChats = File.Exists(T3Data + "statev2.sqlite");
        try { var m = Regex.Match(File.ReadAllText(T3Data + "server-runtime.json"), "\"port\"\\s*:\\s*(\\d+)"); if (m.Success) T3Port = Number(m.Groups[1].Value, T3Port); } catch (IOException) { }
        T3Port = Number(get("t3_port", ""), T3Port);
        string own = get("t3_task", "");
        t3Task = new Lazy<string>(() => { if (own != "" || !FoundChats) return own; try { return Sched.Named("t3code-"); } catch (Exception e) { Note.Write("looking for the T3 Code task: " + e.Message); return ""; } });
    }

    static void LoadLinux(Func<string, string, string> get)
    {
        string first = "";
        using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Lxss"))
            if (k != null) using (var d = k.OpenSubKey(k.GetValue("DefaultDistribution") as string ?? "-")) if (d != null) first = d.GetValue("DistributionName") as string ?? "";
        Distro = get("linux_distro", first); CiUser = get("ci_user", ""); LinuxTask = get("linux_task", ""); LinuxServices = get("linux_services", "");
        // Both end up in a command line.
        if (!Regex.IsMatch(Distro, @"^[\w.-]+$")) Distro = "";
        if (!Regex.IsMatch(CiUser, @"^[a-z_][a-z0-9_-]*$")) CiUser = "";
        if (!Regex.IsMatch(LinuxServices, @"^[\w@. -]*$")) LinuxServices = "";
        FoundLinux = Distro != "";
    }

    static void LoadEmulator(Func<string, string, string> get)
    {
        EmulatorTask = get("emulator_task", ""); RelayProcess = get("relay_process", ""); AdbDevice = get("adb_device", AdbDevice);
        AdbPort = Number(get("adb_port", ""), Number(Environment.GetEnvironmentVariable("ANDROID_ADB_SERVER_PORT"), AdbPort));
        string sdk = new[] { Environment.GetEnvironmentVariable("ANDROID_HOME"), Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT"), Path.Combine(Local, @"Android\Sdk") }
            .FirstOrDefault(p => !string.IsNullOrEmpty(p) && File.Exists(Path.Combine(p, @"emulator\emulator.exe")));
        EmulatorRoot = Ini.SafeRoot(get("emulator_folder", sdk == null ? "" : Path.Combine(sdk, "emulator")));
        if (EmulatorRoot == "") return;
        if (EmulatorTask != "") { FoundEmulator = true; return; }
        string avds = Environment.GetEnvironmentVariable("ANDROID_AVD_HOME"); if (string.IsNullOrEmpty(avds)) avds = Path.Combine(Home, @".android\avd");
        Avd = get("avd", Directory.Exists(avds) ? Directory.GetFiles(avds, "*.ini").Select(Path.GetFileNameWithoutExtension).OrderBy(x => x).FirstOrDefault() ?? "" : "");
        EmulatorExe = EmulatorRoot + "emulator.exe";
        FoundEmulator = File.Exists(EmulatorExe) && Regex.IsMatch(Avd, @"^[\w.-]+$");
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

    public static List<string> SkippedFolders()
    {
        if (DefenderSkip.Equals("off", StringComparison.OrdinalIgnoreCase)) return new List<string>();
        var all = new List<string>();
        foreach (string x in DefenderSkip.Split(';'))
            if (!x.Trim().Equals("auto", StringComparison.OrdinalIgnoreCase)) all.Add(x);
            else if (FoundChats) try { all.AddRange(CodeFolders()); } catch (Exception e) { Note.Write("looking for code folders: " + e.Message); }
        return Ini.SkipFolders(string.Join(";", all));
    }

    // What Gaming mode stops. gaming-mode.ps1 copies this next to the engine, which never reads the user's own files.
    public static void WriteEngineIni(string file)
    {
        var l = new List<string> { "; Written by gaming-mode.ps1. To change it, edit config.ini and run gaming-mode.ps1 again.", "keep=" + Note.Dir };
        if (StopsChats) { l.Add("t3_task=" + T3Task); l.Add("t3_folder=" + Path.GetDirectoryName(T3Data.TrimEnd('\\'))); }
        if (FoundLinux) { l.Add("stop_linux=1"); l.Add("linux_distro=" + Distro); l.Add("linux_task=" + LinuxTask); l.Add("linux_services=" + LinuxServices); }
        if (FoundEmulator) { l.Add("emulator_task=" + EmulatorTask); l.Add("emulator_folder=" + EmulatorRoot); }
        if (WorkPower != "") l.Add("work_power=" + WorkPower); if (BatteryPower != "") l.Add("battery_power=" + BatteryPower); if (GamingPower != "") l.Add("gaming_power=" + GamingPower);
        var skip = SkippedFolders(); if (skip.Count > 0) l.Add("defender_skip=" + string.Join(";", skip));
        if (DefenderPause) l.Add("defender_pause=1");
        File.WriteAllLines(file, l);
    }
}
