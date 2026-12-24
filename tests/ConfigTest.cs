using System; using System.IO;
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
            File.WriteAllText(dir + "config.ini", t); Config.HasChats = Config.HasLinux = Config.HasEmulator = false; Config.EmulatorRoot = Config.EmulatorTask = Config.CiUser = ""; Config.AdbPort = 5037; Config.Load(dir);
        };
        set("; note\r\n[x]\r\nADB_PORT = 5039\r\nlinux_distro=Test-1\r\nci_user=runner\r\nemulator_folder=\"" + dir + "emu\"\r\nemulator_task=\\some task\r\nnonsense\r\neditor=C:\\x=y.exe");
        Is("adb port", Config.AdbPort, 5039); Is("distro", Config.Distro, "Test-1"); Is("linux on", Config.HasLinux, true); Is("ci user", Config.CiUser, "runner");
        Is("emulator folder", Config.EmulatorRoot, dir + "emu\\"); Is("emulator on", Config.HasEmulator, true); Is("value with =", Config.Editor, "C:\\x=y.exe");
        Is("bad line is logged", File.ReadAllText(dir + "log.txt").Contains("not understood: nonsense"), true);
        set("hide = linux, Emulator\r\nlinux_distro=Test-1\r\nemulator_folder=" + dir + "emu\r\nemulator_task=t");
        Is("hide linux", Config.HasLinux, false); Is("hide emulator", Config.HasEmulator, false);
        Is("updates are on", Config.Updates, true); set("updates = Off"); Is("updates off", Config.Updates, false);
        set("emulator_folder=" + dir + "emu"); Is("folder without emulator.exe and without a task: no emulator", Config.HasEmulator, false);
        set("linux_distro=a & calc\r\nci_user=x; reboot\r\nadb_port=99999999"); Is("unsafe distro refused", Config.HasLinux, false); Is("unsafe user refused", Config.CiUser, ""); Is("impossible port ignored", Config.AdbPort, 5037);
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        foreach (string f in new[] { "", " ", "emu", "C:\\", "C:", home, home + "\\", Path.GetDirectoryName(home), win, win + "\\System32", "C:\\Program Files", home + "\\AppData", home + "\\AppData\\Local", home + "\\AppData\\Local\\Programs", dir + "missing", win + "\\..\\" })
            Is("refused folder '" + f + "'", Config.SafeRoot(f), "");
        Config.EmulatorRoot = ""; Config.EmulatorTask = ""; Is("no folder: nothing is stopped", EmulatorSwitch.Stop(), true);
        Console.WriteLine(bad == 0 ? "PASS" : "FAIL"); return bad;
    }
}
