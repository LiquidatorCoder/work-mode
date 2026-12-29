using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

// Closes and opens the Windows desktop (taskbar, Start, icons, folder windows).
static class DesktopShell
{
    public static bool Pretend, PretendOpen = true; // tests
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(int act, int p, IntPtr v, int ini);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
    [DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr h, int code);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr h, int msg, IntPtr w, IntPtr l, int flags, int ms, out IntPtr result);

    static readonly string[] Helpers = { "explorer", "StartMenuExperienceHost", "SearchHost", "ShellExperienceHost", "TextInputHost" };

    public static bool IsOpen { get { return Pretend ? PretendOpen : FindWindow("Shell_TrayWnd", null) != IntPtr.Zero; } }
    public static bool CopyRunning { get { return !Pretend && FindWindow("OperationStatusWindow", null) != IntPtr.Zero; } }

    // Why the desktop should not be closed yet, or null.
    public static string Wait
    {
        get
        {
            if (Pretend) return null;
            if (CopyRunning) return "Waiting for a file copy to finish before closing the desktop.";
            return SignedInSeconds() < 45 ? "Waiting for Windows to open your sign-in apps before closing the desktop." : null; // the desktop starts them
        }
    }
    static double SignedInSeconds()
    {
        int session; using (Process me = Process.GetCurrentProcess()) session = me.SessionId;
        double s = double.MaxValue;
        foreach (Process p in Process.GetProcessesByName("sihost")) using (p) // starts once, at sign-in
            try { if (p.SessionId == session) s = Math.Min(s, (DateTime.Now - p.StartTime).TotalSeconds); } catch (Exception) { }
        return s;
    }

    // Returns true when the desktop is closed and stayed closed.
    public static bool Close()
    {
        if (Pretend) { Note.Write("pretend close"); PretendOpen = false; return true; }
        IntPtr tray = FindWindow("Shell_TrayWnd", null);
        if (tray != IntPtr.Zero)
        {
            int pid; GetWindowThreadProcessId(tray, out pid);
            PostMessage(tray, 0x5B4, IntPtr.Zero, IntPtr.Zero); // the same as Ctrl+Shift+right-click "Exit Explorer": Windows does not restart it
            if (!Gone(pid, 6000))
            {
                Note.Write("explorer did not exit by itself, ending it");
                IntPtr h = OpenProcess(1, false, pid);
                if (h != IntPtr.Zero) { TerminateProcess(h, 1); CloseHandle(h); }
                Gone(pid, 3000);
            }
            Thread.Sleep(1200);
            if (IsOpen) { Note.Write("the desktop came back"); return false; }
        }
        // "explorer" here means folder windows and leftovers; the desktop itself is already gone
        foreach (string n in Helpers) foreach (Process p in Process.GetProcessesByName(n)) using (p) try { p.Kill(); } catch (Exception) { }
        Thread.Sleep(500); if (IsOpen) { Note.Write("the desktop came back"); return false; }
        SystemParametersInfo(0x2F, 0, IntPtr.Zero, 2); // give other windows the space of the taskbar
        Note.Write("desktop closed"); return true;
    }

    static bool Gone(int pid, int ms)
    {
        try { using (Process p = Process.GetProcessById(pid)) return p.WaitForExit(ms); } catch (ArgumentException) { return true; }
    }

    public static bool Open()
    {
        if (Pretend) { Note.Write("pretend open"); PretendOpen = true; return true; }
        for (int go = 0; go < 3; go++)
        {
            if (!IsOpen) Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")) { UseShellExecute = false });
            for (int i = 0; i < 80; i++) { if (IsOpen) { Note.Write("desktop open"); return true; } Thread.Sleep(100); }
        }
        Note.Write("the desktop did not open"); return false;
    }

    // Runs as its own process: whatever happens to the dashboard, the desktop comes back.
    public static string MutexName = @"Local\WorkMode"; // owned by the dashboard as long as it lives
    public static int LookMs = 5000, HungLooks = 4;
    public static void Guard(int pid, IntPtr window)
    {
        int hung = 0;
        try
        {
            using (Process p = Process.GetProcessById(pid))
                while (!p.WaitForExit(LookMs))
                {
                    IntPtr r; // a hidden window answers too; 2 = do not wait for a program that Windows already knows is hung
                    bool answers = !IsWindow(window) || SendMessageTimeout(window, 0, IntPtr.Zero, IntPtr.Zero, 2, 3000, out r) != IntPtr.Zero;
                    hung = answers ? 0 : hung + 1;
                    if (hung >= HungLooks && !IsOpen) { Note.Write("guard: the dashboard does not answer, opening the desktop"); Open(); }
                    // Nothing can go over a hung window that is on top, and Windows cannot move it back either.
                    if (hung >= HungLooks && OnTop.Covers(window, pid)) { Note.Write("guard: ending the dashboard, it covers the desktop"); try { p.Kill(); } catch (Exception) { } }
                }
        }
        catch (ArgumentException) { }
        Thread.Sleep(700);
        if (DashboardAlive()) return; // a new dashboard has taken over
        if (!IsOpen) { Note.Write("guard: the dashboard is gone, opening the desktop"); Open(); }
    }
    static bool DashboardAlive()
    {
        Mutex m; if (!Mutex.TryOpenExisting(MutexName, out m)) return false;
        using (m)
        {
            try { if (!m.WaitOne(0)) return true; } catch (AbandonedMutexException) { }
            m.ReleaseMutex(); return false; // somebody has it open, but no running dashboard owns it
        }
    }
}

static class OpenWindows
{
    delegate bool Cb(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(Cb cb, IntPtr l);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr h, int n);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, int c);
    [DllImport("user32.dll")] static extern long GetWindowLongPtr(IntPtr h, int i);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int n);

    static readonly Dictionary<string, System.Drawing.Bitmap> icons = new Dictionary<string, System.Drawing.Bitmap>();
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, int f, StringBuilder s, ref int n);
    static System.Drawing.Bitmap IconOf(int pid)
    {
        IntPtr h = OpenProcess(0x1000, false, pid); if (h == IntPtr.Zero) return null;
        var s = new StringBuilder(600); int n = 600; bool ok = QueryFullProcessImageName(h, 0, s, ref n); CloseHandle(h); if (!ok) return null;
        System.Drawing.Bitmap b; if (icons.TryGetValue(s.ToString(), out b)) return b;
        return icons[s.ToString()] = IconIn(s.ToString());
    }
    static readonly object one = new object();
    // One at a time: when two are read at once, Windows can give an empty page instead.
    public static System.Drawing.Bitmap IconIn(string file)
    {
        lock (one) try { using (var i = System.Drawing.Icon.ExtractAssociatedIcon(file)) return i.ToBitmap(); } catch (Exception) { return null; }
    }

    static readonly int Me = Own(); static int Own() { using (Process p = Process.GetCurrentProcess()) return p.Id; }
    public static List<Win> List()
    {
        var r = new List<Win>(); int me = Me;
        EnumWindows((h, l) =>
        {
            if (!IsWindowVisible(h)) return true;
            long ex = GetWindowLongPtr(h, -20);
            if ((ex & 0x80) != 0 || (GetWindow(h, 4) != IntPtr.Zero && (ex & 0x40000) == 0)) return true; // tool and owned windows
            int cloaked; if (DwmGetWindowAttribute(h, 14, out cloaked, 4) == 0 && cloaked != 0) return true;
            int pid; GetWindowThreadProcessId(h, out pid); if (pid == me) return true;
            var c = new StringBuilder(64); GetClassName(h, c, 64); if (c.ToString() == "Progman" || c.ToString() == "WorkerW") return true;
            var t = new StringBuilder(256); if (GetWindowText(h, t, 256) == 0) return true;
            r.Add(new Win { Handle = h, Title = Words.Clean(t.ToString()), Icon = IconOf(pid) }); return true;
        }, IntPtr.Zero);
        return r;
    }
    public static void Show(IntPtr h) { if (IsIconic(h)) ShowWindowAsync(h, 9); /* does not wait for an app that hangs */ SetForegroundWindow(h); }
    public static void Close(IntPtr h) { PostMessage(h, 0x10, IntPtr.Zero, IntPtr.Zero); }
}
