using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

class Dashboard : Form
{
    enum Mode { Work, Desktop, Gaming }
    class Hit { public RectangleF R; public Action Go; public string Id; }
    class Ask { public string Title, Text, Yes; public Action Go; public bool Danger; }

    // ---- look
    static Color Bg { get { return Look.Now.Bg; } } static Color Raised { get { return Look.Now.Raised; } } static Color Panel { get { return Look.Now.Panel; } }
    static Color Hover { get { return Look.Now.Hover; } } static Color Line { get { return Look.Now.Line; } } static Color Button_ { get { return Look.Now.Button; } }
    static Color ButtonHot { get { return Look.Now.ButtonHot; } } static Color Ink { get { return Look.Now.Ink; } } static Color Soft { get { return Look.Now.Soft; } }
    static Color Dim { get { return Look.Now.Dim; } } static Color Accent { get { return Look.Now.Accent; } } static Color AccentHot { get { return Look.Now.AccentHot; } }
    static Color OnAccent { get { return Look.Now.OnAccent; } } static Color Good { get { return Look.Now.Good; } } static Color Amber { get { return Look.Now.Amber; } }
    static Color Red { get { return Look.Now.Red; } }
    // Windows 10 does not have the newer fonts.
    static readonly string Body = Pick("Segoe UI Variable Text", "Segoe UI"), BodyBold = Pick("Segoe UI Variable Text Semibold", "Segoe UI Semibold"), Big = Pick("Segoe UI Variable Display Semib", "Segoe UI Semibold"), Icons = Pick("Segoe Fluent Icons", "Segoe MDL2 Assets");
    static string Pick(string name, string old) { try { using (new FontFamily(name)) return name; } catch (ArgumentException) { return old; } }
    readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>(); readonly Dictionary<Font, float> heights = new Dictionary<Font, float>();
    float k = 1; // scale: 1 on a 1920 x 1080 screen

    // ---- state
    Mode mode = Mode.Desktop; bool switching, closing, closeLater; volatile bool live = true;
    volatile bool front = true; readonly AutoResetEvent wake = new AutoResetEvent(false); // set when Work mode opens, so its numbers are there at once
    Snap snap = new Snap(); State gm = new State();
    readonly Queue<double> cpu = new Queue<double>(), ram = new Queue<double>(), disk = new Queue<double>();
    Bitmap phone; Size phoneSize; // the picture is kept in the size it is drawn in
    readonly List<Hit> hits = new List<Hit>(); string hover = "", focus = "";
    bool welcome, tuning; Ask ask; string toast = ""; bool toastBad; DateTime toastUntil;
    string wanted; DateTime wantedUntil; bool emuBusy; string emuText = ""; int chatPage, winPage, ciPage;
   
    readonly System.Windows.Forms.Timer clock = new System.Windows.Forms.Timer { Interval = 1000 };
    readonly NotifyIcon tray = new NotifyIcon();
    bool fetching, installing, demo; DateTime nextLook = DateTime.UtcNow.AddSeconds(Requests == null ? 60 : 2);
    Process guard; Graphics g; string lastOp = "", rescued = ""; int stuck, minute;
    public static string Requests; // tests: switch requests are written here and nothing is started

    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, int mod, int vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int n);
    [StructLayout(LayoutKind.Sequential)] struct LastInput { public int Len; public uint Tick; }
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput i);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int h2, int flags);
    static uint IdleMs { get { var i = new LastInput { Len = 8 }; return GetLastInputInfo(ref i) ? unchecked((uint)Environment.TickCount - i.Tick) : 0; } }
    static bool Away { get { return IdleMs > 300000; } } // 5 minutes without mouse or keyboard

    public Dashboard()
    {
        Text = Program.Title; FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.Manual; BackColor = Bg; KeyPreview = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Bounds = Area; if (Quiet) { Left = -32000; front = false; }
        Icon = MakeIcon(Color.FromArgb(0, 204, 106)); tray.Icon = Icon; tray.Text = "Work mode: click to go back";
        tray.MouseClick += (o, e) => { if (e.Button == MouseButtons.Left) TrayClick(); };
        var m = new ContextMenuStrip(); m.Items.Add("-"); m.Opening += (o, e) => { TrayMenu(m); e.Cancel = false; };
        tray.ContextMenuStrip = m;
        clock.Tick += (o, e) => Tick();
        Activated += (o, e) => { front = true; Invalidate(); }; Deactivate += (o, e) => front = false;
    }

    // Tests run beside the screen and leave the keyboard alone, so they do not get in anyone's way.
    static Rectangle Area { get { return Requests == null ? Screen.PrimaryScreen.Bounds : new Rectangle(-9000, 0, 1920, 1080); } }
    protected override bool ShowWithoutActivation { get { return Requests != null || Quiet; } }
    static bool Quiet { get { return Program.Back == "behind" || Program.Back == "desktop"; } } // after an update: do not get in front of the app in use

    // ---------------------------------------------------------------- modes

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        RegisterHotKey(Handle, 1, 0x4003, (int)Keys.D); // Ctrl+Alt+D
        new Thread(Watch) { IsBackground = true, Name = "watch" }.Start(); ThreadPool.QueueUserWorkItem(o => { bool b = Config.StopsChats; });
        ReadGaming(); lastOp = gm.OpId; clock.Start();
        if (gm.Phase == State.On || gm.Phase == State.TurningOn) { mode = Mode.Gaming; tray.Visible = true; BeginInvoke((Action)(() => { Hide(); })); }
        else if (Program.Back == "desktop") { tray.Visible = true; BeginInvoke((Action)(() => { Hide(); Program.Back = ""; })); }
        else if (Program.Back == "behind") BeginInvoke((Action)Behind);
        else BeginInvoke((Action)ToWork);
        if (Program.Back != null) { Note.Write("updated to " + Updater.Current); Say("Work mode was updated to " + Updater.Current + ".", false); }
    }

    public void ToWork()
    {
        if (switching || closing) return;
        if (gm.Phase == State.On || gm.Phase == State.TurningOn)
        {
            if (mode != Mode.Gaming) return;
            Balloon("Gaming mode is on. Click the grey Work mode icon to turn it off and come back here.", true); return;
        }
        if (!File.Exists(Welcomed))
        {
            // The first time, nothing is closed before the user has seen what will happen and how to get back.
            if (!welcome) { welcome = true; focus = "start"; Note.Write("welcome shown"); }
            Bounds = Area; Show(); ToFront(); front = true; Invalidate(); return;
        }
        Bounds = Area; Show(); WindowState = FormWindowState.Normal; ToFront(); front = true;
        mode = Mode.Work; wake.Set(); tray.Visible = false; Refresh();
        if (!DesktopShell.IsOpen) { Keys_(true); EnsureGuard(); return; }
        string wait = DesktopShell.Wait; closeLater = wait != null;
        if (closeLater) { Say(wait, false); return; } // Tick tries again
        switching = true; EnsureGuard();
        Later(DesktopShell.Close, ok =>
        {
            switching = false; Keys_(true);
            if (!ok) Say("Windows kept its desktop open. It is still running behind this screen.", true);
            ToFront();
        });
    }

    // Work mode without coming to the front.
    void Behind()
    {
        Program.Back = ""; mode = Mode.Work; wake.Set(); Keys_(true); EnsureGuard();
        Rectangle a = Area; SetWindowPos(Handle, (IntPtr)1, a.X, a.Y, a.Width, a.Height, 0x10);
    }

    static string Welcomed { get { return Path.Combine(Note.Dir, "welcomed"); } }
    void Start_()
    {
        try { File.WriteAllText(Welcomed, ""); } catch (Exception e) { Say("This could not be saved: " + e.Message, true); return; }
        welcome = false; focus = ""; hover = ""; ToWork();
    }

    // ---------------------------------------------------------------- the icon next to the clock

    // Grey: Gaming mode is on, so Work mode is off. Green: the normal desktop is open. Orange: switching. Red: there is a problem.
    static readonly Icon IconOff = MakeIcon(Color.FromArgb(136, 142, 150)), IconBusy = MakeIcon(Color.FromArgb(240, 173, 62)), IconBad = MakeIcon(Color.FromArgb(240, 98, 88));
    readonly GameWatch games = new GameWatch(); int unreadable;
    bool Gaming { get { return gm.Phase == State.On || gm.Phase == State.TurningOn; } }

    void TrayClick()
    {
        if (wanted != null || gm.Phase == State.TurningOn) return; // still stopping things
        if (gm.Phase == State.On) Switch(false); else ToWork();
    }

    string TrayText()
    {
        if (wanted == State.TurningOn || wanted == null && gm.Phase == State.TurningOn) return "Gaming mode: stopping your work tools...";
        if (wanted != null || gm.Phase == State.TurningOff) return "Work mode: starting your work tools...";
        if (gm.Phase != State.On) return "Work mode: click to go back";
        return gm.Ok ? "Work mode is off (" + games.Status(gm.Since) + "). Click to turn it on" : "Gaming mode is on, with problems. Click to turn Work mode on";
    }

    void TrayLook()
    {
        string t = TrayText(); if (t.Length > 63) t = t.Substring(0, 60) + "...";
        Icon i = wanted != null || gm.Busy ? IconBusy : gm.Phase != State.On ? Icon : gm.Ok ? IconOff : IconBad;
        if (tray.Text != t) tray.Text = t; if (tray.Icon != i) tray.Icon = i;
    }

    void TrayMenu(ContextMenuStrip m)
    {
        m.Items.Clear(); m.Items.Add(new ToolStripMenuItem(TrayText()) { Enabled = false }); m.Items.Add("-");
        var go = new ToolStripMenuItem(Gaming ? "Turn on Work mode" : "Back to Work mode", null, (o, e) => TrayClick()) { Enabled = wanted == null && gm.Phase != State.TurningOn };
        go.Font = new Font(go.Font, FontStyle.Bold); m.Items.Add(go);
        if (Config.FoundGaming)
        {
            m.Items.Add(new ToolStripMenuItem("Turn it on by itself " + Config.AutoOffMinutes + " min after the last game", null, (o, e) => games.Enabled = !games.Enabled) { Checked = games.Enabled });
            m.Items.Add("-");
            m.Items.Add(new ToolStripMenuItem("Save battery in Work mode", null, (o, e) => ToggleSaving()) { Checked = Config.SavePower });
            m.Items.Add(new ToolStripMenuItem(Saving.Status()) { Enabled = false }); m.Items.Add("-");
            m.Items.Add("Show what Gaming mode stops", null, (o, e) => DryRun());
            m.Items.Add("Repair: start all work tools", null, (o, e) => RunTask("Failsafe"));
            if (EngineOld) m.Items.Add("Update Gaming mode (asks for admin rights)", null, (o, e) => Launch("Gaming mode setup", "powershell.exe", "-NoProfile -ExecutionPolicy Bypass -File \"" + Path.Combine(Note.Dir, "gaming-mode.ps1") + "\""));
            m.Items.Add("Open the Gaming mode log", null, (o, e) => Notepad(Path.Combine(Config.DataDir, "log.txt")));
        }
        if (Updater.Released && !Gaming) { m.Items.Add("-"); m.Items.Add(new ToolStripMenuItem(UpdateText, null, (o, e) => UpdateByHand()) { Enabled = !fetching && !installing }); }
        m.Items.Add("-"); m.Items.Add("Quit Work mode", null, (o, e) => Quit());
    }

    // Work mode updates itself, but the engine in Program Files needs admin rights for that.
    static bool EngineOld
    {
        get
        {
            string mine = Path.Combine(Note.Dir, "WorkModeEngine.exe"), used = Config.EngineRoot + "WorkModeEngine.exe";
            return File.Exists(mine) && File.Exists(used) && FileVersionInfo.GetVersionInfo(mine).ProductVersion != FileVersionInfo.GetVersionInfo(used).ProductVersion;
        }
    }

    void Balloon(string t, bool ok)
    {
        Note.Write("shown: " + t.Replace("\n", " | "));
        if (tray.Visible && Requests == null) tray.ShowBalloonTip(8000, "Work mode", t.Length > 250 ? t.Substring(0, 247) + "..." : t, ok ? ToolTipIcon.Info : ToolTipIcon.Warning);
    }
    void Tell(string t) { if (mode == Mode.Work) Say(t, true); else Balloon(t, false); }

    void RunTask(string name)
    {
        if (Requests != null) { File.AppendAllText(Requests, "task " + name + "\r\n"); return; }
        Later(() => { Sched.Run(@"\WorkMode\" + name); return true; }, ok => { if (!ok) Tell("That could not be started. Run gaming-mode.ps1 again."); });
    }

    static void Notepad(string file) { try { Process.Start("notepad.exe", "\"" + file + "\""); } catch (Exception e) { Note.Write(e.Message); } }

    void DryRun()
    {
        string f = Path.Combine(Config.DataDir, "check.txt"); DateTime before = File.GetLastWriteTimeUtc(f);
        Later(() => { Sched.Run(@"\WorkMode\Check"); for (int i = 0; i < 80; i++) { Thread.Sleep(500); if (File.GetLastWriteTimeUtc(f) != before) return true; } return false; },
            ok => { if (ok) Notepad(f); else Tell("The check did not finish. Open the Gaming mode log."); });
    }

    // Without "open at sign-in", nothing would show the icon after a restart in Gaming mode. This entry is there only while it is on.
    static void KeepIcon(bool on)
    {
        if (Requests != null) return;
        try
        {
            using (var r = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey))
                if (on && !AtSignIn) r.SetValue("WorkModeGaming", "\"" + Application.ExecutablePath + "\" --if-gaming"); else r.DeleteValue("WorkModeGaming", false);
        }
        catch (Exception e) { Note.Write("sign-in entry: " + e.Message); }
    }

    void ToFront() { if (Requests != null) return; TopMost = true; TopMost = false; SetForegroundWindow(Handle); Activate(); }

    void ToDesktop(Mode to, Action then = null)
    {
        if (switching) return;
        switching = true; closeLater = false; Keys_(false); Invalidate();
        Later(DesktopShell.Open, ok =>
        {
            switching = false;
            if (!ok) { Say("The desktop did not open. Press Ctrl+Shift+Esc, then run explorer.exe from Task Manager.", true); return; }
            mode = to; tray.Visible = true; Hide(); front = false; ask = null; tuning = false;
            lock (this) if (phone != null) { phone.Dispose(); phone = null; }
            GC.Collect(); if (then != null) then();
        });
    }

    void Later(Func<bool> work, Action<bool> done)
    {
        ThreadPool.QueueUserWorkItem(o =>
        {
            bool ok = false; try { ok = work(); } catch (Exception e) { Note.Write(e.ToString()); }
            try { BeginInvoke((Action)(() => done(ok))); } catch (InvalidOperationException) { }
        });
    }

    public void Quit()
    {
        if (closing) return;
        closing = true; clock.Stop(); tray.Visible = false;
        if (Requests == null && Config.FoundGaming) try { Saving.Quit(); } catch (Exception e) { Note.Write("power: " + e.Message); }
        DesktopShell.Open(); Application.Exit();
    }

    // Looks for a new version every hour and restarts into it when that disturbs nobody.
    void Update_()
    {
        if (fetching || switching || closing || welcome || mode == Mode.Gaming || gm.Busy || !Updater.Possible) return;
        if (DateTime.UtcNow >= nextLook)
        {
            nextLook = DateTime.UtcNow.AddHours(1); fetching = true;
            Later(() => Updater.Fetch(), ok => fetching = false); return;
        }
        if (Updater.Staged == null || ask != null || tuning || emuBusy || closeLater || wanted != null) return;
        bool work = mode == Mode.Work; if (work && front && Requests == null && IdleMs < 30000) return; // somebody is using this screen
        InstallUpdate();
    }

    void InstallUpdate()
    {
        bool work = mode == Mode.Work; switching = installing = true; Invalidate(); string back = !work ? "desktop" : front ? "front" : "behind"; // nothing else can switch until the new version has started
        Later(() => Updater.Install(Program.TestArgs + "--updated " + back), ok =>
        {
            switching = installing = false;
            if (!ok) { Tell("An update could not be installed. This version keeps running."); return; }
            // The desktop stays as it is: the new version takes over from here.
            closing = true; clock.Stop(); tray.Visible = false; Program.LetOthersToFront(); Application.Exit();
        });
    }

    // The button in the customise panel and in the menu of the icon. The first click looks for a new version, the second installs it.
    // This also works when the automatic updates are off.
    string UpdateText { get { return installing ? "Installing..." : fetching ? "Checking..." : Updater.Staged != null ? "Install " + Updater.Staged : "Check for updates"; } }
    void UpdateByHand()
    {
        if (fetching || installing || !Updater.Released) return;
        if (switching || closing || welcome || mode == Mode.Gaming || gm.Busy || wanted != null || emuBusy || closeLater) { Tell("Work mode is busy. Try again in a moment."); return; }
        if (Updater.Staged != null) { InstallUpdate(); return; }
        nextLook = DateTime.UtcNow.AddHours(1); fetching = true; Invalidate();
        Later(() => { Updater.Fetch(true); return true; }, ok =>
        {
            fetching = false; Version v = Updater.Staged; bool work = mode == Mode.Work;
            if (!ok) { Tell("The update check failed. Check your internet connection and try again."); return; }
            string t = v == null ? "You have the newest version, " + Updater.Current + "." : "Work mode " + v + " is ready. " + (work ? "Click Install to restart into it." : Config.Updates ? "It is installed now." : "Right-click this icon to install it.");
            if (work) Say(t, false); else Balloon(t, true);
        });
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (welcome && !closing) { Quit(); return; }
        if (e.CloseReason == CloseReason.UserClosing && !closing) { e.Cancel = true; if (mode == Mode.Work) ToDesktop(Mode.Desktop); }
        else live = false;
        base.OnFormClosing(e);
    }

    void EnsureGuard()
    {
        if (DesktopShell.Pretend) return;
        try
        {
            if (guard != null && !guard.HasExited) return;
            guard = Process.Start(new ProcessStartInfo(Application.ExecutablePath, "--guard " + Process.GetCurrentProcess().Id + " " + Handle) { UseShellExecute = false });
        }
        catch (Exception e) { Note.Write("guard: " + e.Message); }
    }

    // Without the desktop nobody handles the volume keys, so this app does.
    bool keysOn;
    void Keys_(bool on)
    {
        if (on == keysOn) return; keysOn = on;
        int[] vk = { 0xAD, 0xAE, 0xAF };
        for (int i = 0; i < 3; i++) if (on) RegisterHotKey(Handle, 10 + i, 0, vk[i]); else UnregisterHotKey(Handle, 10 + i);
        if (on) RegisterHotKey(Handle, 2, 0x4008, (int)Keys.D); else UnregisterHotKey(Handle, 2); // Win+D
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x312)
        {
            int id = m.WParam.ToInt32();
            if (id <= 2) ToWork();
            else if (id == 10) { Sound.ToggleMute(); Peek(); }
            else { Sound.Set(Math.Max(0, snap.Volume) + (id == 12 ? 0.04f : -0.04f)); Peek(); }
        }
        else if (m.Msg == Program.ShowMessage) ToWork();
        else if (m.Msg == Program.QuitMessage) Quit();
        else if (m.Msg == Program.TrayMessage) TrayClick(); // tests
        else if (m.Msg == Program.UpdateMessage) UpdateByHand(); // tests
        base.WndProc(ref m);
    }
    void Peek() { Sound.Read(snap); Invalidate(); }

    // ---------------------------------------------------------------- every second

    void ReadGaming()
    {
        string old = gm.Phase;
        try { gm = State.Load(Config.DataDir); unreadable = 0; }
        catch (Exception e) { if (++unreadable == 15) { Note.Write(e.Message); Tell("Gaming mode's state file is damaged. Right-click the Work mode icon next to the clock and choose Repair."); } return; }
        if (gm.Phase != old || ticks == 0) KeepIcon(Gaming);
    }

    int ticks;
    void Tick()
    {
        ticks++; ReadGaming();
        bool on = gm.Phase == State.On || gm.Phase == State.TurningOn;
        if (wanted != null && (gm.Phase == wanted || gm.OpId != lastOp)) wanted = null;
        if (wanted != null && DateTime.Now > wantedUntil) { wanted = null; Tell("Gaming mode did not react. Try again, or restart the PC."); }
        if (gm.OpId != lastOp && !gm.Busy) { lastOp = gm.OpId; if (on) Balloon(gm.Ok ? "Ready to play. Click the grey Work mode icon to come back." : "Gaming mode is on, but:\n" + gm.Message, gm.Ok); else if (!gm.Ok) Say("Gaming mode is off, but: " + gm.Message.Replace("\n", " "), true); }
        if (gm.Phase == State.On && wanted == null) { if (games.Tick(gm.Since)) { Balloon("No game for " + Config.AutoOffMinutes + " minutes. Turning Work mode on.", true); Switch(false); } } else games.Reset();
        TrayLook();
        if (!switching && !closing)
        {
            if (on && mode == Mode.Work) ToDesktop(Mode.Gaming);
            else if (on && mode == Mode.Desktop) { mode = Mode.Gaming; if (welcome) Hide(); }
            else if (!on && mode == Mode.Gaming) ToWork();
            else if (mode == Mode.Work && closeLater && ticks % 3 == 0 && DesktopShell.Wait == null) { closeLater = false; if (toast.StartsWith("Waiting")) toast = ""; ToWork(); }
            // the screen got another size
            if (mode == Mode.Work && !switching && WindowState == FormWindowState.Normal && Bounds != Area) Bounds = Area;
        }
        // A switch that was cut off, for example by a power loss, is finished.
        stuck = gm.Busy && wanted == null && !EngineAlive(gm.Pid) ? stuck + 1 : 0;
        if (stuck >= 10 && rescued != gm.OpId) { rescued = gm.OpId; Note.Write("unfinished switch found: " + gm.Phase); Switch(gm.Phase == State.TurningOn); }
        Update_(); if (ticks % 5 == 0) SavePower();
        if (mode == Mode.Work && ticks % 10 == 0) EnsureGuard();
        if (toast != "" && DateTime.Now > toastUntil && !(closeLater && toast.StartsWith("Waiting"))) toast = "";
        if (Visible && (front && (ticks % 2 == 0 || !OnBattery) || DateTime.Now.Minute != minute)) { minute = DateTime.Now.Minute; Invalidate(); } // behind another window: once a minute
        if (Visible && Requests != null) using (var b = new Bitmap(Width, Height)) DrawToBitmap(b, new Rectangle(0, 0, Width, Height)); // Windows does not paint a window beside the screen
    }
    bool savingNow;
    void SavePower()
    {
        if (savingNow || switching || closing || welcome || wanted != null || gm.Busy || !Config.FoundGaming || Requests != null) return;
        bool game = gm.Phase == State.On; savingNow = true;
        Later(() => { Saving.Step(game, Running_); return true; }, ok => { savingNow = false; string t = Saving.News(); if (t != null && mode == Mode.Work) Say(t, false); });
    }
    static bool OnBattery { get { return SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Offline; } }

    static bool EngineAlive(int pid)
    {
        try { using (Process p = Process.GetProcessById(pid)) return p.ProcessName == "WorkModeEngine"; }
        catch (ArgumentException) { return false; } catch (InvalidOperationException) { return false; }
    }

    void Say(string t, bool bad) { toast = t; toastBad = bad; toastUntil = DateTime.Now.AddSeconds(bad ? 15 : 6); Invalidate(); if (bad) Note.Write("shown: " + t); }

    // Background thread: collects everything. It does almost nothing while this screen is hidden or covered.
    void Watch()
    {
        var meter = new Meter(); Task<Action<Snap>> phoneAsk = null, linuxAsk = null; int n = 0; var s = new Snap(); DateTime badSince = DateTime.MinValue, emuSeen = DateTime.MinValue;
        while (live)
        {
            if (mode == Mode.Gaming || mode == Mode.Desktop) { if (n > 0 && (phoneAsk == null || phoneAsk.IsCompleted)) { n = 0; phoneAsk = null; Adb.Forget(); Phone(null); GC.Collect(); } wake.WaitOne(1000); continue; }
            var x = (Snap)Copy(s);
            Try(() => meter.Totals(x));
            if (n % 3 == 0) Try(() =>
            {
                var all = meter.Processes(); Func<string, AppUse> f = name => all.FirstOrDefault(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                x.Apps = all; AppUse q = Config.FoundEmulator ? all.FirstOrDefault(a => EmulatorSwitch.IsEmulator(a.Name)) : null, l = f("vmmemWSL") ?? f("vmmem");
                x.EmulatorBytes = q == null ? 0 : q.Bytes; x.Linux = l != null; x.LinuxBytes = l == null ? 0 : l.Bytes; x.Remote = Config.RelayProcess != "" && f(Config.RelayProcess) != null;
                if (q == null) { x.Emulator = Emu.Off; x.EmulatorApp = ""; badSince = DateTime.MinValue; emuSeen = DateTime.MinValue; Phone(null); }
                else if (emuSeen == DateTime.MinValue) emuSeen = DateTime.Now;
            });
            // Android and Linux can take seconds to answer, so they are asked on the side. Their answers go in here.
            if (phoneAsk != null && phoneAsk.IsCompleted) { var a = phoneAsk; phoneAsk = null; if (Config.HasEmulator && x.EmulatorBytes > 0) Try(() => a.Result(x)); else Phone(null); }
            if (linuxAsk != null && linuxAsk.IsCompleted) { var a = linuxAsk; linuxAsk = null; Try(() => a.Result(x)); }
            if (front || n % 15 == 0)
            {
                if (n % 2 == 0) Try(() => { x.Windows = OpenWindows.List(); });
                if (n % 4 == 0 && Config.FoundChats) Try(() => T3Data.Read(x));
                if (n % 4 == 0) { if (Config.HasLimits) Try(() => { x.Limits = Limits.Read(LimitsDir); }); else x.Limits = new List<Limit>(); }
                if (n % 5 == 0) { Try(() => Sound.Read(x)); Try(() => Device(x)); }
                if (!Config.HasEmulator) { badSince = DateTime.MinValue; if (phoneAsk == null) Adb.Forget(); Phone(null); }
                else if (x.EmulatorBytes > 0 && phoneAsk == null && n % (Away ? 30 : 3) == 1) phoneAsk = Task.Run(() =>
                {
                    try
                    {
                        if (Adb.Shell("getprop sys.boot_completed") != "1") return y => y.Emulator = Emu.Starting;
                        string app = Adb.AppName(Adb.Shell("dumpsys window displays | grep -m1 mCurrentFocus"));
                        if (front) { Bitmap b = Adb.Screen(); if (b != null) Phone(b); }
                        return y => { y.EmulatorApp = app; y.Emulator = Emu.Ready; badSince = DateTime.MinValue; };
                    }
                    catch (Exception)
                    {
                        return (Action<Snap>)(y =>
                        {
                            if (badSince == DateTime.MinValue) badSince = DateTime.Now;
                            bool was = y.Emulator == Emu.Ready || y.Emulator == Emu.Stuck;
                            y.Emulator = (DateTime.Now - badSince).TotalSeconds > (was ? 20 : 180) ? Emu.Stuck : was ? y.Emulator : Emu.Starting;
                        });
                    }
                });
                if (linuxAsk == null && n % (Away ? 30 : 10) == 2 && x.Linux && Config.HasLinux && Config.CiUser != "" && Requests == null) linuxAsk = Task.Run(() =>
                {
                    var t = new Snap(); Try(() => Linux.Read(t));
                    return (Action<Snap>)(y => { if (t.JobsAt != DateTime.MinValue) { y.Jobs = t.Jobs; y.CiJobs = t.CiJobs; y.JobsAt = t.JobsAt; } });
                });
                // A busy Linux can be slow to answer, so the last answer stays for a while.
                if (!x.Linux || !Config.HasLinux || (DateTime.UtcNow - x.JobsAt).TotalSeconds > 90) { x.CiJobs = -1; x.Jobs = new List<Job>(); }
            }
            s = x; n++;
            try { BeginInvoke((Action)(() => { snap = x; Push(cpu, x.Cpu); Push(ram, 100.0 * x.RamUsed / Math.Max(1, x.RamTotal)); Push(disk, x.DiskBusy); })); } catch (InvalidOperationException) { return; }
            Thread.Sleep((front ? 1000 : 2000) * (OnBattery ? 2 : 1)); // looking less often saves battery
        }
    }
    static string LimitsDir { get { return Path.Combine(Path.GetDirectoryName(Config.T3Data.TrimEnd('\\', '/')), "caches"); } }
    static void Try(Action a) { try { a(); } catch (Exception e) { Note.Write(e.GetType().Name + ": " + e.Message); } }
    static object Copy(Snap s) { return typeof(Snap).GetMethod("MemberwiseClone", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(s, null); }
    static void Push(Queue<double> q, double v) { q.Enqueue(v); while (q.Count > 90) q.Dequeue(); }
    // Makes the picture small once, in the background. Doing that for every repaint made the whole screen slow.
    void Phone(Bitmap b)
    {
        Size z; lock (this) z = phoneSize;
        if (b != null && !z.IsEmpty && b.Size != z)
        {
            var small = new Bitmap(z.Width, z.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (b) using (var q = Graphics.FromImage(small)) { q.InterpolationMode = InterpolationMode.HighQualityBilinear; q.PixelOffsetMode = PixelOffsetMode.Half; q.DrawImage(b, 0, 0, z.Width, z.Height); }
            b = small;
        }
        lock (this) { if (phone != null) phone.Dispose(); phone = b; }
    }

    static volatile bool netChanged = true; static int netAt;
    static void Device(Snap x)
    {
        if (netAt == 0) NetworkChange.NetworkAddressChanged += (o, e) => netChanged = true;
        PowerStatus p = SystemInformation.PowerStatus;
        x.Battery = p.BatteryLifePercent > 1 ? -1 : (int)Math.Round(p.BatteryLifePercent * 100); x.Charging = p.PowerLineStatus == PowerLineStatus.Online;
        if (!netChanged && Environment.TickCount - netAt < 60000 && Environment.TickCount - netAt >= 0) return; netChanged = false; netAt = Environment.TickCount; // slow, and Windows says when it changes
        var up = NetworkInterface.GetAllNetworkInterfaces().Where(a => a.OperationalStatus == OperationalStatus.Up && a.GetIPProperties().GatewayAddresses.Any(q => !q.Address.Equals(System.Net.IPAddress.Any))).ToList();
        x.Network = up.Any(a => a.NetworkInterfaceType == NetworkInterfaceType.Wireless80211) ? "Wi-Fi" : up.Count > 0 ? "Wired" : "Offline";
    }

    // ---------------------------------------------------------------- actions

    bool ChatsUnknown { get { return snap.T3Up && !snap.ChatsKnown; } }
    void GamingOn()
    {
        int n = snap.Chats.Count;
        if (!Config.StopsChats) n = 0;
        var stops = new List<string>(); if (n > 0) stops.Add(Count(n, "running chat")); else if (Config.StopsChats) stops.Add("T3 Code" + (ChatsUnknown ? " and its chats" : ""));
        if (Config.FoundEmulator) stops.Add("the emulator"); if (Config.FoundLinux) stops.Add("Linux");
        string t = stops.Count == 0 ? "" : "This stops " + (stops.Count == 1 ? stops[0] : string.Join(", ", stops.Take(stops.Count - 1)) + " and " + stops.Last()) + ". ";
        ask = new Ask { Title = "Turn on Gaming mode?", Text = t + "Your normal desktop opens. To come back, click the grey Work mode icon next to the clock or behind the ^ arrow.", Yes = n > 0 ? "Stop chats and play" : "Turn on", Danger = n > 0, Go = () => Switch(true) };
        focus = ask.Danger ? "no" : "yes"; Invalidate();
    }

    void Switch(bool on)
    {
        wanted = on ? State.TurningOn : State.TurningOff; wantedUntil = DateTime.Now.AddSeconds(20); lastOp = gm.OpId; Invalidate();
        if (Requests != null) { File.AppendAllText(Requests, on ? "gaming on\r\n" : "gaming off\r\n"); return; }
        // An emulator without a task of its own shuts Android down first, so that no data is lost. The engine would just end it.
        bool gentle = on && Config.FoundEmulator && Config.EmulatorTask == "" && snap.EmulatorBytes > 0; if (gentle) wantedUntil = wantedUntil.AddSeconds(35);
        Later(() => { if (gentle) EmulatorSwitch.Stop(); Sched.Run(@"\WorkMode\" + (on ? "On" : "Off")); return true; }, ok => { if (!ok) { wanted = null; Tell("The switch could not be started. Run gaming-mode.ps1 again."); } });
    }

    static bool Running_() { var l = Process.GetProcesses(); bool r = l.Any(p => EmulatorSwitch.IsEmulator(p.ProcessName)); foreach (Process p in l) p.Dispose(); return r; }
    void EmulatorToggle()
    {
        if (emuBusy) return;
        if (snap.Emulator == Emu.Off && snap.EmulatorBytes == 0)
        {
            Emulate("Starting...", () => { EmulatorSwitch.Start(); for (int i = 0; i < 40; i++) { if (Running_()) return true; Thread.Sleep(500); } return false; }, "The emulator did not start.");
            return;
        }
        string who = snap.Remote ? "Another computer is connected to it. " : "";
        if (snap.Chats.Count > 0) who += Count(snap.Chats.Count, "chat") + (snap.Chats.Count == 1 ? " is" : " are") + " running and may be using it. ";
        else if (ChatsUnknown) who += "Running chats may be using it. ";
        ask = new Ask { Title = "Stop the emulator?", Text = who + "This frees about " + Gb(snap.EmulatorBytes) + " of memory. You can start it again here.", Yes = "Stop emulator", Danger = who != "", Go = () => Emulate("Stopping...", EmulatorSwitch.Stop, "The emulator did not stop completely.") };
        focus = ask.Danger ? "no" : "yes"; Invalidate();
    }
    void Emulate(string text, Func<bool> work, string failed)
    {
        if (Requests != null) { File.AppendAllText(Requests, "emulator " + text + "\r\n"); return; }
        emuBusy = true; emuText = text; Invalidate();
        Later(work, ok => { emuBusy = false; if (!ok) Say(failed, true); Invalidate(); });
    }

    void Power(string title, string yes, string args)
    {
        int n = snap.Chats.Count;
        ask = new Ask { Title = title, Text = (n > 0 ? "This interrupts " + Count(n, "running chat") + ". " : ChatsUnknown ? "This interrupts any running chats. " : "") + "Save your work first.", Yes = yes, Danger = n > 0, Go = () => { if (Requests == null) Process.Start(new ProcessStartInfo("shutdown.exe", args) { UseShellExecute = false, CreateNoWindow = true }); } };
        focus = ask.Danger ? "no" : "yes"; Invalidate();
    }

    void Launch(string name, string file, string args)
    {
        try { Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = true, WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) }); Say("Opening " + name + "...", false); }
        catch (Exception e) { Say(name + " could not be opened: " + e.Message, true); }
    }

    void OpenPage(string name, string url) { if (Config.Browser != "") Launch(name, Config.Browser, url); else Launch(name, url, ""); }

    // Windows Settings only opens while the desktop runs.
    void Settings_(string page)
    {
        ask = new Ask { Title = "Open Windows Settings?", Text = "Settings needs the normal desktop, so that opens too. Click the green icon in the taskbar, or press Ctrl+Alt+D, to come back here.", Yes = "Open Settings", Go = () => ToDesktop(Mode.Desktop, () => Launch("Settings", page, "")) };
        focus = "yes"; Invalidate();
    }

    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    static bool AtSignIn
    {
        get { using (var r = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey)) return r != null && r.GetValue("WorkMode") != null; }
        set { using (var r = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey)) if (value) r.SetValue("WorkMode", "\"" + Application.ExecutablePath + "\""); else r.DeleteValue("WorkMode", false); }
    }

    // ---------------------------------------------------------------- mouse and keyboard

    Hit At(Point p) { for (int i = hits.Count - 1; i >= 0; i--) if (hits[i].R.Contains(p)) return hits[i]; return null; }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        Hit h = At(e.Location); string id = h == null ? "" : h.Id;
        if (id != hover) { string old = hover; hover = id; Cursor = h != null && h.Go != null ? Cursors.Hand : Cursors.Default; Repaint(old); Repaint(id); }
    }
    protected override void OnMouseLeave(EventArgs e) { string old = hover; if (old != "") { hover = ""; Repaint(old); } }
    // Only this part of the screen. The margin is for what is drawn around it, such as the bar behind an open window.
    void Repaint(string id)
    {
        foreach (Hit h in hits) if (h.Id.TrimEnd('x') == id.TrimEnd('x')) /* a window and its close button light up together */ { RectangleF r = h.R; r.Inflate(48 * k, 12 * k); Invalidate(Rectangle.Ceiling(r)); }
    }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        focus = ""; Hit h = At(e.Location);
        if (e.Button == MouseButtons.Left && h != null && h.Id == "volume") { Sound.Set((e.X - h.R.X) / h.R.Width); Peek(); }
        else if (e.Button == MouseButtons.Left && h != null && h.Go != null) h.Go();
        else if (h == null && tuning && ask == null && e.X < ClientSize.Width - TuneWidth * k) Tune(false);
    }
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        Hit h = At(e.Location); if (h != null && h.Id == "volume") { Sound.Set(snap.Volume + (e.Delta > 0 ? 0.04f : -0.04f)); Peek(); }
    }
    protected override bool ProcessCmdKey(ref Message m, Keys key)
    {
        if (key == Keys.Escape && welcome) { Quit(); return true; }
        if (key == Keys.Escape && tuning && ask == null) { Tune(false); return true; }
        if (key == Keys.Escape) { ask = null; focus = ""; Invalidate(); return true; }
        if (key == Keys.Tab || key == (Keys.Tab | Keys.Shift))
        {
            var l = hits.Where(h => h.Go != null).ToList(); if (l.Count == 0) return true;
            int i = l.FindIndex(h => h.Id == focus); i = key == Keys.Tab ? (i + 1) % l.Count : (i <= 0 ? l.Count : i) - 1;
            focus = l[i].Id; Invalidate(); return true;
        }
        if (key == Keys.Enter || key == Keys.Space) { Hit h = hits.LastOrDefault(q => q.Id == focus && q.Go != null); if (h != null) h.Go(); return true; }
        return base.ProcessCmdKey(ref m, key);
    }

    // ---------------------------------------------------------------- drawing

    Font F(string name, float px) { string key = name + px + "/" + k; Font f; if (!fonts.TryGetValue(key, out f)) fonts[key] = f = new Font(name, px * k, FontStyle.Regular, GraphicsUnit.Pixel); return f; }
    static readonly StringFormat Fmt = new StringFormat(StringFormat.GenericTypographic) { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces };
    float Width_(string t, Font f) { return g.MeasureString(t, f, 10000, Fmt).Width / k; }
    // Parts outside the area that Windows asked for are not drawn.
    RectangleF clip;
    bool Skip(float x, float y, float w, float h) { return !clip.IntersectsWith(new RectangleF(x * k - 2, y * k - 2, w * k + 4, h * k + 4)); }
    void T(string t, Font f, Color c, float x, float y, float w = 2000)
    {
        float h; if (!heights.TryGetValue(f, out h)) heights[f] = h = f.Height * 1.2f; // Font.Height asks the screen each time
        if (!Skip(x, y, w, h / k)) using (var b = new SolidBrush(c)) g.DrawString(t, f, b, new RectangleF(x * k, y * k, w * k, h), Fmt);
    }
    void TR(string t, Font f, Color c, float right, float y) { T(t, f, c, right - Width_(t, f), y); }
    void Fill(Color c, float x, float y, float w, float h, float r)
    {
        if (Skip(x, y, w, h)) return;
        // Smooth edges are slow, so only the outer part gets them. The middle overlaps it a little.
        int m = (int)Math.Ceiling(r * k * 0.3f) + 2; var mid = Rectangle.FromLTRB((int)Math.Ceiling(x * k) + m, (int)Math.Ceiling(y * k) + m, (int)((x + w) * k) - m, (int)((y + h) * k) - m);
        using (var b = new SolidBrush(c)) using (var p = Round(x * k, y * k, w * k, h * k, r * k))
        {
            bool split = mid.Width > 8 && mid.Height > 8; if (split) p.AddRectangle(Rectangle.Inflate(mid, -2, -2));
            g.FillPath(b, p);
            if (split) { g.SmoothingMode = SmoothingMode.None; g.FillRectangle(b, mid); g.SmoothingMode = SmoothingMode.AntiAlias; }
        }
    }
    static GraphicsPath Round(float x, float y, float w, float h, float r)
    {
        var p = new GraphicsPath(); r = Math.Min(r, Math.Min(w, h) / 2); if (r < 0.5f) { p.AddRectangle(new RectangleF(x, y, w, h)); return p; }
        float d = r * 2; p.AddArc(x, y, d, d, 180, 90); p.AddArc(x + w - d, y, d, d, 270, 90); p.AddArc(x + w - d, y + h - d, d, d, 0, 90); p.AddArc(x, y + h - d, d, d, 90, 90); p.CloseFigure(); return p;
    }
    void Rule(float x, float y, float w) { using (var p = new Pen(Line, Math.Max(1, k))) g.DrawLine(p, x * k, y * k, (x + w) * k, y * k); }
    void Tap(string id, float x, float y, float w, float h, Action go)
    {
        hits.Add(new Hit { Id = id, R = new RectangleF(x * k, y * k, w * k, h * k), Go = go });
        if (focus == id) using (var p = new Pen(Ink, 2 * k)) using (var r = Round((x - 4) * k, (y - 4) * k, (w + 8) * k, (h + 8) * k, 12 * k)) g.DrawPath(p, r);
    }
    void Dot(Color c, float x, float y) { using (var b = new SolidBrush(c)) g.FillEllipse(b, x * k, y * k, 10 * k, 10 * k); }

    static string Gb(long b) { return b >= 1L << 30 ? (b / 1073741824.0).ToString("0.0") + " GB" : (b >> 20) + " MB"; }
    static string Count(int n, string what) { return n + " " + what + (n == 1 ? "" : "s"); }
    static string Ago(DateTime utc) { var t = DateTime.UtcNow - utc; return t.TotalMinutes < 1 ? "just now" : t.TotalHours < 1 ? (int)t.TotalMinutes + " min" : (int)t.TotalHours + " h " + t.Minutes + " min"; }

    protected override void OnPaint(PaintEventArgs e) { Draw(e.Graphics, ClientSize); }

    void Draw(Graphics gr, Size size)
    {
        g = gr; clip = g.VisibleClipBounds; k = Math.Min(size.Width / 1920f, size.Height / 1080f); if (k <= 0) return;
        float W = size.Width / k, H = size.Height / k;
        hits.Clear(); g.Clear(Bg); g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        const float M = 64; const float phoneW = 352;
        if (welcome) { Welcome(W, H); if (toast != "") Toast(M, H - 80, W - 2 * M); return; }
        float right = W - M - phoneW, beside = right - M - 24; // the last column holds the emulator, with the Gaming mode button below it
        float left = Config.HasEmulator || tuning ? beside : W - M; // the other parts: M..left. They stay clear of the customise panel.

        Header(M, left);
        bool meters = Config.Shown("meters"), mem = Config.Shown("memory"), wins = Config.Shown("windows");
        if (meters)
        {
            float third = (left - M - 2 * 48) / 3;
            Gauge("CPU", snap.Cpu, Math.Round(snap.Cpu) + "%", "of all " + Environment.ProcessorCount + " threads", cpu, M, 196, third);
            double r = 100.0 * snap.RamUsed / Math.Max(1, snap.RamTotal);
            Gauge("Memory", r, (snap.RamUsed / 1073741824.0).ToString("0.0") + " GB", "in use of " + Gb(snap.RamTotal), ram, M + third + 48, 196, third);
            Gauge("Disk", snap.DiskTotal > 0 && snap.DiskFree < snap.DiskTotal * 0.05 ? 95 : snap.DiskTotal > 0 && snap.DiskFree < snap.DiskTotal * 0.10 ? 80 : 0, (snap.DiskFree >> 30) + " GB free", "of " + (snap.DiskTotal >> 30) + " GB, " + Math.Round(snap.DiskBusy) + "% busy", disk, M + 2 * (third + 48), 196, third);
        }

        // The panels below share the room of those that are turned off.
        float top = meters ? 448 : 196, h = H - top - 168; bool two = Config.HasChats || snap.Jobs.Count > 0 ? mem || wins : mem && wins;
        float split = M + (left - M) * (Config.HasChats ? 0.58f : 0.5f), w1 = two ? split - M - 32 : left - M, x2 = split + 32, w2 = left - split - 32;
        if (Config.HasChats)
        {
            ChatsPart(M, top, w1, h);
            float used = mem ? MemoryPart(x2, top, w2, !wins ? Math.Min(10, (int)((h - 52) / 40)) : meters ? 3 : 6) + 24 : 0;
            if (wins) WindowsPart(x2, top + used, w2, h - used, 40);
        }
        else
        {
            float room = h - (Config.HasLinux ? 128 : 0);
            if (wins) WindowsPart(M, top, w1, room, 50);
            // CI jobs go below the memory list, or into the column that is free.
            bool both = wins && mem; float used = mem ? MemoryPart(wins ? x2 : M, top, wins ? w2 : w1, wins ? snap.Jobs.Count > 0 ? 4 : 7 : Math.Min(10, (int)((room - 52) / 40))) + 12 : 0, cy = both ? used : -10;
            CiPart(wins || mem ? x2 : M, top + cy, wins || mem ? w2 : w1, CiRows((wins || mem ? h : room) - cy));
            if (Config.HasLinux) { float by = top + h - 104; Rule(M, by, w1); LinuxTool(M, by + 18, w1); }
        }
        if (Config.HasEmulator) EmulatorPart(right, 64, phoneW, H);
        BottomBar(M, H - 108, Config.HasEmulator || Config.HasGaming || tuning ? beside : W - M, right, phoneW);
        if (toast != "") Toast(M, H - 168, left - M);
        if (tuning) TunePart(W, H);
        if (ask != null) Dialog(W, H);
    }

    void Welcome(float W, float H)
    {
        const float w = 1000; float x = (W - w) / 2, y = (H - 760) / 2;
        T("Work mode takes the place of your desktop", F(Big, 46), Ink, x - 2, y);
        Para("When you start, the taskbar, Start menu and folder windows close and a full-screen dashboard opens. Your other apps stay open. Nothing has changed yet.", F(Body, 22), Soft, x, y + 78, w, 70);
        y += 184; T("Getting out and back in", F(Big, 28), Ink, x, y); y += 52;
        string[][] ways = {
            new[] { "Show desktop", "A button in the bar at the bottom. Your taskbar and Start menu come back." },
            new[] { "Ctrl + Shift + Esc", "If you get stuck: opens Task Manager. Choose Run new task and type explorer.exe" },
            new[] { "Ctrl + Alt + D", "Takes you back to Work mode from any app." } };
        foreach (string[] v in ways) { Rule(x, y, w); T(v[0], F(BodyBold, 20), Ink, x, y + 18, 240); Para(v[1], F(Body, 20), Soft, x + 260, y + 18, w - 260, 60); y += 68; }
        Rule(x, y, w); y += 40; string found = Config.Found();
        T("Found on this PC", F(Big, 28), Ink, x, y);
        T(found == "" ? "No extra tools" : found, F(BodyBold, 20), Ink, x, y + 48, w);
        T("The dashboard shows " + (found == "" ? "" : "these, plus ") + "processor, memory, disk and open windows.", F(Body, 20), Dim, x, y + 78, w);
        y += 150; float yw = Button("start", "Start Work mode", x, y, 0, true, Start_); Button("later", "Not now", x + yw + 16, y, 0, false, Quit);
    }

    float Button(string id, string text, float x, float y, float w, bool main, Action go)
    {
        Font f = F(BodyBold, 20); float tw = Width_(text, f); if (w == 0) w = tw + 56; bool hot = hover == id;
        Fill(main ? hot ? AccentHot : Accent : hot ? ButtonHot : Button_, x, y, w, 54, 10);
        T(text, f, main ? OnAccent : Ink, x + (w - tw) / 2, y + 14); Tap(id, x, y, w, 54, go); return w;
    }
    void Para(string t, Font f, Color c, float x, float y, float w, float h)
    {
        using (var b = new SolidBrush(c)) using (var fm = new StringFormat(StringFormat.GenericTypographic)) g.DrawString(t, f, b, new RectangleF(x * k, y * k, w * k, h * k), fm);
    }

    void Header(float x, float right)
    {
        T(DateTime.Now.ToString("HH:mm"), F(Big, 72), Ink, x - 3, 48);
        float w = Width_(DateTime.Now.ToString("HH:mm"), F(Big, 72));
        T(DateTime.Now.ToString("dddd"), F(BodyBold, 20), Ink, x + w + 24, 72); T(DateTime.Now.ToString("d MMMM"), F(Body, 20), Dim, x + w + 24, 100);
        float rx = right;
        if (snap.Battery >= 0)
        {
            string t = snap.Battery + "%"; TR(t, F(BodyBold, 18), snap.Battery < 20 && !snap.Charging ? Red : Ink, rx, 84); rx -= Width_(t, F(BodyBold, 18)) + 10;
            TR(snap.Charging ? "\uE945" : "\uE83F", F(Icons, 20), Dim, rx, 86); rx -= 20 + 36;
        }
        if (snap.Volume >= 0)
        {
            float vw = 130; rx -= vw; float v = snap.Muted ? 0 : snap.Volume;
            Fill(Line, rx, 94, vw, 6, 3); if (v > 0.01f) Fill(Ink, rx, 94, vw * v, 6, 3); Fill(Ink, rx + vw * v - 7, 90, 14, 14, 7);
            hits.Add(new Hit { Id = "volume", R = new RectangleF(rx * k, 76 * k, vw * k, 42 * k) });
            T(snap.Muted ? "\uE74F" : "\uE767", F(Icons, 20), hover == "mute" ? Ink : Dim, rx - 38, 86); Tap("mute", rx - 46, 78, 36, 38, () => { Sound.ToggleMute(); Peek(); }); rx -= 38 + 36;
        }
        if (snap.Network != "")
        {
            Color c = snap.Network == "Offline" ? Red : Ink; float a = Width_(snap.Network, F(BodyBold, 18)); TR(snap.Network, F(BodyBold, 18), c, rx, 84);
            T(snap.Network == "Wired" ? "\uE839" : "\uE701", F(Icons, 20), Dim, rx - a - 32, 86);
            Tap("net", rx - a - 40, 76, a + 48, 42, () => Settings_("ms-settings:network")); rx -= a + 32 + 36;
        }
        float from = x + Width_("00:00", F(Big, 72)) + 24 + Math.Max(Width_(DateTime.Now.ToString("dddd"), F(BodyBold, 20)), Width_(DateTime.Now.ToString("d MMMM"), F(Body, 20))) + 56;
        if (Config.HasLimits) LimitsPart(from, rx - 12 - from);
    }

    void Gauge(string name, double pct, string big, string sub, Queue<double> past, float x, float y, float w)
    {
        Color c = pct >= 90 ? Red : pct >= 75 ? Amber : Accent;
        T(name, F(BodyBold, 20), Dim, x, y); T(big, F(Big, 60), Ink, x - 2, y + 26); T(sub, F(Body, 18), Dim, x, y + 104, w);
        float gy = y + 142, gh = 56; if (Skip(x, gy, w, gh + 2)) return; double[] v = past.ToArray();
        Rule(x, gy + gh, w);
        if (v.Length < 2) return;
        float step = w / 89f, sx = x + w - (v.Length - 1) * step; var pts = new List<PointF>();
        for (int i = 0; i < v.Length; i++) pts.Add(new PointF((sx + i * step) * k, (gy + gh - gh * (float)Math.Max(0.01, v[i] / 100)) * k));
        using (var p = new GraphicsPath())
        {
            p.AddLines(pts.ToArray()); p.AddLine(pts[pts.Count - 1], new PointF((x + w) * k, (gy + gh) * k)); p.AddLine(new PointF((x + w) * k, (gy + gh) * k), new PointF(sx * k, (gy + gh) * k)); p.CloseFigure();
            using (var b = new SolidBrush(Color.FromArgb(38, c))) g.FillPath(b, p);
        }
        using (var p = new Pen(c, 2 * k) { LineJoin = LineJoin.Round }) g.DrawLines(p, pts.ToArray());
    }

    void ChatsPart(float x, float y, float w, float h)
    {
        int n = snap.Chats.Count;
        string head = !snap.T3Up ? "T3 Code is not running" : !snap.ChatsKnown ? "Chats can't be read right now" : n == 0 ? "No chats running" : Count(n, "chat");
        T(head, F(Big, 28), Ink, x, y);
        if (n > 0)
        {
            int need = snap.Chats.Count(c => c.NeedsYou), run = snap.Chats.Count(c => !c.NeedsYou && c.State == "running"), rest = n - need - run; float hx = x + Width_(head, F(Big, 28)) + 20;
            if (need > 0) { string t = need + (need == 1 ? " needs" : " need") + " your answer"; T(t, F(BodyBold, 18), Amber, hx, y + 9); hx += Width_(t, F(BodyBold, 18)) + 16; }
            T((run > 0 ? run + " running" : "") + (run > 0 && rest > 0 ? ", " : "") + (rest > 0 ? rest + " waiting" : ""), F(Body, 18), Dim, hx, y + 9);
            if (snap.Helpers > 0) TR("+ " + Count(snap.Helpers, "helper agent"), F(Body, 18), Dim, x + w, y + 9);
        }
        // CI jobs share this space. They get at least 3 rows, and the chats move closer together when they would not fit.
        float room = h - 50 - 116; int jobs = CiRows(room - Math.Min(n, 3) * 54); room -= CiHeight(jobs);
        bool close = jobs > 0 && n * 54 > room; float cy = y + 50, row = close ? 38 : 54; int fit = Math.Max(1, (int)(room / row));
        if (n == 0) T(!snap.T3Up ? "It normally starts by itself within a few minutes." : snap.ChatsKnown ? "Chats you start from any device show up here." : "This can happen after a T3 Code update.", F(Body, 18), Dim, x, cy);
        var order = snap.Chats.OrderByDescending(c => c.NeedsYou).ToList(); int shown = n > fit ? fit - 1 : n; if (chatPage * shown >= n) chatPage = 0; int from = chatPage * shown, to = Math.Min(n, from + shown);
        for (int i = from; i < to; i++, cy += row)
        {
            Chat c = order[i]; Color s = c.NeedsYou ? Amber : c.State == "running" ? Good : Dim;
            Rule(x, cy, w); Dot(s, x + 2, cy + (close ? 14 : 15));
            string st = c.NeedsYou ? "Needs your answer" : c.State == "running" ? Ago(c.Since) : c.State == "waiting" ? "Waiting" : c.State == "queued" ? "Queued" : "Starting"; float sw = Width_(st, F(Body, 18));
            if (close) { Row(c.Title, c.Project, st, c.NeedsYou ? Amber : Dim, x, cy, w); continue; }
            T(c.Title, F(BodyBold, 19), Ink, x + 28, cy + 5, w - 28 - sw - 24); T(c.Project, F(Body, 16), Dim, x + 28, cy + 28, w - 28 - sw - 24); TR(st, F(Body, 18), c.NeedsYou ? Amber : Dim, x + w, cy + 6);
        }
        if (n > shown) { cy = y + 50 + shown * row; Rule(x, cy, w); T(More(n, from, to), F(Body, 18), hover == "chats" ? Ink : Dim, x + 28, cy + (close ? 6 : 12)); Tap("chats", x, cy + 2, w, close ? 34 : 42, () => { chatPage++; Invalidate(); }); }

        CiPart(x, y + h - 124 - CiHeight(jobs), w, jobs);

        // what work mode keeps running
        float by = y + h - 104, col = w / (Config.HasLinux ? 3 : 2); Rule(x, by, w); by += 18;
        Tool("T3 Code", snap.T3Up ? "Running" : "Stopped", snap.T3Up ? Good : Red, x, by, col);
        Tool("Other devices", !snap.T3Up ? "Can't connect" : snap.Tunnel ? "Can connect" : "Can't connect", snap.T3Up && snap.Tunnel ? Good : Amber, x + col, by, col);
        if (Config.HasLinux) LinuxTool(x + 2 * col, by, col);
    }
    // One line: the name, more about it in grey, and a short state on the right.
    void Row(string name, string about, string state, Color c, float x, float y, float w)
    {
        Font f = F(BodyBold, 18); float sw = Width_(state, F(Body, 17)), room = w - 28 - sw - 24, nw = Math.Min(Width_(name, f) + 2, room * 0.6f);
        T(name, f, Ink, x + 28, y + 6, nw); T(about, F(Body, 17), Dim, x + 28 + nw + 14, y + 7, room - nw - 14); TR(state, F(Body, 17), c, x + w, y + 7);
    }

    // What the CI runners inside Linux are doing. Left out while no job runs.
    int CiRows(float room) { return Math.Min(snap.Jobs.Count, Math.Max(3, (int)((room - CiHead) / CiRow))); }
    const float CiHead = 58, CiRow = 38;
    static float CiHeight(int rows) { return rows == 0 ? 0 : CiHead + rows * CiRow; }
    void CiPart(float x, float y, float w, int rows)
    {
        int n = snap.Jobs.Count; if (rows == 0) return;
        T(Count(n, "CI job"), F(Big, 28), Ink, x, y + 10);
        int shown = n > rows ? rows - 1 : n; if (ciPage * shown >= n) ciPage = 0; int from = ciPage * shown, to = Math.Min(n, from + shown); float cy = y + CiHead;
        for (int i = from; i < to; i++, cy += CiRow)
        {
            Job j = snap.Jobs[i]; Rule(x, cy, w); Dot(Good, x + 2, cy + 14);
            Row(j.Name, j.Repo + (j.Repo != "" && j.Step != "" ? ", " : "") + j.Step, (DateTime.UtcNow - j.Since).TotalMinutes < 1 ? "under 1 min" : Ago(j.Since), Dim, x, cy, w);
        }
        if (n > shown) { cy = y + CiHead + shown * CiRow; Rule(x, cy, w); T(More(n, from, to), F(Body, 17), hover == "ci" ? Ink : Dim, x + 28, cy + 7); Tap("ci", x, cy + 2, w, 34, () => { ciPage++; Invalidate(); }); }
    }

    // With a CI user, Linux is expected to run all the time. Without one it is fine when it is off.
    void LinuxTool(float x, float y, float w)
    {
        bool ci = Config.CiUser != "";
        Tool(ci ? "Linux (CI)" : "Linux", !snap.Linux ? ci ? "Stopped" : "Off" : snap.CiJobs > 0 && snap.Jobs.Count == 0 ? "Job running" : (ci && snap.Jobs.Count == 0 ? "Ready, " : "Running, ") + Gb(snap.LinuxBytes), snap.Linux ? Good : ci ? Red : Dim, x, y, w);
    }
    static string More(int n, int from, int to) { return (from + 1) + "\u2013" + to + " of " + n + ". Show " + (to >= n ? "the first ones" : "the next ones"); }
    void Tool(string name, string state, Color c, float x, float y, float w) { Dot(c, x + 2, y + 8); T(name, F(BodyBold, 18), Ink, x + 24, y, w - 30); T(state, F(Body, 17), Dim, x + 24, y + 26, w - 30); }

    // Returns its height.
    float MemoryPart(float x, float y, float w, int rows)
    {
        T("Using the most memory", F(Big, 28), Ink, x, y);
        float cy = y + 52; var top = snap.Apps.OrderByDescending(a => a.Bytes).Take(rows).ToList(); long max = top.Count > 0 ? Math.Max(1, top[0].Bytes) : 1;
        foreach (AppUse a in top)
        {
            string mem = Gb(a.Bytes), c = a.Cpu >= 0.5 ? Math.Round(a.Cpu) + "% CPU" : "";
            T(Names.Of(a.Name), F(Body, 18), Ink, x, cy, w - 200); TR(mem, F(BodyBold, 18), Ink, x + w, cy); TR(c, F(Body, 16), Dim, x + w - 92, cy + 2);
            Fill(Line, x, cy + 27, w, 3, 1.5f); Fill(Dim, x, cy + 27, Math.Max(3, w * a.Bytes / max), 3, 1.5f); cy += 40;
        }
        return 52 + rows * 40;
    }

    // ---- how much of the week each AI account has left
    static Color LimitColor(double used, Color fine) { return used >= 90 ? Red : used >= 75 ? Amber : fine; }
    static bool Over(Limit l) { return l.Resets != DateTime.MinValue && l.Resets < DateTime.UtcNow; } // a new week began and T3 Code has not asked again yet
    static string PercentLeft(double used) { double left = 100 - used; return (left > 0 && left < 1 ? "<1" : Math.Floor(left).ToString()) + "%"; }
    static readonly string[] Providers = { "claudeAgent", "codex", "antigravity", "grok", "cursor" }; // cursor is Grok Build in T3 Code
    // Always in the same place: by provider, then by name. When not all of them fit, those with the most left are dropped.
    List<Limit> LimitOrder(int n)
    {
        return snap.Limits.OrderByDescending(l => Over(l) ? 0 : l.Used).Take(n).OrderBy(l => { int at = Array.IndexOf(Providers, l.Driver); return at < 0 ? Providers.Length : at; }).ThenBy(l => l.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }
    // T3 Code asks again every few minutes. After hours without an answer the number may be wrong.
    static bool Old(Limit l) { return (DateTime.UtcNow - l.Checked).TotalHours >= 6; }
    static string LimitReset(Limit l)
    {
        if (Over(l)) return l.Monthly ? "new month" : "new week"; if (Old(l)) { double h = (DateTime.UtcNow - l.Checked).TotalHours; return h < 48 ? (int)h + " h old" : (int)(h / 24) + " d old"; }
        if (l.Resets == DateTime.MinValue) return l.Monthly ? "monthly" : "";
        double min = (l.Resets - DateTime.UtcNow).TotalMinutes; if (min < 60) return "in " + Math.Max(1, (int)min) + " min";
        DateTime at = l.Resets.ToLocalTime(); double days = (at.Date - DateTime.Today).TotalDays; return days == 0 ? "today " + at.ToString("HH:mm") : days < 7 ? at.ToString("ddd HH:mm") : at.ToString("d MMM");
    }
    // Another weekly limit of the same account, only when it is running out.
    static string LimitExtra(Limit l) { return l.Extra == "" || Over(l) || l.ExtraUsed < 75 ? "" : PercentLeft(l.ExtraUsed) + " " + l.Extra; } // the number first, because a long name is cut off
    // Between the date and the network: a ring for each account, with the logo of its provider inside.
    void LimitsPart(float x, float w)
    {
        int n = Math.Min(snap.Limits.Count, (int)(w / 72)); if (n <= 0) return;
        float cell = Math.Min(116, w / n);
        foreach (Limit l in LimitOrder(n)) { LimitRing(l, x, cell); x += cell; }
    }
    // The logo and the number take turns, two seconds each.
    void LimitRing(Limit l, float x, float w)
    {
        const float y = 44, d = 52, thick = 4; bool over = Over(l), old = Old(l) && !over, full = l.Used >= 100 && !over; float mid = x + w / 2, rx = mid - d / 2; Color ink = full ? Dim : Ink;
        if (!Skip(rx, y, d, d))
        {
            var r = new RectangleF((rx + thick / 2) * k, (y + thick / 2) * k, (d - thick) * k, (d - thick) * k); float left = over ? 100 : 100 - (float)l.Used; LineCap cap = left >= 100 ? LineCap.Flat : LineCap.Round;
            using (var p = new Pen(full ? Color.FromArgb(110, Red) : Line, thick * k)) g.DrawEllipse(p, r); // nothing left: an empty ring in red
            if (left > 0) using (var p = new Pen(over ? Dim : LimitColor(l.Used, Accent), thick * k) { StartCap = cap, EndCap = cap }) g.DrawArc(p, r, -90, Math.Max(1, 3.6f * left));
            GraphicsPath logo = Logo.Of(l.Driver == "cursor" && l.Name.IndexOf("grok", StringComparison.OrdinalIgnoreCase) >= 0 ? "grok" : l.Driver); const float size = 19;
            if (!over && ticks / 2 % 2 == 1) Middle(PercentLeft(l.Used), F(BodyBold, 15.5f), old ? Dim : LimitColor(l.Used, Ink), mid + 2, y + d / 2 - 10.5f, d); // Windows draws small numbers a little narrower than it measures them
            else if (logo != null) using (var q = (GraphicsPath)logo.Clone()) using (var m = new Matrix(size / Logo.Size * k, 0, 0, size / Logo.Size * k, (mid - size / 2) * k, (y + (d - size) / 2) * k)) using (var b = new SolidBrush(ink)) { q.Transform(m); g.FillPath(b, q); }
            else Middle(l.Name.Substring(0, Math.Min(1, l.Name.Length)), F(BodyBold, 18), ink, mid, y + d / 2 - 12, d);
        }
        string extra = LimitExtra(l), when = LimitReset(l); float least = 11 / k, sp = Math.Max(14, least); Font small = F(Body, sp); // still readable on a small screen
        if (when.StartsWith("today ") && Width_(when, small) > w - 4) when = when.Substring(6);
        Middle(LimitShort(l), F(Body, Math.Max(15, least)), ink, mid, y + 57, w - 8); Middle(when, small, l.Used >= 75 && !over && !old ? Ink : Dim, mid, y + 78, w - 4);
        if (extra != "") Middle(extra, small, LimitColor(l.ExtraUsed, Dim), mid, y + 78 + sp + 4, w - 4);
    }
    // The logo tells the provider, so two accounts of the same one only need what sets them apart: "Claude (Work)" becomes "Work".
    string LimitShort(Limit l)
    {
        int a = l.Name.IndexOf('('), b = l.Name.LastIndexOf(')'); if (a < 1 || b < a + 2) return l.Name;
        return snap.Limits.Count(o => o.Driver == l.Driver) > 1 ? l.Name.Substring(a + 1, b - a - 1) : l.Name.Substring(0, a).Trim();
    }
    void Middle(string t, Font f, Color c, float mid, float y, float w) { float tw = Math.Min(w, Width_(t, f) + 1); T(t, f, c, mid - tw / 2, y, tw); }

    void WindowsPart(float x, float y, float w, float h, float row)
    {
        float cy = y; int all = snap.Windows.Count;
        T("Open windows", F(Big, 28), Ink, x, cy); if (all > 0) TR("Ctrl+Alt+D brings you back here", F(Body, 16), Dim, x + w, cy + 11); cy += 48;
        if (all == 0) { T("None. Open something from the bar below.", F(Body, 18), Dim, x, cy); return; }
        int fit = Math.Max(2, (int)((y + h + 12 - cy) / row)), shown = all > fit ? fit - 1 : all; if (winPage * shown >= all) winPage = 0; int from = winPage * shown, to = Math.Min(all, from + shown);
        for (int i = from; i < to; i++, cy += row)
        {
            Win q = snap.Windows[i]; string id = "w" + q.Handle; IntPtr hnd = q.Handle; bool hot = hover == id || hover == id + "x";
            if (hot) Fill(Hover, x - 10, cy - 6, w + 20, 38, 8);
            Bitmap ic = q.Icon; if (ic != null) g.DrawImage(ic, x * k, (cy + 1) * k, 22 * k, 22 * k); else T("\uE737", F(Icons, 20), Dim, x + 1, cy + 3);
            T(q.Title, F(Body, 18), hot ? Ink : Soft, x + 34, cy, w - 80);
            Tap(id, x - 10, cy - 6, w - 20, 38, () => OpenWindows.Show(hnd));
            T("\uE711", F(Icons, 14), hover == id + "x" ? Red : Dim, x + w - 16, cy + 6);
            Tap(id + "x", x + w - 28, cy - 6, 38, 38, () => { OpenWindows.Close(hnd); });
        }
        if (all > shown) { cy = y + 48 + shown * row; T(More(all, from, to), F(Body, 18), hover == "wins" ? Ink : Dim, x + 34, cy); Tap("wins", x - 10, cy - 6, w + 20, 38, () => { winPage++; Invalidate(); }); }
    }

    void EmulatorPart(float x, float y, float w, float H)
    {
        bool running = snap.EmulatorBytes > 0;
        string st = emuBusy ? emuText : !running ? "Off" : snap.Emulator == Emu.Ready ? "Ready" : snap.Emulator == Emu.Stuck ? "Not responding" : "Starting up";
        Color c = emuBusy || (running && snap.Emulator == Emu.Starting) ? Amber : !running ? Dim : snap.Emulator == Emu.Ready ? Good : snap.Emulator == Emu.Stuck ? Red : Amber;
        T("Android emulator", F(Big, 28), Ink, x, y); Dot(c, x + 2, y + 50); T(st + (running ? ", " + Gb(snap.EmulatorBytes) : ""), F(Body, 18), Dim, x + 22, y + 42);
        // switch
        float sx = x + w - 60, sy = y + 6; Switch_(running || emuBusy, sx, sy);
        Tap("emu", sx, sy, 60, 32, EmulatorToggle);
        float top = y + 88, ph = H - top - 64 - (Config.HasGaming ? 132 : 40), pw = ph * 0.45f; if (pw > w - 16) { pw = w - 16; ph = pw / 0.45f; } float px = x + (w - pw) / 2;
        Fill(Raised, x, top - 8, w, ph + 16, 28);
        lock (this)
        {
            var at = new Rectangle((int)Math.Round(px * k), (int)Math.Round(top * k), Math.Max(1, (int)Math.Round(pw * k)), Math.Max(1, (int)Math.Round(ph * k))); phoneSize = at.Size;
            if (phone != null && running)
            {
                if (!Skip(px, top, pw, ph)) using (var b = new TextureBrush(phone, WrapMode.Clamp)) using (var p = Round(at.X, at.Y, at.Width, at.Height, 22 * k))
                {
                    if (phone.Size != at.Size) b.ScaleTransform((float)at.Width / phone.Width, (float)at.Height / phone.Height); // only until the next picture
                    b.TranslateTransform(at.X, at.Y, MatrixOrder.Append); g.SmoothingMode = SmoothingMode.None; g.FillPath(b, p); g.SmoothingMode = SmoothingMode.AntiAlias;
                }
            }
            else
            {
                string a = emuBusy ? emuText : !running ? "The emulator is off" : "No picture yet", b = !running ? "Starting takes a minute or two." : "It appears when Android has started.";
                float my = top + ph / 2 - 30; T(a, F(BodyBold, 18), Ink, px + (pw - Width_(a, F(BodyBold, 18))) / 2, my); T(b, F(Body, 16), Dim, px + (pw - Width_(b, F(Body, 16))) / 2, my + 30);
                if (!running && !emuBusy) { float qx = px + (pw - 180) / 2; Fill(hover == "emuon" ? ButtonHot : Button_, qx, my + 72, 180, 48, 10); T("Turn on", F(BodyBold, 19), Ink, qx + (180 - Width_("Turn on", F(BodyBold, 19))) / 2, my + 84); Tap("emuon", qx, my + 72, 180, 48, EmulatorToggle); }
            }
        }
        if (running && snap.Emulator == Emu.Ready)
        {
            string a = (snap.EmulatorApp == "" ? "" : snap.EmulatorApp) + (snap.Remote ? (snap.EmulatorApp == "" ? "" : ", ") + "Computer connected" : "");
            T(a, F(Body, 16), Dim, x + Math.Max(0, (w - Width_(a, F(Body, 16))) / 2), top + ph + 16, w);
        }
    }

    void BottomBar(float x, float y, float left, float right, float w)
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); float bx = x - 16;
        if (Config.HasChats) bx = App_("T3 Code", "\uE8BD", bx, y, () => OpenPage("T3 Code", "http://127.0.0.1:" + Config.T3Port));
        bx = App_("Browser", "\uE774", bx, y, () => { if (Config.Browser != "") Launch("Browser", Config.Browser, ""); else OpenPage("Browser", "https://www.google.com/"); });
        bx = App_("Terminal", "\uE756", bx, y, () => Launch("Terminal", Config.Terminal, ""));
        if (Config.Editor != "") bx = App_(Config.EditorName, "\uE943", bx, y, () => Launch(Config.EditorName, Config.Editor, ""));
        bx = App_("Files", "\uE8B7", bx, y, () => Launch("Files", "explorer.exe", "/separate,\"" + home + "\""));
        bx = App_("Tasks", "\uE9D9", bx, y, () => Launch("Task Manager", "taskmgr.exe", ""));
        bx = App_("Settings", "\uE713", bx, y, () => Settings_("ms-settings:"));
        App_("Customise", "\uE790", bx, y, () => Tune(true));
        float rx = left + 12; float bw = 92;
        App_("Shut down", "\uE7E8", rx - bw, y, () => Power("Shut down?", "Shut down", "/s /t 0")); rx -= bw + 8;
        App_("Restart", "\uE777", rx - bw, y, () => Power("Restart?", "Restart", "/r /t 0")); rx -= bw + 8;
        rx -= 24; using (var p = new Pen(Line, Math.Max(1, k))) g.DrawLine(p, (rx + 8) * k, (y + 8) * k, (rx + 8) * k, (y + 56) * k); rx -= 12;
        App_("Show desktop", "\uE7F4", rx - bw - 14, y, () => ToDesktop(Mode.Desktop), bw + 14); rx -= bw + 38;
        bool auto = AtSignIn; App_(auto ? "Open at sign-in: on" : "Open at sign-in: off", auto ? "\uE73E" : "\uE7B5", rx - bw - 56, y, () => { AtSignIn = !AtSignIn; Say(AtSignIn ? "This screen now opens when you sign in." : "Your normal desktop now stays when you sign in.", false); }, bw + 56);

        if (!Config.HasGaming) return;
        bool busy = wanted != null || switching && mode == Mode.Work && gm.Phase != State.Off || gm.Busy; bool hot = hover == "game" && !busy;
        Fill(busy ? Raised : hot ? AccentHot : Accent, right, y, w, 64, 14);
        string t = gm.Phase == State.TurningOff ? "Starting work tools..." : busy ? "Switching..." : "Turn on Gaming mode"; Color ink = busy ? Dim : OnAccent; float tw = Width_(t, F(BodyBold, 21)), sx = right + (w - tw - 40) / 2;
        T("\uE7FC", F(Icons, 26), ink, sx, y + 20); T(t, F(BodyBold, 21), ink, sx + 40, y + 18);
        if (!busy) Tap("game", right, y, w, 64, GamingOn);
    }
    float App_(string name, string icon, float x, float y, Action go, float w = 92)
    {
        bool hot = hover == "a" + name; if (hot) Fill(Hover, x, y - 4, w, 72, 12);
        T(icon, F(Icons, 28), hot ? Ink : Soft, x + (w - 28) / 2, y + 4); T(name, F(Body, 16), hot ? Ink : Soft, x + (w - Width_(name, F(Body, 16))) / 2, y + 39);
        Tap("a" + name, x, y - 4, w, 72, go); return x + w + 2;
    }

    void Toast(float x, float y, float w)
    {
        Font f = F(Body, 18); float tw = Math.Min(w, Width_(toast, f) + 56); Fill(Hover, x, y, tw, 42, 10); Dot(toastBad ? Red : Good, x + 16, y + 16); T(toast, f, Ink, x + 38, y + 9, tw - 48);
    }

    void Dialog(float W, float H)
    {
        using (var b = new SolidBrush(Color.FromArgb(Look.Now.Light ? 120 : 190, 6, 7, 9))) g.FillRectangle(b, 0, 0, W * k + 1, H * k + 1);
        hits.Clear(); float w = 620, h = 268, x = (W - w) / 2, y = (H - h) / 2; Ask a = ask; Fill(Panel, x, y, w, h, 18);
        T(a.Title, F(Big, 30), Ink, x + 36, y + 32, w - 72);
        using (var b = new SolidBrush(Soft)) using (var fm = new StringFormat(StringFormat.GenericTypographic)) g.DrawString(a.Text, F(Body, 19), b, new RectangleF((x + 36) * k, (y + 84) * k, (w - 72) * k, 96 * k), fm);
        float yw = Width_(a.Yes, F(BodyBold, 19)) + 52, bx = x + w - 36 - yw, by = y + h - 36 - 48; Color c = a.Danger ? Red : Accent;
        Fill(hover == "yes" ? ControlPaint.Light(c, 0.3f) : c, bx, by, yw, 48, 10); T(a.Yes, F(BodyBold, 19), a.Danger ? Look.Now.OnRed : OnAccent, bx + 26, by + 12);
        Tap("yes", bx, by, yw, 48, () => { ask = null; focus = ""; hover = ""; a.Go(); Invalidate(); });
        float nw = 120; Fill(hover == "no" ? ButtonHot : Button_, bx - nw - 16, by, nw, 48, 10); T("Cancel", F(BodyBold, 19), Ink, bx - nw - 16 + (nw - Width_("Cancel", F(BodyBold, 19))) / 2, by + 12);
        Tap("no", bx - nw - 16, by, nw, 48, () => { ask = null; focus = ""; hover = ""; Invalidate(); });
    }

    void Switch_(bool on, float x, float y) { Fill(on ? Accent : Line, x, y, 60, 32, 16); Fill(on ? Look.Now.Knob : Dim, x + (on ? 32 : 4), y + 4, 24, 24, 12); }
    void SmallSwitch(bool on, float x, float y) { Fill(on ? Accent : Line, x, y, 48, 24, 12); if (!on) Outline(Dim, x, y, 48, 24, 12, 1); Fill(on ? Look.Now.Knob : Dim, x + (on ? 27 : 3), y + 3, 18, 18, 9); }
    void Outline(Color c, float x, float y, float w, float h, float r, float thick) { using (var p = new Pen(c, thick * k)) using (var q = Round(x * k, y * k, w * k, h * k, r * k)) g.DrawPath(p, q); }

    // ---------------------------------------------------------------- customise: panels and colors, over the right side so the rest shows each change at once

    const float TuneWidth = 480;
    void Tune(bool open) { bool byKey = focus != ""; tuning = open; hover = ""; focus = !byKey ? "" : open ? "tclose" : "aCustomise"; Invalidate(); }

    void Keep(params string[] keysAndValues)
    {
        Config.UseLook(); BackColor = Bg; Invalidate();
        try { Config.Save(Note.Dir, keysAndValues); } catch (Exception e) { Say("This change could not be saved: " + e.Message, true); }
    }
    void ToggleSaving() { Config.SavePower = !Config.SavePower; Saving.Changed(); Keep("save_power", Config.SavePower ? "" : "off"); string t = "Full power is coming back. This can take a few seconds."; if (!Config.SavePower && !Gaming) if (mode == Mode.Work) Say(t, false); else Balloon(t, true); }
    void KeepColors() { Keep("theme", Config.Theme, "accent", Config.Accent, "background", Config.Background, "text", Config.TextColor); }

    static int[] ownColors = new int[0];
    // Opens the color window of Windows after the click has ended.
    void Choose(Color now, Action<Color> done)
    {
        BeginInvoke((Action)(() =>
        {
            using (var d = new ColorDialog { Color = now, FullOpen = true, CustomColors = ownColors })
            {
                bool ok = d.ShowDialog(this) == DialogResult.OK; ownColors = d.CustomColors;
                if (ok) { done(d.Color); KeepColors(); }
            }
        }));
    }

    void TunePart(float W, float H)
    {
        hits.Clear(); float w = TuneWidth, x = W - w, m = x + 32, iw = w - 64, y = 36;
        Fill(Panel, x, -1, w + 2, H + 2, 0); using (var p = new Pen(ButtonHot, Math.Max(1, k))) g.DrawLine(p, x * k, 0, x * k, H * k);
        T("Customise", F(Big, 30), Ink, m - 1, y);
        if (hover == "tclose") Fill(ButtonHot, m + iw - 29, y + 2, 40, 40, 8);
        T("\uE711", F(Icons, 18), hover == "tclose" ? Ink : Dim, m + iw - 18, y + 13); Tap("tclose", m + iw - 29, y + 2, 40, 40, () => Tune(false));

        y += 72; T("Panels", F(BodyBold, 18), Dim, m, y); y += 34;
        foreach (string[] v in Config.Panels())
        {
            string part = v[0], id = "p" + part; bool on = Config.Shown(part);
            if (hover == id) Fill(Button_, m - 12, y, iw + 24, 38, 8);
            T(v[1], F(Body, 19), Ink, m, y + 6, iw - 80); SmallSwitch(on, m + iw - 48, y + 7);
            Tap(id, m - 12, y, iw + 24, 38, () => Keep("hide", Config.Show(part, !on))); y += 38;
        }
        if (Config.FoundGaming)
        {
            if (hover == "psave") Fill(Button_, m - 12, y, iw + 24, 38, 8);
            T("Save battery in Work mode", F(Body, 19), Ink, m, y + 6, iw - 80); SmallSwitch(Config.SavePower, m + iw - 48, y + 7); Tap("psave", m - 12, y, iw + 24, 38, ToggleSaving); y += 38;
        }

        y += 24; T("Theme", F(BodyBold, 18), Dim, m, y); y += 36;
        const float cw = 128, ch = 68; string chosen = Config.Theme == "" ? Look.Themes[0].Id : Config.Theme;
        for (int i = 0; i < Look.Themes.Length; i++)
        {
            Look.Theme t = Look.Themes[i]; string id = "t" + t.Id; bool sel = chosen == t.Id; Look l = sel ? Look.Now : Look.Make(t.Id, "", "", ""); float cx = m + i % 3 * (cw + 16), cy = y + i / 3 * (ch + 42);
            Fill(l.Bg, cx, cy, cw, ch, 10); T("Aa", F(Big, 24), l.Ink, cx + 14, cy + 9); Fill(l.Accent, cx + 14, cy + 48, 48, 6, 3); Fill(l.Dim, cx + 70, cy + 48, 28, 6, 3);
            Outline(sel ? Accent : hover == id ? Dim : ButtonHot, cx, cy, cw, ch, 10, sel ? 3 : 1);
            T(t.Name, F(sel ? BodyBold : Body, 16), sel || hover == id ? Ink : Dim, cx, cy + ch + 7, cw);
            // A theme brings all its colors, so colors chosen before are dropped.
            Tap(id, cx, cy, cw, ch + 30, () => { Config.Theme = t.Id; Config.Accent = Config.Background = Config.TextColor = ""; KeepColors(); });
        }
        y += 2 * (ch + 42) + 12;

        T("Colours", F(BodyBold, 18), Dim, m, y);
        if (Config.Accent + Config.Background + Config.TextColor != "")
        {
            string t = "Reset to theme colours"; float tw = Width_(t, F(Body, 16)) + 24; Fill(hover == "treset" ? ButtonHot : Button_, m + iw - tw, y - 4, tw, 32, 8); T(t, F(Body, 16), Ink, m + iw - tw + 12, y + 1);
            Tap("treset", m + iw - tw, y - 4, tw, 32, () => { Config.Accent = Config.Background = Config.TextColor = ""; focus = focus == "" ? "" : "tclose"; KeepColors(); });
        }
        y += 40; T("Accent", F(Body, 19), Ink, m, y + 3); float ax = m + iw - 7 * 32 - 6 * 12;
        foreach (Look.Accent_ a in Look.Accents)
        {
            string name = a.Id; Swatch("c" + name, Look.Now.Light ? a.OnLight : a.OnDark, ax, y, Look.Now.AccentId == name, () => { Config.Accent = name; KeepColors(); }); ax += 44;
        }
        bool own = Look.Now.AccentId == ""; Swatch("cown", own ? Accent : Button_, ax, y, own, () => Choose(Accent, c => Config.Accent = Look.Hex(c)));
        T(own ? "\uE70F" : "\uE710", F(Icons, 14), own ? OnAccent : Ink, ax + 9, y + 9);
        y += 38;
        Row("tbg", "Background", Bg, m, y, iw, c => Config.Background = Look.Hex(c)); y += 44;
        Row("ttext", "Text", Ink, m, y, iw, c =>
        {
            if (Look.Contrast(c, Bg) < 4.5) Say("That text colour is too hard to read on this background.", true); else Config.TextColor = Look.Hex(c);
        });

        y += 68; T("Updates", F(BodyBold, 18), Dim, m, y); y += 34; T("Version " + Updater.Current, F(Body, 19), Ink, m, y + 9);
        if (!demo && !Updater.Released) { TR("This copy does not update itself", F(Body, 16), Dim, m + iw, y + 12); return; }
        string u = UpdateText; bool idle = !fetching && !installing, main = idle && Updater.Staged != null, hot = idle && hover == "tupdate"; Font uf = F(main ? BodyBold : Body, 16); float uw = Width_(u, uf) + 32;
        Fill(main ? hot ? AccentHot : Accent : hot ? ButtonHot : Button_, m + iw - uw, y + 3, uw, 38, 8); T(u, uf, main ? OnAccent : idle ? Ink : Dim, m + iw - uw + 16, y + 11);
        if (idle) Tap("tupdate", m + iw - uw, y + 3, uw, 38, UpdateByHand);
    }
    void Swatch(string id, Color c, float x, float y, bool sel, Action go)
    {
        Fill(c, x, y, 32, 32, 16); if (sel) Outline(Ink, x - 4, y - 4, 40, 40, 20, 2); else if (hover == id) Outline(Dim, x - 4, y - 4, 40, 40, 20, 2);
        Tap(id, x - 5, y - 5, 42, 42, go);
    }
    void Row(string id, string name, Color c, float x, float y, float w, Action<Color> set)
    {
        if (hover == id) Fill(Button_, x - 12, y, w + 24, 44, 8);
        T(name, F(Body, 19), Ink, x, y + 9); TR(Look.Hex(c), F(Body, 16), Dim, x + w - 48, y + 12); Fill(c, x + w - 32, y + 6, 32, 32, 8); Outline(Dim, x + w - 32, y + 6, 32, 32, 8, 1);
        Tap(id, x - 12, y, w + 24, 44, () => Choose(c, set));
    }

    static Icon MakeIcon(Color c)
    {
        using (var b = new Bitmap(32, 32))
        {
            using (var q = Graphics.FromImage(b)) using (var p = Round(1, 3, 30, 26, 7)) using (var bg = new SolidBrush(c)) using (var w = new SolidBrush(Color.FromArgb(5, 26, 15)))
            { q.SmoothingMode = SmoothingMode.AntiAlias; q.FillPath(bg, p); q.FillRectangle(w, 8, 17, 4, 7); q.FillRectangle(w, 14, 12, 4, 12); q.FillRectangle(w, 20, 8, 4, 16); }
            return System.Drawing.Icon.FromHandle(b.GetHicon());
        }
    }

    // ---- pictures for checking the design: --shot file scene width height [folder with a config.ini]
    // The demo scenes hold made-up data only, so their pictures can be shown to anyone.
    static void Demo(string scene, Snap s)
    {
        bool all = scene == "demo-all", basic = scene == "demo-basic";
        Config.FoundChats = !basic && scene != "demo-nochats"; Config.FoundLinux = !basic; Config.FoundEmulator = !basic && scene != "demo-noemulator"; Config.FoundGaming = all || scene == "demo-noemulator" || scene == "demo-customise-all";
        Config.CiUser = all ? "runner" : ""; Config.Editor = "x"; Config.EditorName = "VS Code";
        s.Cpu = 23; s.RamTotal = 16L << 30; s.RamUsed = 9L << 30; s.DiskTotal = 512L << 30; s.DiskFree = 214L << 30; s.DiskBusy = 4; s.Network = "Wi-Fi"; s.Battery = 84; s.Charging = true; s.Volume = 0.6f;
        string[] apps = { "msedge", "Code", "node", "vmmemWSL", "MsMpEng", "dwm", "claude", "WindowsTerminal" };
        for (int i = 0; i < apps.Length; i++) if (s.Apps.Count < 9 && (Config.HasLinux || apps[i] != "vmmemWSL")) s.Apps.Add(new AppUse { Name = apps[i], Bytes = (long)(2100 / (i * 0.6 + 1)) << 20, Cpu = i == 2 ? 11 : i == 0 ? 4 : 0 });
        foreach (string t in new[] { "shop-app - Visual Studio Code", "Pull requests - Browser", "npm run dev - Terminal", "Design notes - Notepad" }) s.Windows.Add(new Win { Title = t, Handle = (IntPtr)(s.Windows.Count + 1) });
        s.Linux = Config.HasLinux; s.LinuxBytes = 750L << 20;
        if (all || scene == "demo-ci") foreach (string t in new[] { "Checks|shop-app|Run unit tests|7", "Build (android, release)|shop-app|Run ./gradlew assembleRelease --stacktrace|4", "review|shop-api|Run actions/checkout@v4|0" }) { string[] v = t.Split('|'); s.Jobs.Add(new Job { Name = v[0], Repo = v[1], Step = v[2], Since = DateTime.UtcNow.AddMinutes(-int.Parse(v[3])) }); }
        if (scene == "demo-ci") { Config.CiUser = "runner"; Config.FoundChats = false; }
        if (Config.HasLimits) foreach (string t in new[] { "Antigravity|64|2||antigravity", "Claude (Personal)|38|75||claudeAgent", "Claude (Work)|81|28|Fable|claudeAgent", "Codex|12|140||codex", "Grok|7|100||grok" })
        {
            string[] v = t.Split('|'); s.Limits.Add(new Limit { Name = v[0], Driver = v[4], Used = int.Parse(v[1]), Resets = DateTime.UtcNow.AddHours(int.Parse(v[2])), Checked = DateTime.UtcNow, Extra = v[3], ExtraUsed = v[3] == "" ? 0 : 22 });
        }
        if (!Config.HasChats) return;
        s.T3Up = s.ChatsKnown = s.Tunnel = true;
        s.Chats.Add(new Chat { Title = "Add dark mode to settings", Project = "shop-app", State = "running", Since = DateTime.UtcNow.AddMinutes(-12), NeedsYou = true });
        s.Chats.Add(new Chat { Title = "Fix the slow product search", Project = "shop-api", State = "running", Since = DateTime.UtcNow.AddMinutes(-34) });
        s.Chats.Add(new Chat { Title = "Write tests for checkout", Project = "shop-app", State = "queued", Since = DateTime.UtcNow });
    }

    public static void Shot(string file, string scene, int w, int h)
    {
        if (scene.StartsWith("demo") || scene == "welcome")
        {
            var e = new Dashboard { snap = new Snap(), welcome = scene == "welcome", tuning = scene.StartsWith("demo-customise"), demo = true, ticks = scene == "demo-numbers" ? 2 : 0 }; Demo(scene, e.snap);
            var rn = new Random(4); double c = 23; for (int i = 0; i < 90; i++) { c = Math.Max(6, Math.Min(70, c + rn.Next(-7, 8))); Push(e.cpu, c); Push(e.ram, 54 + i * 0.03); Push(e.disk, rn.Next(10) > 7 ? rn.Next(5, 40) : 2); }
            if (e.welcome) e.focus = "start"; Save(e, file, w, h); return;
        }
        var d = new Dashboard(); var s = new Snap(); var m = new Meter(); m.Processes(); Thread.Sleep(900); m.Totals(s); s.Apps = m.Processes(); T3Data.Read(s); if (Config.HasLimits) s.Limits = Limits.Read(LimitsDir); Sound.Read(s); Device(s); s.Windows = OpenWindows.List();
        if (scene == "off") s.Apps.RemoveAll(a => a.Name.StartsWith("qemu"));
        foreach (AppUse a in s.Apps) { if (a.Name == "qemu-system-x86_64-headless") s.EmulatorBytes = a.Bytes; if (a.Name == "vmmemWSL") { s.Linux = true; s.LinuxBytes = a.Bytes; } }
        try { if (scene != "off") { d.phone = Adb.Screen(); s.Emulator = Emu.Ready; s.EmulatorApp = Adb.AppName(Adb.Shell("dumpsys window displays | grep -m1 mCurrentFocus")); } } catch (Exception) { s.Emulator = Emu.Starting; }
        var rnd = new Random(4); double v = s.Cpu; for (int i = 0; i < 90; i++) { v = Math.Max(3, Math.Min(96, v + rnd.Next(-9, 10))); Push(d.cpu, v); Push(d.ram, 68 + i * 0.04); Push(d.disk, rnd.Next(10) > 7 ? rnd.Next(5, 45) : 2); }
        if (scene == "off") { s.EmulatorBytes = 0; s.Emulator = Emu.Off; s.Chats.Clear(); s.Helpers = 0; s.Windows.Clear(); }
        if (scene == "full")
        {
            for (int i = 0; i < 9; i++) s.Chats.Add(new Chat { Title = "A chat with a really long title that goes on and on, number " + i + ", about the settings screen redesign", Project = "project-" + i, State = i % 4 == 0 ? "queued" : "running", Since = DateTime.UtcNow.AddMinutes(-i * 47), NeedsYou = i == 5 });
            for (int i = 0; i < 12; i++) s.Windows.Add(new Win { Title = "Document " + i + " with a long window title - Visual Studio Code - Administrator", Handle = (IntPtr)(i + 1) });
            for (int i = 0; i < 7; i++) s.Jobs.Add(new Job { Name = "Integration tests on every device (" + i + ", release)", Repo = "project-" + i, Step = "Run a step with a long name that does not fit", Since = DateTime.UtcNow.AddMinutes(-i * 33) });
            s.Remote = true; s.EmulatorApp = "com.example.averylongpackagename.development.debug"; d.Say("Windows kept its desktop open. It is still running behind this screen.", true);
        }
        d.snap = s; if (scene == "ask") d.GamingOn(); if (scene == "hover") { d.hover = "aFiles"; d.focus = "game"; }
        Save(d, file, w, h);
    }
    static void Save(Dashboard d, string file, int w, int h)
    {
        using (var b = new Bitmap(w, h)) { using (var q = Graphics.FromImage(b)) d.Draw(q, new Size(w, h)); b.Save(file); }
    }
}

class Job { public string Name = "", Repo = "", Step = ""; public DateTime Since; }

static class Linux
{
    // Finds every GitHub Actions runner that has a job (its Runner.Worker process) and reads the job, repository and current step from that runner's own log.
    // Output, separated by tabs: "job", seconds, repository, job, step. Then "other" and the number of programs of the CI user when no runner is there, for other CI systems:
    // without its login session ("-bash" is an idle login shell, a job's own bash has another name).
    const string Script = @"
all=$(ps -eo pid=,etimes=,args=)
printf '%s\n' ""$all"" | grep -E '/Runner\.Worker( |$)' | while read -r pid age rest; do
  exe=$(readlink /proc/$pid/exe) || continue
  case $exe in */Runner.Worker) ;; *) continue ;; esac
  log=$(ls -t ""${exe%/*/*}""/_diag/Worker_*.log 2>/dev/null | head -n 1)
  job= repo= step=
  if [ -n ""$log"" ]; then
    job=$(sed -n 's/^ *""jobDisplayName"": *""\(.*\)"",* *$/\1/p;T;q' ""$log"")
    repo=$(sed -n '/""k"": *""repository""/{n;s/^ *""v"": *""\(.*\)"",* *$/\1/p;T;q}' ""$log"")
    step=$(grep -a ""Processing step: DisplayName='"" ""$log"" | tail -n 1 | sed ""s/.*DisplayName='\(.*\)'.*/\1/"")
  fi
  printf 'job\t%s\t%s\t%s\t%s\n' ""$age"" ""$repo"" ""$job"" ""$(printf %s ""$step"" | tr '\t' ' ')""
done
n=0
printf '%s\n' ""$all"" | grep -qE '/Runner\.Listener( |$)' || n=$(ps -u USER -o comm=,args= | grep -vcE '^(systemd|\(sd-pam\)|sshd|dbus)|^bash +-bash$')
printf 'other\t%s\n' ""$n""
";

    // Only asked while Linux already runs, so this never starts it.
    public static void Read(Snap x)
    {
        // In base64, because quotes do not survive the way through wsl.exe.
        string code = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(Script.Replace("\r", "").Replace("USER", Config.CiUser)));
        var i = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "wsl.exe"), "-d " + Config.Distro + " -u root -- sh -c \"echo " + code + " | base64 -d | sh\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardInput = true, StandardOutputEncoding = System.Text.Encoding.UTF8 };
        using (var p = Process.Start(i)) { p.StandardInput.Close(); var t = p.StandardOutput.ReadToEndAsync(); if (!p.WaitForExit(8000)) { p.Kill(); return; } Parse(t.Result, x); }
    }

    public static void Parse(string text, Snap x)
    {
        var jobs = new List<Job>(); int other = -1;
        foreach (string line in text.Split('\n'))
        {
            string[] v = line.TrimEnd('\r').Split('\t'); int n;
            if (v.Length < 2 || !int.TryParse(v[1], out n)) continue;
            if (v[0] == "other") other = n;
            // Right after its start a runner has not written the names yet.
            if (v[0] == "job" && v.Length == 5) jobs.Add(new Job { Since = DateTime.UtcNow.AddSeconds(-n), Repo = v[2].Substring(v[2].LastIndexOf('/') + 1), Name = v[3] == "" ? "Starting" : Plain(v[3]), Step = v[4] });
        }
        if (other < 0) return; // cut off
        x.Jobs = jobs.OrderBy(j => j.Since).ToList(); x.CiJobs = Math.Max(other, jobs.Count); x.JobsAt = DateTime.UtcNow;
    }
    // The job's name comes out of JSON.
    static string Plain(string t)
    {
        return System.Text.RegularExpressions.Regex.Replace(t, @"\\(u([0-9a-fA-F]{4})|.)", m => m.Groups[2].Success ? ((char)Convert.ToInt32(m.Groups[2].Value, 16)).ToString() : "nrtbf".Contains(m.Groups[1].Value) ? " " : m.Groups[1].Value);
    }
}

static class Program
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int RegisterWindowMessage(string s);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    public static string Title = "Work mode"; public static int ShowMessage, QuitMessage, TrayMessage, UpdateMessage;
    public static string ReadyName, TestArgs = "", Back; // Back: how the version before an update was open: front, behind or desktop
    public static void LetOthersToFront() { AllowSetForegroundWindow(-1); }

    [STAThread]
    static int Main(string[] a)
    {
        int u = Array.IndexOf(a, "--updated"); if (u >= 0) { Back = u + 1 < a.Length ? a[u + 1] : "front"; a = a.Take(u).ToArray(); }
        string cmd = a.Length > 0 ? a[0] : "";
        if (cmd == "--guard") { DesktopShell.Guard(int.Parse(a[1]), a.Length > 2 ? (IntPtr)long.Parse(a[2]) : IntPtr.Zero); return 0; }
        SetProcessDPIAware();
        if (cmd == "--engine-config") { Config.CodeFolders = T3Data.Folders; Config.Load(Note.Dir); Config.WriteEngineIni(a[1]); return 0; }
        if (cmd == "--if-gaming") try { State s = State.Load(Config.DataDir); if (s.Phase == State.Off) return 0; } catch (Exception) { }
        if (cmd == "--shot") { Config.Load(a.Length > 5 ? a[5] : a[2].StartsWith("demo") ? Path.Combine(Note.Dir, "none") : Note.Dir); // demo pictures do not show the settings of this PC
            Dashboard.Shot(a[1], a[2], int.Parse(a[3]), int.Parse(a[4])); return 0; }
        if (cmd == "--test") { Config.DataDir = a[1]; Note.Dir = a[1]; DesktopShell.Pretend = true; Dashboard.Requests = Path.Combine(a[1], "requests.txt"); TestArgs = "--test \"" + a[1] + "\" " + a[2] + " "; if (a.Length > 3) { Updater.Site = a[3]; TestArgs += a[3] + " "; } }
        // Each test run has its own name everywhere, so it is never mistaken for the real one or for another test.
        string name = cmd == "--test" ? a[2] : "WorkMode"; if (cmd == "--test") Title = name;
        ShowMessage = RegisterWindowMessage(name + ".Show"); QuitMessage = RegisterWindowMessage(name + ".Quit"); TrayMessage = RegisterWindowMessage(name + ".Tray"); UpdateMessage = RegisterWindowMessage(name + ".Update"); ReadyName = @"Local\" + name + ".Ready";
        try { System.Runtime.ProfileOptimization.SetProfileRoot(Note.Dir); System.Runtime.ProfileOptimization.StartProfile("startup.jit"); } catch (Exception) { } // Windows remembers what the last start needed and prepares it on another core
        Config.Load(Note.Dir); if (cmd == "--test") Config.FoundGaming = true;
        bool first;
        using (var m = new Mutex(true, @"Local\" + name, out first))
        {
            if (!first && cmd == "--if-gaming") return 0;
            if (!first && Back != null) first = TakeOver(m);
            if (!first) { AllowSetForegroundWindow(-1); PostMessage((IntPtr)0xFFFF, cmd == "--quit" ? QuitMessage : ShowMessage, IntPtr.Zero, IntPtr.Zero); return 0; }
            if (cmd == "--quit") return 0;
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (o, e) => Note.Write("ERROR " + e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (o, e) => Note.Write("CRASH " + e.ExceptionObject);
            Note.Write("started " + cmd); Application.Run(new Dashboard()); bool b = Config.StopsChats; Note.Write("ended"); // waits for the lookup in OnLoad: ending in the middle of it can leave the process hanging
        }
        return 0;
    }

    // Tells the old version that this one works, then gets the name the moment the old one ends. So the guard never sees a gap.
    static bool TakeOver(Mutex m)
    {
        EventWaitHandle ready; if (EventWaitHandle.TryOpenExisting(ReadyName, out ready)) using (ready) ready.Set();
        try { return m.WaitOne(30000); } catch (AbandonedMutexException) { return true; }
    }
}
