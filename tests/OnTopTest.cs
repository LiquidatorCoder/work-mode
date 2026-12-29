// Run by tests\run.ps1 on the build server only: it takes the keyboard for a few seconds.
using System; using System.Diagnostics; using System.Drawing; using System.Runtime.InteropServices; using System.Threading; using System.Windows.Forms;
// A small stand-in dashboard with real windows.
static class OnTopTest
{
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, int c);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int n);
    static readonly System.Collections.Generic.List<string> trace = new System.Collections.Generic.List<string>();
    static int bad; static Form f; static OnTop top;
    static void Check(string name, bool ok) { if (!ok) bad++; Console.WriteLine((ok ? "PASS " : "FAIL ") + name); if (!ok) foreach (string t in trace) Console.WriteLine("      " + t); trace.Clear(); }
    static void Pump(int ms) { DateTime end = DateTime.UtcNow.AddMilliseconds(ms), look = DateTime.UtcNow.AddSeconds(1); while (DateTime.UtcNow < end) { Application.DoEvents(); if (DateTime.UtcNow > look) { top.Look(); look = look.AddSeconds(1); } Thread.Sleep(10); } }
    static bool Above(IntPtr a, IntPtr b) { for (IntPtr h = GetWindow(b, 3); h != IntPtr.Zero; h = GetWindow(h, 3)) if (h == a) return true; return false; }
    static Process Open(string file, string args) { return Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = true }); }
    static Process Start(string file, string args) { return Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = false }); }
    static Process Cmd(string title) { return Open("conhost.exe", "cmd.exe /k title " + title); }
    // With admin rights, as on the build server, Windows puts "Administrator:" before the title of a command window.
    static IntPtr Find(string title)
    {
        var s = new System.Text.StringBuilder(256);
        for (IntPtr h = IntPtr.Zero; (h = FindWindowEx(IntPtr.Zero, h, null, null)) != IntPtr.Zero; ) if (GetWindowText(h, s, 256) > 0 && s.ToString().EndsWith(title)) return h;
        return IntPtr.Zero;
    }
    static IntPtr Wait(string title) { for (int i = 0; i < 100; i++) { IntPtr h = Find(title); if (h != IntPtr.Zero) return h; Pump(50); } throw new Exception(title + " did not open"); }
    static void Keyboard(string name)
    {
        IntPtr h = GetForegroundWindow(); var s = new System.Text.StringBuilder(256); GetWindowText(h, s, 256);
        Check(name, h == f.Handle); if (h != f.Handle) Console.WriteLine("      it is with " + h + " '" + s + "'");
    }
    static void Kill(Process p) { try { p.Kill(); } catch (InvalidOperationException) { } p.Dispose(); }

    [DllImport("kernel32.dll")] static extern bool AllocConsole();
    [DllImport("kernel32.dll")] static extern bool FreeConsole();
    [DllImport("kernel32.dll")] static extern IntPtr GetConsoleWindow();
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int n);
    // A command window that is in front before it is visible.
    static void Late()
    {
        FreeConsole(); AllocConsole(); Console.Title = "ontop-late"; IntPtr h = GetConsoleWindow(); ShowWindow(h, 0);
        SetForegroundWindow(h); Thread.Sleep(300); ShowWindow(h, 5); SetForegroundWindow(h); Thread.Sleep(20000);
    }

    // Another program with one ordinary window, or with a window that hangs.
    static int Other(string kind)
    {
        var w = new Form { Text = "ontop " + kind, StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(100, 100, 400, 300), TopMost = kind == "hung" };
        if (kind == "late") { Late(); return 0; }
        if (kind == "hung") w.Shown += (o, e) => w.BeginInvoke((Action)(() => Thread.Sleep(30000)));
        w.Shown += (o, e) => w.Activate(); Application.Run(w); return 0;
    }

    [STAThread]
    static int Main(string[] a)
    {
        if (a.Length > 1 && a[0] == "other") return Other(a[1]);
        string me = Application.ExecutablePath; IntPtr user = GetForegroundWindow();
        f = new Form { Text = "ontop dashboard", FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(0, 0, 900, 700) };
        OnTop.Trace = t => trace.Add(DateTime.UtcNow.ToString("ss.fff ") + t);
        f.Show(); top = new OnTop(f.Handle, () => f.Bounds); f.Activated += (o, e) => top.Raise();
        f.TopMost = true; f.TopMost = false; SetForegroundWindow(f.Handle); f.Activate(); top.Raise(); Pump(500);
        Check("the dashboard is on top", top.On && GetForegroundWindow() == f.Handle);

        Process c = Cmd("ontop-cli"); Pump(3500); IntPtr h = Wait("ontop-cli");
        Check("a command window that opens by itself stays behind", Above(f.Handle, h) && top.On);
        Keyboard("and the keyboard stays with the dashboard");
        OnTop.Nudge(); SetForegroundWindow(h); Pump(500);
        Check("the user picks it: it comes over the dashboard", Above(h, f.Handle) && !top.On);
        Kill(c); SetForegroundWindow(f.Handle); f.Activate(); Pump(500);
        Check("back on the dashboard: on top again", top.On);

        Process w = Open("conhost.exe", "\"" + me + "\" other late"); h = Wait("ontop-late"); Pump(1500);
        Check("a command window that is visible late stays behind", Above(f.Handle, h) && top.On); Keyboard("and the keyboard stays with the dashboard");
        Kill(w); Pump(300); SetForegroundWindow(f.Handle); f.Activate(); Pump(300);

        w = Start(me, "other plain"); h = Wait("ontop plain"); Pump(700);
        Check("another window comes over the dashboard", Above(h, f.Handle) && !top.On);
        Kill(w); SetForegroundWindow(f.Handle); f.Activate(); Pump(500);

        top.Pause(); c = Cmd("ontop-own"); h = Wait("ontop-own"); Pump(700); SetForegroundWindow(h); Pump(300);
        Check("a command window that the user opens comes over the dashboard", Above(h, f.Handle) && !top.On);
        Kill(c); top.Resume();

        w = Start(me, "other hung"); h = Wait("ontop hung"); Pump(500);
        Note.Dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ontoptest"); DesktopShell.Pretend = true; DesktopShell.PretendOpen = false; DesktopShell.LookMs = 200; DesktopShell.HungLooks = 2; DesktopShell.MutexName = @"Local\OnTopTest" + Process.GetCurrentProcess().Id;
        var g = new Thread(() => DesktopShell.Guard(w.Id, h)) { IsBackground = true }; g.Start(); g.Join(15000);
        Check("a dashboard that hangs on top: the guard opens the desktop and ends it", DesktopShell.PretendOpen && w.HasExited);
        if (!w.HasExited) w.Kill(); f.Close(); SetForegroundWindow(user);
        Console.WriteLine(bad == 0 ? "ALL PASS" : bad + " FAILED"); return bad;
    }
}
