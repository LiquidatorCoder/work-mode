using System; using System.Diagnostics; using System.IO; using System.IO.Compression; using System.Linq; using System.Net; using System.Runtime.InteropServices; using System.Security.Cryptography; using System.Threading;
// Updates from a stand-in website on this PC, in a stand-in folder. Needs build\v1 (1.0.0) and build\v2 (1.0.1), see run.ps1.
static class UpdateTest
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int RegisterWindowMessage(string s);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string c, string t);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int m, IntPtr w, IntPtr l);
    static int bad; static string dir, build, tag = "v1.0.1", hash; static byte[] zip; static bool damaged;
    static void Check(string name, bool ok) { if (!ok) bad++; Console.WriteLine((ok ? "PASS " : "FAIL ") + name); }
    static string Log { get { string f = dir + "log.txt"; if (!File.Exists(f)) return ""; using (var r = new StreamReader(new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))) return r.ReadToEnd(); } }
    static bool Until(Func<bool> f, int s) { for (int i = 0; i < s * 5; i++) { if (f()) return true; Thread.Sleep(200); } return f(); }
    static string Error(Action a) { try { a(); return ""; } catch (InvalidDataException e) { return e.Message; } }
    static string VersionOf(string f) { return FileVersionInfo.GetVersionInfo(f).ProductVersion; }

    static void Serve(HttpListener l)
    {
        while (true)
        {
            HttpListenerContext c; try { c = l.GetContext(); } catch (Exception) { return; }
            string p = c.Request.Url.AbsolutePath; byte[] b = null;
            if (p == "/releases/latest") { c.Response.StatusCode = 302; c.Response.Headers["Location"] = "http://" + c.Request.Url.Authority + "/releases" + (tag == "" ? "" : "/tag/" + tag); }
            else if (p == "/releases/download/" + tag + "/WorkMode.zip") b = zip;
            else if (p == "/releases/download/" + tag + "/WorkMode.zip.sha256") b = System.Text.Encoding.ASCII.GetBytes((damaged ? new string('0', 64) : hash) + "  WorkMode.zip\n");
            else c.Response.StatusCode = 404;
            if (b != null) c.Response.OutputStream.Write(b, 0, b.Length);
            c.Response.Close();
        }
    }

    static int Main(string[] a)
    {
        dir = Path.GetFullPath(a[0]).TrimEnd('\\') + "\\"; build = AppDomain.CurrentDomain.BaseDirectory;
        if (Directory.Exists(dir)) Directory.Delete(dir, true); Directory.CreateDirectory(dir); Note.Dir = dir;
        var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true)) { z.CreateEntryFromFile(build + @"v2\WorkMode.exe", "WorkMode.exe"); foreach (string n in new[] { "uninstall.ps1", "allow-emulator-task.ps1", "gaming-mode.ps1", "failsafe.ps1", "WorkModeEngine.exe" }) using (var w = new StreamWriter(z.CreateEntry(n).Open())) w.Write("new"); }
        zip = ms.ToArray(); using (var sha = SHA256.Create()) hash = BitConverter.ToString(sha.ComputeHash(zip)).Replace("-", "").ToLower();
        int port; var free = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0); free.Start(); port = ((IPEndPoint)free.LocalEndpoint).Port; free.Stop();
        var site = new HttpListener(); site.Prefixes.Add("http://localhost:" + port + "/"); site.Start(); new Thread(() => Serve(site)) { IsBackground = true }.Start();
        Updater.Site = "http://localhost:" + port + "/releases";

        Check("a build from source does not update itself", !Updater.Possible);
        Updater.Current = new Version(1, 0, 1); Check("same version: nothing to do", !Updater.Fetch());
        Updater.Current = new Version(1, 0, 10); Check("older release: nothing to do", !Updater.Fetch());
        Updater.Current = new Version(1, 0, 0); tag = ""; Check("no release: nothing to do", !Updater.Fetch()); tag = "v1.0.1-beta"; Check("other tag: nothing to do", !Updater.Fetch());
        tag = "v1.0.1"; damaged = true; Check("damaged download refused", Error(() => Updater.Fetch()).Contains("damaged") && Updater.Staged == null); damaged = false;
        tag = "v1.0.2"; Check("wrong version inside refused", Error(() => Updater.Fetch()).Contains("holds 1.0.1") && Updater.Staged == null);
        tag = "v1.0.1"; Check("newer release is downloaded", Updater.Fetch() && Updater.Staged == new Version(1, 0, 1) && VersionOf(Updater.New) == "1.0.1");

        // an update that ends at once instead of starting
        File.Copy(build + @"v1\WorkMode.exe", dir + "WorkMode.exe"); File.Copy(Environment.SystemDirectory + @"\where.exe", Updater.New, true);
        string name = "WorkModeUpdate" + Process.GetCurrentProcess().Id; Program.ReadyName = @"Local\" + name + ".Unit";
        Check("an update that does not start is undone", !Updater.Install("/?") && VersionOf(dir + "WorkMode.exe") == "1.0.0" && !File.Exists(dir + "WorkMode.old.exe"));
        Check("and is not tried again", !Updater.Fetch());
        Check("but it is when asked by hand", Updater.Fetch(true));
        tag = ""; Check("by hand, no answer is an error", Error(() => Updater.Fetch(true)).Contains("No release")); tag = "v1.0.1"; Updater.Staged = null;

        // the real program, from start to finish
        Directory.Delete(dir + "update", true); File.WriteAllText(dir + "welcomed", ""); File.WriteAllText(dir + "uninstall.ps1", "old"); File.Delete(dir + "log.txt");
        string args = "--test \"" + dir.TrimEnd('\\') + "\" " + name + " " + Updater.Site; int quit = RegisterWindowMessage(name + ".Quit");
        Func<IntPtr> window = () => FindWindow(null, name);
        using (Process p = Process.Start(new ProcessStartInfo(dir + "WorkMode.exe", args) { UseShellExecute = false }))
        {
            Check("finds the update and restarts into it", Until(() => Log.Contains("updated to 1.0.1"), 40) && p.WaitForExit(5000));
            Check("the new version is open", Until(() => IsWindowVisible(window()), 5)); Check("the desktop was not opened in between", !Log.Contains("pretend open"));
            Check("files replaced", VersionOf(dir + "WorkMode.exe") == "1.0.1" && File.ReadAllText(dir + "uninstall.ps1") == "new" && !Directory.Exists(dir + "update"));
            Check("the next look cleans up", Until(() => !File.Exists(dir + "WorkMode.old.exe"), 10)); Check("updates once", Log.Split(new[] { "started" }, StringSplitOptions.None).Length == 3);
            PostMessage(window(), quit, IntPtr.Zero, IntPtr.Zero); Check("quits", Until(() => window() == IntPtr.Zero, 5));
        }
        foreach (string back in new[] { "desktop", "behind" })
            using (Process p = Process.Start(new ProcessStartInfo(dir + "WorkMode.exe", args + " --updated " + back) { UseShellExecute = false }))
            {
                File.Delete(dir + "log.txt"); Until(() => window() != IntPtr.Zero && Log.Contains("updated to"), 10); Thread.Sleep(1500);
                Check(back == "desktop" ? "was hidden: stays hidden" : "was behind another window: open", IsWindowVisible(window()) == (back == "behind")); Check("closes nothing", !Log.Contains("pretend close"));
                PostMessage(window(), quit, IntPtr.Zero, IntPtr.Zero); if (!p.WaitForExit(8000)) { Check("quits", false); p.Kill(); }
            }

        // by hand, with the automatic updates turned off
        File.Copy(build + @"v1\WorkMode.exe", dir + "WorkMode.exe", true); File.WriteAllText(dir + "config.ini", "updates = off"); File.Delete(dir + "log.txt"); int update = RegisterWindowMessage(name + ".Update");
        using (Process p = Process.Start(new ProcessStartInfo(dir + "WorkMode.exe", args) { UseShellExecute = false }))
        {
            Until(() => IsWindowVisible(window()), 10); Thread.Sleep(5000); Check("updates off: does not look by itself", !Log.Contains("is ready"));
            PostMessage(window(), update, IntPtr.Zero, IntPtr.Zero); Check("the button finds the update", Until(() => Log.Contains("update 1.0.1 is ready"), 10));
            Thread.Sleep(3000); Check("and waits for a second click", !p.HasExited && VersionOf(dir + "WorkMode.exe") == "1.0.0");
            PostMessage(window(), update, IntPtr.Zero, IntPtr.Zero); Check("which installs it", Until(() => Log.Contains("updated to 1.0.1"), 20) && p.WaitForExit(5000) && VersionOf(dir + "WorkMode.exe") == "1.0.1");
            PostMessage(window(), quit, IntPtr.Zero, IntPtr.Zero); Check("quits", Until(() => window() == IntPtr.Zero, 5));
        }
        site.Stop(); if (bad > 0) Console.WriteLine(Log);
        Console.WriteLine(bad == 0 ? "ALL PASS" : bad + " FAILED"); return bad;
    }
}
