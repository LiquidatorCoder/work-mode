using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

// Keeps the dashboard above command windows that open by themselves, such as those of scheduled tasks and build tools.
// Every other window that comes to the front, and a command window that the user picks, goes over the dashboard as usual.
class OnTop
{
    delegate void WinEvent(IntPtr hook, int ev, IntPtr h, int obj, int child, int thread, int time);
    [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(int from, int to, IntPtr module, WinEvent cb, int pid, int thread, int flags);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int h2, int flags);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, int what);
    [DllImport("user32.dll")] static extern long GetWindowLongPtr(IntPtr h, int i);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    [StructLayout(LayoutKind.Sequential)] struct Box { public int L, T, R, B; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Box r);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);

    [StructLayout(LayoutKind.Sequential)] struct Input { public int Type, Pad, X, Y, Data, Flags, Time, Pad2; public IntPtr Extra; } // type 0: the mouse
    [DllImport("user32.dll")] static extern int SendInput(int n, ref Input i, int size);

    static readonly string[] Consoles = { "ConsoleWindowClass", "CASCADIA_HOSTING_WINDOW_CLASS", "PseudoConsoleWindow", "mintty" }; // the old console, Windows Terminal and its helper, Git Bash
    const int Stay = 0x13; // no move, no resize, no focus
    const int NewMs = 2000; // a command window that comes to the front within this time after it opened was not picked by the user

    readonly IntPtr me; readonly int pid; readonly Func<Rectangle> area; readonly WinEvent cb; // cb: a field, so that it is not collected while Windows uses it
    readonly Dictionary<IntPtr, DateTime> seen = new Dictionary<IntPtr, DateTime>(); // command windows, and since when they are there
    IntPtr aside; DateTime asideAt, pausedUntil;
    bool ours; // the dashboard had the keyboard before command windows took it
    public static Action<string> Trace = null; // tests

    public OnTop(IntPtr window, Func<Rectangle> area)
    {
        me = window; this.area = area; GetWindowThreadProcessId(me, out pid);
        cb = (a, b, c, d, e, f, g) => Look(); SetWinEventHook(3, 3, IntPtr.Zero, cb, 0, 0, 0); // tells when another window comes to the front
    }

    static bool Topmost(IntPtr h) { return (GetWindowLongPtr(h, -20) & 8) != 0; }
    public bool On { get { return Topmost(me); } }
    static string At(IntPtr h) { Box r; GetWindowRect(h, out r); return r.L + "," + r.T + "," + r.R + "," + r.B; }
    bool Mine(IntPtr h) { int p; GetWindowThreadProcessId(h, out p); return p == pid; }

    public void Raise()
    {
        if (GetForegroundWindow() == me) ours = true;
        if (On || DateTime.UtcNow < pausedUntil) return;
        Count(DateTime.MinValue); SetWindowPos(me, (IntPtr)(-1), 0, 0, 0, 0, Stay);
    }
    public void Lower() { SetWindowPos(me, (IntPtr)(-2), 0, 0, 0, 0, Stay); }
    // The user opens something: whatever it is, it may go over the dashboard.
    public void Pause() { pausedUntil = DateTime.UtcNow.AddSeconds(30); if (On) Lower(); }
    public void Resume() { pausedUntil = DateTime.MinValue; }

    void Count(DateTime since)
    {
        var now = new HashSet<IntPtr>();
        foreach (string c in Consoles) for (IntPtr h = IntPtr.Zero; (h = FindWindowEx(IntPtr.Zero, h, c, null)) != IntPtr.Zero && now.Add(h); ) if (IsWindowVisible(h) && !seen.ContainsKey(h)) seen[h] = since;
        foreach (IntPtr h in seen.Keys.Where(q => !now.Contains(q)).ToList()) seen.Remove(h);
    }

    // Every second, and when another window comes to the front.
    public void Look()
    {
        IntPtr f = GetForegroundWindow();
        if (Trace != null) { DateTime at; var q = new StringBuilder(64); GetClassName(f, q, 64); Trace(f + " " + q + (f == me ? " me" : "") + " visible=" + IsWindowVisible(f) + " at " + At(f) + " on=" + On + " ours=" + ours + " aside=" + aside + (seen.TryGetValue(f, out at) ? " seen " + at.ToString("ss.fff") : "")); }
        if (f == IntPtr.Zero || !IsWindowVisible(f)) return; // a new window can be in front before it is visible: until then, the one before it counts
        if (f != aside) aside = IntPtr.Zero;
        if (Mine(f)) { ours = true; if (f == me) Raise(); if (On) Count(DateTime.UtcNow); return; }
        if (!On) { ours = false; return; }
        Count(DateTime.UtcNow);
        if (f == aside) { if (ours && (DateTime.UtcNow - asideAt).TotalSeconds < 3) TakeKeyboard(); return; } // it took the keyboard again
        if (Topmost(f)) return; // a topmost window is over the dashboard already
        Box r; if (!GetWindowRect(f, out r)) return;
        var c = new StringBuilder(64); GetClassName(f, c, 64); bool console = Consoles.Contains(c.ToString()); Rectangle w = Rectangle.FromLTRB(r.L, r.T, r.R, r.B);
        // Windows Terminal has a helper window that nobody can see. It says nothing about where the user is.
        bool unseen = w.Width <= 0 || w.Height <= 0 || !SystemInformation.VirtualScreen.IntersectsWith(w); if (unseen && !console) return;
        // A window on another screen covers nothing. A maximised one reaches a few pixels into the screen next to it.
        if (!unseen && !Rectangle.Inflate(area(), -16, -16).IntersectsWith(w)) { ours = false; return; }
        DateTime since; if (console && seen.TryGetValue(f, out since) && ((DateTime.UtcNow - since).TotalMilliseconds < NewMs || !UserActed))
        {
            aside = f; asideAt = DateTime.UtcNow; if (ours) TakeKeyboard(); // typing goes on where it was
            return;
        }
        if (unseen) return;
        // Right behind the window that came to the front. A dialog keeps the window it belongs to.
        ours = false; IntPtr top = GetAncestor(f, 3); if (top == IntPtr.Zero || !IsWindowVisible(top) || Topmost(top)) top = f;
        SetWindowPos(me, top, 0, 0, 0, 0, Stay);
    }

    // Windows only lets the program that got the last input take the keyboard. A mouse move of zero pixels counts as input.
    void TakeKeyboard() { Nudge(); nudged = Environment.TickCount; SetForegroundWindow(me); }
    public static void Nudge() { var i = new Input(); SendInput(1, ref i, Marshal.SizeOf(typeof(Input))); }

    // When a window closes or hides, Windows picks the next one itself, which can be an old command window. A user who picks one has just used the keyboard or mouse.
    int nudged;
    [StructLayout(LayoutKind.Sequential)] struct LastInput { public int Len; public int Tick; }
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput i);
    bool UserActed
    {
        get
        {
            var i = new LastInput { Len = 8 }; if (!GetLastInputInfo(ref i)) return true;
            bool own = nudged != 0 && Math.Abs((long)unchecked(i.Tick - nudged)) <= 50;
            return !own && unchecked(Environment.TickCount - i.Tick) < 1500;
        }
    }

    // For the guard: whether this dashboard lies over all other windows.
    public static bool Covers(IntPtr h, int owner) { int p; GetWindowThreadProcessId(h, out p); return p == owner && IsWindowVisible(h) && Topmost(h); }
}
