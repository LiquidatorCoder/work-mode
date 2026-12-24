using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

// Gets new releases from GitHub and puts them in place of the installed copy. The dashboard decides when.
static class Updater
{
    public static string Site = "https://github.com/LiquidatorCoder/work-mode/releases";
    public static Version Current = Three(Assembly.GetExecutingAssembly().GetName().Version);
    public static Version Staged; // downloaded and checked, waits to be installed
    static Version bad;           // did not start here; not tried again until the next start

    static string Exe { get { return Path.Combine(Note.Dir, "WorkMode.exe"); } }
    static string Old { get { return Path.Combine(Note.Dir, "WorkMode.old.exe"); } }
    static string Temp { get { return Path.Combine(Note.Dir, "update"); } }
    public static string New { get { return Path.Combine(Temp, "WorkMode.exe"); } }
    static readonly string[] Scripts = { "uninstall.ps1", "allow-emulator-task.ps1", "gaming-mode.ps1", "failsafe.ps1", "WorkModeEngine.exe" };

    static Version Three(Version v) { return new Version(v.Major, v.Minor, v.Build); }

    // Only the installed copy of a release. Who built Work mode from source (0.0.0) keeps that build.
    public static bool Released { get { return Current > new Version(0, 0, 0) && Application.ExecutablePath.Equals(Exe, StringComparison.OrdinalIgnoreCase); } }
    public static bool Possible { get { return Config.Updates && Released; } } // by itself

    // Asks the website, not the API: that one refuses after 60 questions an hour from one network. Null when there is no release.
    static Version Latest()
    {
        var q = (HttpWebRequest)WebRequest.Create(Site + "/latest"); q.Method = "HEAD"; q.AllowAutoRedirect = false; q.Timeout = 30000;
        using (WebResponse r = q.GetResponse())
        {
            Match m = Regex.Match(r.Headers["Location"] ?? "", @"/releases/tag/v(\d{1,6}\.\d{1,6}\.\d{1,6})$");
            return m.Success ? new Version(m.Groups[1].Value) : null;
        }
    }

    // Downloads the newest release if it is newer than this one. Changes nothing outside the "update" folder.
    // By hand, a version that did not start before gets another chance, and no answer is an error instead of "nothing new".
    public static bool Fetch(bool byHand = false)
    {
        if (byHand) bad = null;
        try { File.Delete(Old); } catch (Exception) { } // left by the update before
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        Version v = Latest(); if (v == null && byHand) throw new InvalidDataException("No release was found");
        if (v == null || v <= Current || v == bad) { Staged = null; return false; }
        if (v == Staged && File.Exists(New)) return true;
        Staged = null; if (Directory.Exists(Temp)) Directory.Delete(Temp, true); Directory.CreateDirectory(Temp);
        string from = Site + "/download/v" + v + "/WorkMode.zip", zip = Path.Combine(Temp, "WorkMode.zip"), want;
        using (var w = new WebClient()) { want = w.DownloadString(from + ".sha256").Trim().Split(' ')[0]; w.DownloadFile(from, zip); }
        string got; using (var sha = SHA256.Create()) using (var f = File.OpenRead(zip)) got = BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "");
        if (!got.Equals(want, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("The download of " + v + " is damaged");
        using (ZipArchive z = ZipFile.OpenRead(zip))
            foreach (string n in Scripts.Concat(new[] { "WorkMode.exe" }))
            {
                ZipArchiveEntry e = z.GetEntry(n); if (e == null) throw new InvalidDataException(n + " is missing in " + v);
                e.ExtractToFile(Path.Combine(Temp, n));
            }
        File.Delete(zip);
        Version inside = Three(AssemblyName.GetAssemblyName(New).Version);
        if (inside != v) throw new InvalidDataException("The download of " + v + " holds " + inside);
        Staged = v; Note.Write("update " + v + " is ready"); return true;
    }

    // Swaps the files and starts the new version, which then waits for this one to end. If it does not start, everything is put back.
    public static bool Install(string arguments)
    {
        Version v = Staged; Staged = null;
        File.Delete(Old); File.Move(Exe, Old); // Windows allows this while it runs
        try { File.Move(New, Exe); if (Starts(arguments)) { Finish(v); return true; } }
        catch (Exception e) { Note.Write("update: " + e.Message); }
        bad = v; if (File.Exists(Exe)) File.Move(Exe, New); File.Move(Old, Exe);
        Note.Write("update " + v + " did not start, " + Current + " is kept"); return false;
    }

    static bool Starts(string arguments)
    {
        using (var ready = new EventWaitHandle(false, EventResetMode.ManualReset, Program.ReadyName))
        using (Process p = Process.Start(new ProcessStartInfo(Exe, arguments) { UseShellExecute = false }))
        {
            for (int i = 0; i < 60 && !p.HasExited; i++) if (ready.WaitOne(500)) return true;
            try { p.Kill(); p.WaitForExit(5000); } catch (InvalidOperationException) { } // already gone
            return false;
        }
    }

    // The new version runs already, so a problem here is only noted.
    static void Finish(Version v)
    {
        try
        {
            foreach (string n in Scripts) File.Copy(Path.Combine(Temp, n), Path.Combine(Note.Dir, n), true);
            Directory.Delete(Temp, true);
            using (var r = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\WorkMode", true))
                if (r != null && Note.Dir.Equals(r.GetValue("InstallLocation") as string, StringComparison.OrdinalIgnoreCase)) r.SetValue("DisplayVersion", v.ToString());
        }
        catch (Exception e) { Note.Write("after the update: " + e.Message); }
    }
}
