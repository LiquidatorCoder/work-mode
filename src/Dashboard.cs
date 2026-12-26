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

partial class Dashboard : Form
{
    enum Mode { Work, Desktop, Gaming }
    class Hit { public RectangleF R; public Action Go; public string Id; }
    class Ask { public string Title, Text, Yes, Other; public Action Go, GoOther; public bool Danger; }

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
    string wanted; DateTime wantedUntil; bool emuBusy; string emuText = ""; int winPage;
   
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
        mode = Mode.Work; wake.Set(); tray.Visible = false; Refresh(); ReadMenu(); // so the drawer and the search have the apps at once
        if (!DesktopShell.IsOpen) { Keys_(true); EnsureGuard(); return; }
        string wait = DesktopShell.Wait; closeLater = wait != null;
        if (closeLater) { Say(wait, false); return; } // Tick tries again
        switching = true; EnsureGuard();
        Later(DesktopShell.Close, ok =>
        {
            switching = false; Keys_(true);
            if (!ok) Say("The Windows desktop is still running behind this screen.", true);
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
            mode = to; tray.Visible = true; Hide(); front = false; ask = null; tuning = false; drawer = false; find = null;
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
        if (Updater.Staged == null || ask != null || tuning || drawer || find != null || emuBusy || closeLater || wanted != null) return;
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

    void PowerMenu()
    {
        int n = snap.Chats.Count; Func<string, Action> run = args => () => { if (Requests == null) Process.Start(new ProcessStartInfo("shutdown.exe", args) { UseShellExecute = false, CreateNoWindow = true }); };
        ask = new Ask { Title = "Turn off this PC?", Text = (n > 0 ? "This interrupts " + Count(n, "running chat") + ". " : ChatsUnknown ? "This interrupts any running chats. " : "") + "Save your work first.", Yes = "Shut down", Go = run("/s /t 0"), Other = "Restart", GoOther = run("/r /t 0"), Danger = n > 0 };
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
        if (id != hover) { if (find != null && ask == null) { int at = Matches().FindIndex(f => f.Id == id); if (at >= 0) { findAt = at; hover = id; Cursor = Cursors.Hand; Invalidate(); return; } } string old = hover; hover = id; Cursor = h != null && h.Go != null ? Cursors.Hand : Cursors.Default; Repaint(old); Repaint(id); }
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
        else if (h == null && find != null && ask == null) FindClose();
        else if (h == null && drawer && ask == null) Drawer(false);
        else if (h == null && tuning && ask == null && e.X < ClientSize.Width - TuneWidth * k) Tune(false);
    }
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (drawer && ask == null) { DrawerScroll(e.Delta > 0 ? -2 : 2); return; }
        Hit h = At(e.Location); if (h != null && h.Id == "volume") { Sound.Set(snap.Volume + (e.Delta > 0 ? 0.04f : -0.04f)); Peek(); }
    }
    protected override bool ProcessCmdKey(ref Message m, Keys key)
    {
        if (drawer && ask == null && DrawerKey(key)) return true;
        if (find != null && ask == null) return FindKey(key) || base.ProcessCmdKey(ref m, key);
        if (key == Keys.Escape && welcome) { Quit(); return true; }
        if (key == Keys.Escape && tuning && ask == null) { Tune(false); return true; }
        if (key == Keys.Escape) { ask = null; focus = ""; Invalidate(); return true; }
        if (key == Keys.Tab || key == (Keys.Tab | Keys.Shift))
        {
            var l = hits.Where(h => h.Go != null).ToList(); if (l.Count == 0) return true;
            int i = l.FindIndex(h => h.Id == focus); i = key == Keys.Tab ? (i + 1) % l.Count : (i <= 0 ? l.Count : i) - 1;
            focus = l[i].Id; Invalidate(); return true;
        }
        if (key == Keys.Enter && focus == "" && ask == null && !tuning && !drawer && !welcome) { Chat c = Config.HasChats ? snap.Chats.FirstOrDefault(q => q.NeedsYou) : null; if (c != null) OpenChat(c); return true; }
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
        hits.Clear(); g.Clear(Bg); g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAlias;
        const float M = 56;
        if (welcome) { Welcome(W, H); if (toast != "") Toast(M, H - 80, W - 2 * M); return; }
        Screen_(W, H, M);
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

    void Toast(float x, float y, float w)
    {
        Font f = F(Body, 18); float tw = Math.Min(w, Width_(toast, f) + 56); Fill(Hover, x, y, tw, 48, 14); Dot(toastBad ? Red : Good, x + 20, y + 19); T(toast, f, Ink, x + 42, y + 12, tw - 54);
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
        if (a.Other != null)
        {
            float ow = Width_(a.Other, F(BodyBold, 19)) + 52; bx -= ow + 16; Fill(hover == "other" ? ButtonHot : Button_, bx, by, ow, 48, 10); T(a.Other, F(BodyBold, 19), Ink, bx + 26, by + 12);
            Tap("other", bx, by, ow, 48, () => { ask = null; focus = ""; hover = ""; a.GoOther(); Invalidate(); });
        }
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
            if (hover == id) Fill(Button_, m - 12, y, iw + 24, 34, 8);
            T(v[1], F(Body, 18), Ink, m, y + 5, iw - 80); SmallSwitch(on, m + iw - 48, y + 5);
            Tap(id, m - 12, y, iw + 24, 34, () => Keep("hide", Config.Show(part, !on))); y += 34;
        }
        if (Config.FoundGaming)
        {
            if (hover == "psave") Fill(Button_, m - 12, y, iw + 24, 34, 8);
            T("Save battery in Work mode", F(Body, 18), Ink, m, y + 5, iw - 80); SmallSwitch(Config.SavePower, m + iw - 48, y + 5); Tap("psave", m - 12, y, iw + 24, 34, ToggleSaving); y += 34;
        }
        bool auto = !demo && AtSignIn; if (hover == "psign") Fill(Button_, m - 12, y, iw + 24, 34, 8);
        T("Open Work mode at sign-in", F(Body, 18), Ink, m, y + 5, iw - 80); SmallSwitch(auto, m + iw - 48, y + 5); Tap("psign", m - 12, y, iw + 24, 34, () => { AtSignIn = !AtSignIn; Invalidate(); }); y += 34;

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
        if (scene == "demo-busy") { s.RamUsed = (long)(15.6 * (1L << 30)); s.Cpu = 97; s.DiskBusy = 96; }
        if (scene == "demo-phone") { s.EmulatorBytes = 2600L << 20; s.Emulator = Emu.Ready; s.EmulatorApp = "com.example.shop"; }
        if (!Config.HasChats) return;
        s.T3Up = s.ChatsKnown = s.Tunnel = true;
        if (scene == "demo-quiet") return;
        s.Chats.Add(new Chat { Title = "Add dark mode to settings", Project = "shop-app", State = "running", Since = DateTime.UtcNow.AddMinutes(-12), NeedsYou = scene != "demo-calm" });
        s.Chats.Add(new Chat { Title = "Fix the slow product search", Project = "shop-api", State = "running", Since = DateTime.UtcNow.AddMinutes(-34) });
        s.Chats.Add(new Chat { Title = "Write tests for checkout", Project = "shop-app", State = "queued", Since = DateTime.UtcNow });
    }

    public static void Shot(string file, string scene, int w, int h)
    {
        if (scene.StartsWith("demo") || scene == "welcome")
        {
            var e = new Dashboard { snap = new Snap(), welcome = scene == "welcome", tuning = scene.StartsWith("demo-customise"), demo = true }; Demo(scene, e.snap);
            var rn = new Random(4); double c = 23; for (int i = 0; i < 90; i++) { c = Math.Max(6, Math.Min(70, c + rn.Next(-7, 8))); Push(e.cpu, c); Push(e.ram, 54 + i * 0.03); Push(e.disk, rn.Next(10) > 7 ? rn.Next(5, 40) : 2); }
            if (scene == "demo-find") e.find = "s"; if (scene == "demo-hover") e.hover = "chat/1"; if (scene == "demo-power") e.PowerMenu();
            if (scene == "demo-apps") { e.drawer = true; menu = "Calculator|Calendar|Camera|Clock|Docker Desktop|Figma|Firefox|Git Bash|GIMP|Inkscape|Notepad|Obsidian|Paint|Photos|Postman|PowerShell|Snipping Tool|Spotify|Steam|Terminal|VLC media player|Voice Recorder|Weather|WinRAR|Zoom".Split('|').Select(t => new Found { Id = "f" + t, Title = t, Kind = "App", Icon = "\uE71D" }).ToList(); }
            if (e.welcome) e.focus = "start"; Save(e, file, w, h); return;
        }
        var d = new Dashboard(); var s = new Snap(); var m = new Meter(); m.Processes(); Thread.Sleep(900); m.Totals(s); s.Apps = m.Processes(); T3Data.Read(s); if (Config.HasLimits) s.Limits = Limits.Read(LimitsDir); Sound.Read(s); Device(s); s.Windows = OpenWindows.List();
        if (scene == "off") s.Apps.RemoveAll(a => a.Name.StartsWith("qemu"));
        foreach (AppUse a in s.Apps) { if (a.Name == "qemu-system-x86_64-headless") s.EmulatorBytes = a.Bytes; if (a.Name == "vmmemWSL") { s.Linux = true; s.LinuxBytes = a.Bytes; } }
        try { if (scene != "off") { d.phone = Adb.Screen(); s.Emulator = Emu.Ready; s.EmulatorApp = Adb.AppName(Adb.Shell("dumpsys window displays | grep -m1 mCurrentFocus")); } } catch (Exception) { s.Emulator = Emu.Starting; }
        if (s.Linux && Config.HasLinux && Config.CiUser != "") try { Linux.Read(s); } catch (Exception e) { Note.Write("picture: " + e.Message); }
        for (int i = 0; i < 90; i++) { m.Totals(s); Push(d.cpu, s.Cpu); Push(d.ram, 100.0 * s.RamUsed / Math.Max(1, s.RamTotal)); Push(d.disk, s.DiskBusy); Thread.Sleep(150); }
        if (scene == "off") { s.EmulatorBytes = 0; s.Emulator = Emu.Off; s.Chats.Clear(); s.Helpers = 0; s.Windows.Clear(); }
        if (scene == "full")
        {
            for (int i = 0; i < 9; i++) s.Chats.Add(new Chat { Title = "A chat with a really long title that goes on and on, number " + i + ", about the settings screen redesign", Project = "project-" + i, State = i % 4 == 0 ? "queued" : "running", Since = DateTime.UtcNow.AddMinutes(-i * 47), NeedsYou = i == 5 });
            for (int i = 0; i < 12; i++) s.Windows.Add(new Win { Title = "Document " + i + " with a long window title - Visual Studio Code - Administrator", Handle = (IntPtr)(i + 1) });
            for (int i = 0; i < 7; i++) s.Jobs.Add(new Job { Name = "Integration tests on every device (" + i + ", release)", Repo = "project-" + i, Step = "Run a step with a long name that does not fit", Since = DateTime.UtcNow.AddMinutes(-i * 33) });
            s.Remote = true; s.EmulatorApp = "com.example.averylongpackagename.development.debug"; d.Say("The Windows desktop is still running behind this screen.", true);
        }
        d.snap = s; if (scene == "ask") d.GamingOn(); if (scene == "hover") { d.hover = "aFiles"; d.focus = "game"; } if (scene == "find") { d.ReadMenu(); Thread.Sleep(1500); d.find = "ed"; } if (scene == "apps") { d.ReadMenu(); for (int i = 0; i < 100 && menu.Count == 0; i++) Thread.Sleep(100); d.drawer = true; foreach (Found f in menu.OrderBy(q => q.Title).Take(44)) try { LoadPicture(f.Link); } catch (Exception) { } }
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
