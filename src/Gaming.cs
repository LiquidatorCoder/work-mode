using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

// Finds a running game by the folder its program is in.
static class Games
{
    static readonly HashSet<string> NotGames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    { "ScreenPlay", "wallpaper_engine", "Steamworks Shared", "Steam Controller Configs", "Launcher", "DirectXRedist", "Epic Online Services" };
    static readonly string[] HelperPrefixes = { "UnityCrashHandler", "CrashReportClient", "crashpad_handler" };

    [DllImport("psapi.dll")] static extern bool EnumProcesses(int[] pids, int size, out int needed);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder name, ref int size);

    // Folders whose subfolders are games: the Steam libraries and Epic's default folder.
    public static List<string> Roots(IEnumerable<string> extra)
    {
        var r = new List<string> { @"C:\Program Files (x86)\Steam\steamapps\common", @"C:\Program Files\Epic Games" };
        try
        {
            string vdf = File.ReadAllText(@"C:\Program Files (x86)\Steam\steamapps\libraryfolders.vdf");
            foreach (Match m in Regex.Matches(vdf, "\"path\"\\s+\"([^\"]+)\""))
                r.Add(Path.Combine(m.Groups[1].Value.Replace(@"\\", @"\"), @"steamapps\common"));
        }
        catch (Exception) { }
        try
        {
            foreach (string f in Directory.GetFiles(@"C:\ProgramData\Epic\EpicGamesLauncher\Data\Manifests", "*.item"))
            {
                Match m = Regex.Match(File.ReadAllText(f), "\"InstallLocation\":\\s*\"([^\"]+)\"");
                if (m.Success) r.Add(Path.GetDirectoryName(m.Groups[1].Value.Replace(@"\\", @"\").Replace('/', '\\').TrimEnd('\\')));
            }
        }
        catch (Exception) { }
        if (extra != null) r.AddRange(extra);
        // A game installed straight on a drive would make the whole drive count as games.
        return r.Where(x => !string.IsNullOrEmpty(x) && x.TrimEnd('\\').Length > 3)
            .Select(x => x.TrimEnd('\\') + @"\").Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    // Name of the game that this program belongs to, or null.
    public static string GameOf(string exe, List<string> roots)
    {
        foreach (string root in roots)
        {
            if (!exe.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
            string rest = exe.Substring(root.Length);
            int i = rest.IndexOf('\\');
            if (i <= 0) continue;
            string folder = rest.Substring(0, i), file = Path.GetFileName(rest);
            if (NotGames.Contains(folder) || HelperPrefixes.Any(h => file.StartsWith(h, StringComparison.OrdinalIgnoreCase))) continue;
            return folder;
        }
        return null;
    }

    public static string Running(List<string> roots)
    {
        var pids = new int[4096];
        int bytes;
        if (!EnumProcesses(pids, pids.Length * 4, out bytes)) return null;
        var sb = new StringBuilder(1024);
        for (int i = 0; i < bytes / 4; i++)
        {
            IntPtr h = OpenProcess(0x1000, false, pids[i]); // limited query: also works for protected and elevated games
            if (h == IntPtr.Zero) continue;
            int n = sb.Capacity;
            bool ok = QueryFullProcessImageName(h, 0, sb, ref n);
            CloseHandle(h);
            string g = ok ? GameOf(sb.ToString(0, n), roots) : null;
            if (g != null) return g;
        }
        return null;
    }
}

// Decides when to switch off: some minutes after the last game closed, and only if a game was seen at all.
class AutoOff
{
    public string Session = "";
    public bool Seen;
    DateTime lastSeen, lastTick;

    public int MinutesLeft(DateTime now, int minutes) { return Math.Max(1, (int)Math.Ceiling(minutes - (now - lastSeen).TotalMinutes)); }

    public bool Tick(DateTime now, string session, bool gameRunning, bool enabled, int minutes)
    {
        if (session != Session) { Session = session; Seen = false; }
        // After sleep, a restart or a clock change the count starts again, so the PC never switches off right at wake-up.
        bool gap = now - lastTick > TimeSpan.FromMinutes(2) || now < lastTick;
        lastTick = now;
        if (gameRunning) Seen = true;
        if (gameRunning || gap || !enabled) lastSeen = now;
        if (gameRunning || !enabled || !Seen || now - lastSeen < TimeSpan.FromMinutes(minutes)) return false;
        lastSeen = now; // if switching off fails, try again after another full wait
        return true;
    }
}

// Remembers across restarts whether a game was seen, and whether the automatic switch back is wanted.
class GameWatch
{
    readonly AutoOff rule = new AutoOff(); DateTime next; bool enabled = true;
    public string Game;
    static string File_ { get { return Path.Combine(Note.Dir, "games.txt"); } }

    public GameWatch()
    {
        try { string[] l = File.ReadAllLines(File_); enabled = l[0] == "1"; rule.Session = l[1]; rule.Seen = l[2] == "1"; } catch (Exception) { }
    }
    void Save() { try { File.WriteAllLines(File_, new[] { enabled ? "1" : "0", rule.Session, rule.Seen ? "1" : "0" }); } catch (Exception e) { Note.Write("games.txt: " + e.Message); } }
    public bool Enabled { get { return enabled; } set { enabled = value; Save(); } }

    // Called every second while Gaming mode is on. True when it is time to switch back.
    public bool Tick(string session)
    {
        if (DateTime.Now < next) return false;
        next = DateTime.Now.AddSeconds(15);
        string g = Games.Running(Games.Roots(Config.GameFolders.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries)));
        if (g != Game) Note.Write(g != null ? "game running: " + g : "game closed: " + Game);
        Game = g; string old = rule.Session; bool seen = rule.Seen;
        bool off = rule.Tick(DateTime.Now, session, g != null, enabled, Config.AutoOffMinutes);
        if (old != rule.Session || seen != rule.Seen) Save();
        return off;
    }
    public void Reset() { Game = null; next = DateTime.MinValue; }
    public string Status(string session)
    {
        return Game != null ? "playing " + Game : enabled && rule.Seen && rule.Session == session ? "back in " + rule.MinutesLeft(DateTime.Now, Config.AutoOffMinutes) + " min" : "ready to play";
    }
}
