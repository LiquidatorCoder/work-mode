// Run by tests\run.ps1.
using System; using System.Diagnostics; using System.IO; using System.Threading; using System.Windows.Forms;
// The guard with a stand-in desktop: nothing real is opened or closed.
static class GuardTest
{
    static int bad;
    static void Check(string name, bool ok) { if (!ok) bad++; Console.WriteLine((ok ? "PASS " : "FAIL ") + name); }
    static Process Dummy(int seconds) { return Process.Start(new ProcessStartInfo(Environment.SystemDirectory + @"\PING.EXE", "-n " + (seconds + 1) + " 127.0.0.1") { UseShellExecute = false, RedirectStandardOutput = true }); }
    static bool Opens(int seconds, IntPtr window) { DesktopShell.PretendOpen = false; using (Process p = Dummy(seconds)) DesktopShell.Guard(p.Id, window); return DesktopShell.PretendOpen; }

    static int Main()
    {
        Note.Dir = Path.Combine(Path.GetTempPath(), "guardtest"); DesktopShell.Pretend = true; DesktopShell.LookMs = 200; DesktopShell.HungLooks = 2;
        DesktopShell.MutexName = @"Local\GuardTest" + Process.GetCurrentProcess().Id;
        Check("the dashboard is gone: opens the desktop", Opens(1, IntPtr.Zero));

        var owned = new ManualResetEvent(false); var end = new ManualResetEvent(false);
        var other = new Thread(() => { var m = new Mutex(true, DesktopShell.MutexName); owned.Set(); end.WaitOne(); m.ReleaseMutex(); GC.KeepAlive(m); }); other.Start(); owned.WaitOne();
        Check("a new dashboard runs: leaves it alone", !Opens(1, IntPtr.Zero));
        using (var second = Mutex.OpenExisting(DesktopShell.MutexName)) { end.Set(); other.Join(); Check("only a second start has the name open: opens the desktop", Opens(1, IntPtr.Zero)); }

        IntPtr h = IntPtr.Zero; int block = 0; var ready = new ManualResetEvent(false);
        var ui = new Thread(() => { var f = new Form(); h = f.Handle; var t = new System.Windows.Forms.Timer { Interval = 50 }; t.Tick += (o, e) => { if (block > 0) { int b = block; block = 0; Thread.Sleep(b); } }; t.Start(); ready.Set(); Application.Run(); }) { IsBackground = true };
        ui.SetApartmentState(ApartmentState.STA); ui.Start(); ready.WaitOne();
        foreach (bool hang in new[] { false, true })
        {
            DesktopShell.PretendOpen = false; bool during; if (hang) { block = 12000; Thread.Sleep(200); }
            using (Process p = Dummy(20)) { var g = new Thread(() => DesktopShell.Guard(p.Id, h)); g.Start(); Thread.Sleep(9000); during = DesktopShell.PretendOpen; p.Kill(); g.Join(); }
            Check(hang ? "the dashboard hangs: opens the desktop" : "the dashboard answers: leaves it alone", during == hang);
        }
        Console.WriteLine(bad == 0 ? "ALL PASS" : bad + " FAILED"); return bad;
    }
}
