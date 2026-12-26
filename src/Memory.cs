using System; using System.Diagnostics; using System.IO; using System.Threading.Tasks;
// Linux and Windows Defender keep memory that they no longer use. Work mode asks for it back while they hold a lot of it.
static class Memory
{
    const long MB = 1L << 20; public const long LinuxOver = 1536 * MB, DefenderOver = 800 * MB;
    static DateTime linuxAt, defenderAt; static Task busy;

    // After a try, whether it helped or not, the next one waits.
    public static bool Due(long bytes, long over, DateTime last, DateTime now, TimeSpan wait) { return bytes > over && (now - last > wait || now < last); }

    // Called every few seconds. At most one of the two runs at a time, on the side.
    public static void Step(long linux, long defender, bool battery)
    {
        if (!Config.FreeMemory || busy != null && !busy.IsCompleted) return; DateTime now = DateTime.UtcNow;
        if (Config.HasLinux && Due(linux, LinuxOver, linuxAt, now, TimeSpan.FromMinutes(10))) { linuxAt = now; busy = Task.Run(() => Try("Linux", () => FreeLinux(linux))); }
        else if (!battery && Due(defender, DefenderOver, defenderAt, now, TimeSpan.FromHours(3))) { defenderAt = now; busy = Task.Run(() => Try("Windows Defender", RefreshDefender)); }
    }
    static void Try(string what, Action a) { try { a(); } catch (Exception e) { Note.Write("memory, " + what + ": " + e.Message); } }

    // Linux gives free memory back to Windows only in whole blocks of 128 KB. Small files in its cache leave gaps that are too small for that,
    // so this empties the cache and moves what is left together. Nothing is lost, but files are read from the disk again, so it leaves a Linux that is working alone.
    public static string Script(long held)
    {
        return "\nread load rest < /proc/loadavg\ncase $load in 0.*) ;; *) echo busy; exit;; esac\n" +
            "used=$(awk '/^MemTotal:/{t=$2} /^MemAvailable:/{a=$2} END{print t-a}' /proc/meminfo)\n" +
            "[ $((" + held / 1024 + " - used)) -gt 786432 ] || { echo in use; exit; }\n" +
            "echo 3 > /proc/sys/vm/drop_caches && echo 1 > /proc/sys/vm/compact_memory && echo freed\n";
    }
    public static string FreeLinux(long held)
    {
        string said = Run(Path.Combine(Environment.SystemDirectory, "wsl.exe"), "-d " + Config.Distro + " -u root -- sh", Script(held), 30).Trim();
        if (said != "busy" && said != "in use") Note.Write("memory, Linux held " + held / MB + " MB: " + (said == "" ? "no answer" : said)); return said;
    }

    // Defender grows for days. It lets go of that when it loads new virus definitions, so this looks for them. That needs no admin rights and scans nothing.
    static void RefreshDefender()
    {
        string exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Windows Defender\MpCmdRun.exe"); if (!File.Exists(exe)) return;
        Run(exe, "-SignatureUpdate", "", 300); Note.Write("memory, Windows Defender: looked for new virus definitions");
    }

    static string Run(string exe, string args, string input, int seconds)
    {
        using (Process p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true }))
        {
            var said = p.StandardOutput.ReadToEndAsync(); p.StandardInput.Write(input); p.StandardInput.Close();
            if (p.WaitForExit(seconds * 1000)) return said.Wait(2000) ? said.Result : "";
            try { p.Kill(); } catch (Exception) { } throw new TimeoutException("no answer after " + seconds + " seconds");
        }
    }
}
