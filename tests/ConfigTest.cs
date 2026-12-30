using System; using System.Collections.Generic; using System.IO; using System.Linq;
// Reading config.ini, and refusing emulator folders that hold more than the emulator.
static class ConfigTest
{
    static int bad;
    static void Is(string what, object got, object want) { bool ok = Equals(got, want); if (!ok) bad++; Console.WriteLine((ok ? "PASS " : "FAIL ") + what + (ok ? "" : ": got '" + got + "', want '" + want + "'")); }
    static int Main(string[] a)
    {
        string dir = Path.GetFullPath(a[0]).TrimEnd('\\') + "\\"; if (Directory.Exists(dir)) Directory.Delete(dir, true); Directory.CreateDirectory(dir + "emu"); Note.Dir = dir;
        Action<string> set = t =>
        {
            File.WriteAllText(dir + "config.ini", t); Config.FoundChats = Config.FoundLinux = Config.FoundEmulator = false; Config.EmulatorRoot = Config.EmulatorTask = Config.CiUser = ""; Config.AdbPort = 5037; Config.Load(dir);
        };
        set("; note\r\n[x]\r\nADB_PORT = 5039\r\nlinux_distro=Test-1\r\nci_user=runner\r\nemulator_folder=\"" + dir + "emu\"\r\nemulator_task=\\some task\r\nnonsense\r\neditor=C:\\x=y.exe");
        Is("adb port", Config.AdbPort, 5039); Is("distro", Config.Distro, "Test-1"); Is("linux on", Config.HasLinux, true); Is("ci user", Config.CiUser, "runner");
        Is("emulator folder", Config.EmulatorRoot, dir + "emu\\"); Is("emulator on", Config.HasEmulator, true); Is("value with =", Config.Editor, "C:\\x=y.exe");
        Is("bad line is logged", File.ReadAllText(dir + "log.txt").Contains("not understood: nonsense"), true);
        set("hide = linux, Emulator\r\nlinux_distro=Test-1\r\nemulator_folder=" + dir + "emu\r\nemulator_task=t");
        Is("hide linux", Config.HasLinux, false); Is("hide emulator", Config.HasEmulator, false);
        Is("a hidden panel can be turned on", Config.Panels().Any(p => p[0] == "linux"), true); Config.Show("linux", true); Is("turned on", Config.HasLinux, true);
        Is("saving power is on", Config.SavePower, true); set("save_power = off\r\nwork_power = Performance\r\nbattery_power = Silent\r\ngaming_power = nope"); Is("saving power off", Config.SavePower, false); Is("power mode", Config.WorkPower + "/" + Config.BatteryPower + "/" + Config.GamingPower, "performance/silent/"); set("");
        Is("updates are on", Config.Updates, true); set("updates = Off"); Is("updates off", Config.Updates, false);
        set("emulator_folder=" + dir + "emu"); Is("folder without emulator.exe and without a task: no emulator", Config.HasEmulator, false);
        Is("getting memory back is on", Config.FreeMemory, true); set("free_memory = Off"); Is("getting memory back off", Config.FreeMemory, false);
        DateTime noon = new DateTime(2026, 1, 1, 12, 0, 0); Func<long, int, bool> due = (mb, ago) => Memory.Due(mb << 20, Memory.LinuxOver, noon.AddMinutes(-ago), noon, TimeSpan.FromMinutes(10));
        Is("memory: a lot, long ago", due(3000, 11), true); Is("memory: a lot, just tried", due(3000, 9), false); Is("memory: little", due(1000, 99), false); Is("memory: the clock went back", due(3000, -60), true);
        set("linux_distro=a & calc\r\nci_user=x; reboot\r\nadb_port=99999999"); Is("unsafe distro refused", Config.HasLinux, false); Is("unsafe user refused", Config.CiUser, ""); Is("impossible port ignored", Config.AdbPort, 5037);
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        foreach (string f in new[] { "", " ", "emu", "C:\\", "C:", home, home + "\\", Path.GetDirectoryName(home), win, win + "\\System32", "C:\\Program Files", home + "\\AppData", home + "\\AppData\\Local", home + "\\AppData\\Local\\Programs", dir + "missing", win + "\\..\\" })
            Is("refused folder '" + f + "'", Ini.SafeRoot(f), "");
        Directory.CreateDirectory(dir + "code"); set("defender_skip = " + dir + "code\\; \"" + dir + "emu\";" + dir + "CODE;" + dir + "missing;C:\\;C:\\x*;" + home + ";" + home + "\\Downloads;" + home + "\\AppData\\Local\\Temp;C:\\ProgramData;" + win);
        Is("folders that Defender may skip", string.Join("|", Config.SkippedFolders()), dir + "code|" + dir + "emu"); Config.WriteEngineIni(dir + "engine.ini"); Is("engine.ini: those folders", File.ReadAllText(dir + "engine.ini").Contains("defender_skip=" + dir + "code;" + dir + "emu\r\n"), true);
        Config.CodeFolders = () => new List<string> { dir + "code", home, dir + "missing" }; Func<string> skip = () => string.Join("|", Config.SkippedFolders());
        set(""); Config.FoundChats = false; Is("without T3 Code: Defender skips nothing", skip(), ""); Config.FoundChats = true; Is("by itself: the code folders", skip(), dir + "code");
        set("defender_skip = AUTO; " + dir + "emu"); Config.FoundChats = true; Is("the code folders and another one", skip(), dir + "code|" + dir + "emu");
        set(""); Config.WriteEngineIni(dir + "engine.ini"); Is("pausing Defender is off", Config.DefenderPause || File.ReadAllText(dir + "engine.ini").Contains("defender_pause"), false); set("defender_pause = yes"); Is("pausing Defender: only 'on' counts", Config.DefenderPause, false);
        set("defender_pause = On"); Config.WriteEngineIni(dir + "engine.ini"); Is("engine.ini: pausing Defender", File.ReadAllLines(dir + "engine.ini").Contains("defender_pause=1"), true);
        set("defender_skip = Off"); Config.FoundChats = true; Is("Defender skips nothing", skip(), ""); Config.CodeFolders = () => new List<string>(); set("");
        set("t3_task=\\t\r\nlinux_task=\\w\r\nlinux_distro=Test-1\r\nlinux_services=ssh; reboot\r\nemulator_folder=" + dir + "emu\r\nemulator_task=\\e"); Config.FoundChats = true; Config.T3Data = dir + "t3\\userdata\\"; Config.WriteEngineIni(dir + "engine.ini");
        string eng = File.ReadAllText(dir + "engine.ini"); Is("engine.ini: tools", eng.Contains("t3_task=\\t\r\nt3_folder=" + dir + "t3\r\n") && eng.Contains("linux_task=\\w") && eng.Contains("emulator_folder=" + dir + "emu\\"), true); Is("engine.ini: unsafe services refused", eng.Contains("reboot"), false);
        Config.FoundChats = Config.FoundLinux = Config.FoundEmulator = false; Config.WriteEngineIni(dir + "engine.ini"); Is("engine.ini: tools that are not here are left alone", File.ReadAllLines(dir + "engine.ini").Length, 2);
        Config.EmulatorRoot = ""; Config.EmulatorTask = ""; Is("no folder: nothing is stopped", EmulatorSwitch.Stop(), true);
        var ci = new Snap(); Linux.Parse("job\t60\tme/app\tTest \\\"a\\\" \\u00e9\tRun tests\njob\t300\tme/api\tBuild\t\njob\t1\t\t\t\nother\t0\n", ci);
        Is("CI jobs, oldest first", string.Join("|", ci.Jobs.ConvertAll(j => j.Repo + ":" + j.Name + ":" + j.Step)), "api:Build:|app:Test \"a\" \u00e9:Run tests|:Starting:"); Is("CI job count", ci.CiJobs, 3);
        Linux.Parse("job\t60\tme/app", ci); Is("a cut-off answer is ignored", ci.Jobs.Count, 3); Linux.Parse("other\t2\n", ci); Is("no runner, but other CI work", ci.Jobs.Count + "/" + ci.CiJobs, "0/2");
        // search
        Func<string, string, int> m = (name, typed) => Dashboard.Match_(name, "task manager", typed);
        Is("search: the start of the name counts most", m("Edge", "ed") > m("Microsoft Edge", "ed") && m("Microsoft Edge", "ed") > m("OneDrive edited", "drive") && m("Reduced", "ed") > 0, true);
        Is("search: every word has to match", m("Visual Studio Code", "code vis") > 0 && m("Visual Studio Code", "code x") == 0, true); Is("search: other names, any case", m("Tasks", "MANAGER") > 0, true); Is("search: signs are plain text", m("C++ (x64)", "c++ (") > 0 && m("abc", ".*") == 0, true);
        Is("search: the start of a later word", m("Old Tool, tool", "tool") > m("Oldtool", "tool"), true);
        // names and pictures from other programs
        Is("a name without surprises", Words.Clean("a\r\nb\tc\u202Egnp.exe") + "|" + Words.Clean(new string('x', 5000)).Length + "|" + Words.Clean(null) + "|" + Words.Clean(new string('x', 199) + "\U0001F600").Length, "a b cgnp.exe|200||199");
        string self = System.Reflection.Assembly.GetExecutingAssembly().Location; Is("a picture from this PC", Dashboard.IconFile(self + ",0", ""), self); Is("the program itself, when there is no other", Dashboard.IconFile(",0", self), self);
        foreach (string far in new[] { @"\\server\share\a.exe", "//server/share/a.exe", @"\\?\UNC\server\share\a.ico,3", @"\\.\pipe\a.exe", "a.exe", @"C:a.exe" }) Is("no picture from " + far, Dashboard.IconFile(far, far), "");
        var past = new Past(); for (int i = 0; i < 100; i++) past.Add(i); Is("the last 90 numbers", past.Count + "/" + past.ToArray()[0] + "/" + past.ToArray()[89] + "/" + past.Average(2), "90/10/99/98.5");
        // the picture of the emulator
        var px = new byte[16 + 7 * 5 * 4]; for (int i = 16; i < px.Length; i += 4) { px[i] = 200; px[i + 1] = 100; px[i + 2] = 50; px[i + 3] = 255; } Is("one color stays that color in every size", new[] { "7x5", "3x2", "1x1", "6x5", "7x1" }.All(q => Adb.Shrink(px, 16, 7, 5, q[0] - '0', q[2] - '0').All(v => v == unchecked((int)0xFFC86432))), true);
        // weekly limits
        Func<string, string, string> acc = (on, w) => "{\"displayName\":\"Claude\",\"driver\":\"claudeAgent\",\"enabled\":" + on + ",\"usageLimits\":{\"checkedAt\":\"" + DateTime.UtcNow.ToString("o") + "\",\"windows\":[" + w + "]}}";
        Func<string, string, string, string> win_ = (kind, label, used) => "{\"kind\":\"" + kind + "\",\"label\":\"" + label + "\",\"usedPercent\":" + used + ",\"resetsAt\":\"2026-12-29T00:00:00.000Z\"}";
        Limit li = Limits.Parse(acc("true", win_("session", "Session", "90") + "," + win_("weekly", "Other weekly", "5") + "," + win_("weekly", "Weekly", "52.5")));
        foreach (string dr in new[] { "claudeAgent", "codex", "antigravity", "grok", "cursor", "opencode", "kiro" }) { var lp = (System.Drawing.Drawing2D.GraphicsPath)Logo.Of(dr).Clone(); lp.Flatten(null, 0.05f); var lb = lp.GetBounds(); Is("logo of " + dr, lb.Left >= -0.1 && lb.Top >= -0.1 && lb.Right <= 24.1 && lb.Bottom <= 24.1 && lb.Height > 15, true); }
        Is("no logo", Logo.Of("other"), null); Is("driver", li.Driver, "claudeAgent"); Is("weekly limit", li.Name + "/" + li.Used.ToString(System.Globalization.CultureInfo.InvariantCulture) + "/" + li.Extra + "/" + li.ExtraUsed + "/" + li.Resets.ToString("yyyy-MM-dd HH") + li.Resets.Kind, "Claude/52.5/Other/5/2026-12-29 00Utc");
        Is("an account with only a monthly limit", Limits.Parse(acc("true", win_("monthly", "Monthly", "7"))).Monthly, true);
        Is("an account that is off", Limits.Parse(acc("false", win_("weekly", "Weekly", "5"))), null); Is("only a session limit", Limits.Parse(acc("true", win_("session", "Session", "5"))), null); Is("no limits known", Limits.Parse("{\"enabled\":true}"), null);
        Directory.CreateDirectory(dir + "caches"); File.WriteAllText(dir + "caches\\a.json", acc("true", win_("weekly", "Weekly", "5"))); File.WriteAllText(dir + "caches\\b.json", "{\"enab"); File.WriteAllText(dir + "caches\\c.json", "[1]");
        Is("damaged files are skipped", Limits.Read(dir + "caches").Count, 1); Is("no folder: no limits", Limits.Read(dir + "none").Count, 0);
        // colors
        set(""); Is("default background", Look.Hex(Look.Now.Bg), "#0D0F12"); Is("default accent", Look.Hex(Look.Now.Accent), "#00CC6A");
        set("theme = Paper\r\naccent=blue\r\nbackground=#FFFFFF\r\ntext=nope"); Is("theme", Config.Theme, "paper"); Is("accent", Look.Now.AccentId, "blue"); Is("own background", Look.Hex(Look.Now.Bg), "#FFFFFF"); Is("bad color ignored", Config.TextColor, "");
        set("theme=nope"); Is("unknown theme ignored", Config.Theme, "");
        Is("unreadable text is replaced", Look.Hex(Look.Make("dark", "", "#777777", "#787878").Ink), "#000000");
        foreach (var t in Look.Themes) foreach (string c in Look.Accents.Select(x => x.Id).Concat(new[] { "#000000", "#FFFFFF", "#808080", "#FFFF00" })) foreach (string b in new[] { "", "#000000", "#808080", "#FFFFFF" })
        {
            Look l = Look.Make(t.Id, c, b, "");
            bool ok = new[] { l.Ink, l.Dim, l.Amber, l.Red }.All(x => Look.Contrast(x, l.Bg) >= 4.5) && Look.Contrast(l.Dim, l.Panel) >= Math.Min(4.5, Look.Contrast(l.Ink, l.Panel)) && Look.Contrast(l.Accent, l.Bg) >= 3 && Look.Contrast(l.OnAccent, l.Accent) >= 4 && Look.Contrast(l.OnRed, l.Red) >= 4;
            if (!ok) Is("readable: " + t.Id + " " + c + " " + b, false, true);
        }
        // saving
        string ini = dir + "config.ini"; set("; my note\r\nHide = linux, later\r\nadb_port=5039\r\nhide=linux, later"); Config.Save(dir, "hide", Config.Show("meters", false), "theme", "light", "accent", "");
        Is("saving keeps the rest", File.ReadAllText(ini), "; my note\r\nhide = linux, later, meters\r\nadb_port=5039\r\ntheme = light\r\n");
        Config.Load(dir); Is("saved panel is off", Config.Shown("meters"), false); Is("saved theme", Config.Theme, "light");
        Config.Save(dir, "hide", "", "theme", ""); Is("empty values are removed", File.ReadAllText(ini), "; my note\r\nadb_port=5039\r\n");
        File.Delete(ini); Config.Save(dir, "theme", "plum"); Is("a new file is made", File.ReadAllText(ini), "theme = plum\r\n");
        var old = new byte[] { 59, 0xE9, 13, 10 }; File.WriteAllBytes(ini, old); bool refused = false; try { Config.Save(dir, "theme", "plum"); } catch (Exception) { refused = true; }
        Is("a file in another encoding is not damaged", refused && File.ReadAllBytes(ini).SequenceEqual(old), true);
        Console.WriteLine(bad == 0 ? "PASS" : "FAIL"); return bad;
    }
}
