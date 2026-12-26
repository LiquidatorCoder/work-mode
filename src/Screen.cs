using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

// The screen in Work mode. It answers three questions, in this order: does anything need me, what is running, and is the PC all right.
// Accent stands for work that is running, amber and red for something to look at. Everything else stays grey.
partial class Dashboard
{
    const float SideWidth = 480, DockHeight = 76;
    Color Faint { get { return Look.Now.Shade(0.13); } }
    bool Working { get { return Config.HasChats || snap.Jobs.Count > 0; } } // without chats and CI jobs the open windows get the large panel

    void Screen_(float W, float H, float M)
    {
        float right = tuning ? W - TuneWidth - 40 : W - M, dock = H - 32 - DockHeight; // everything stays clear of the customise panel, so each change shows
        bool wins = Config.Shown("windows"), shelf = wins && Working, side = Config.Shown("meters") || Config.Shown("memory") || Config.HasLimits;
        float top = 132, floor = dock - 28 - (shelf ? 72 : 0);
        TopBar(M, right);

        bool running = snap.EmulatorBytes > 0 || emuBusy; float edge = right;
        if (Config.HasEmulator && running && !tuning) { float pw = (floor - top - 60) * 0.45f; PhonePart(right - pw, top, pw, floor); edge -= pw + 48; }

        float w = side ? edge - M - SideWidth - 56 : edge - M;
        float y = Headline(M, top - 12, w) + 32, foot = Tools_().Count > 0 || Config.HasEmulator && !running ? 56 : 0;
        if (Working) WorkPart(M, y, w, floor - foot - y); else if (wins) WindowsPart(M, y, w, floor - foot - y);
        if (foot > 0) ToolsPart(M, floor - 34, w, !running);
        if (side) SidePart(edge - SideWidth, top, SideWidth, floor);
        if (shelf) Shelf(M, dock - 28 - 48, right - M);
        DockPart(M, dock, right);

        if (tuning) TunePart(W, H);
        if (find != null && ask == null) FindPart(W, H);
        if (ask != null) Dialog(W, H);
    }

    // ---------------------------------------------------------------- top: time, search, network, sound and battery

    void TopBar(float x, float right)
    {
        string t = DateTime.Now.ToString("HH:mm"); T(t, F(Big, 34), Ink, x - 1, 40); T(DateTime.Now.ToString("dddd d MMMM"), F(Body, 18), Dim, x + Width_(t, F(Big, 34)) + 18, 53);
        float w = 500, sx = (x + right - w) / 2; bool hot = hover == "find";
        if (toast != "") { w = Math.Min(right - x - 800, Width_(toast, F(Body, 18)) + 60); Toast((x + right - w) / 2, 38, w); } // a message takes the place of the search field for a moment, so it never covers anything
        else { Fill(hot ? Hover : Raised, sx, 38, w, 48, 14); T("\uE721", F(Icons, 18), Dim, sx + 18, 53); T("Type to open any app, window or chat", F(Body, 18), hot ? Soft : Dim, sx + 50, 50); Tap("find", sx, 38, w, 48, () => Find("")); }

        float rx = right; const float y = 51; Font f = F(BodyBold, 18);
        if (snap.Battery >= 0)
        {
            t = snap.Battery + "%"; TR(t, f, snap.Battery < 20 && !snap.Charging ? Red : Ink, rx, y); rx -= Width_(t, f) + 10;
            TR(snap.Charging ? "\uE945" : "\uE83F", F(Icons, 19), Dim, rx, y + 2); rx -= 19 + 32;
        }
        if (snap.Volume >= 0)
        {
            float vw = 110; rx -= vw; float v = snap.Muted ? 0 : snap.Volume; bool on = hover == "volume";
            Fill(Button_, rx, 60, vw, 5, 2.5f); if (v > 0.01f) Fill(on ? Ink : Soft, rx, 60, vw * v, 5, 2.5f); Fill(Ink, rx + vw * v - 7, 55.5f, 14, 14, 7);
            hits.Add(new Hit { Id = "volume", R = new RectangleF(rx * k, 42 * k, vw * k, 42 * k) });
            T(snap.Muted ? "\uE74F" : "\uE767", F(Icons, 19), hover == "mute" ? Ink : Dim, rx - 36, y + 2); Tap("mute", rx - 44, 43, 36, 38, () => { Sound.ToggleMute(); Peek(); }); rx -= 36 + 32;
        }
        if (snap.Network != "")
        {
            float a = Width_(snap.Network, f); TR(snap.Network, f, snap.Network == "Offline" ? Red : Ink, rx, y);
            T(snap.Network == "Wired" ? "\uE839" : "\uE701", F(Icons, 19), hover == "net" ? Ink : Dim, rx - a - 30, y + 2); Tap("net", rx - a - 38, 43, a + 46, 38, () => Settings_("ms-settings:network"));
        }
    }

    // ---------------------------------------------------------------- the headline: two sentences instead of numbers to add up

    static string Are(int n) { return n == 1 ? " is " : " are "; }
    void Sentences(out string a, out string b, out Color c)
    {
        c = Ink; int n = snap.Chats.Count, need = snap.Chats.Count(q => q.NeedsYou), run = snap.Chats.Count(q => !q.NeedsYou && q.State == "running"), jobs = snap.Jobs.Count;
        string ci = jobs == 0 ? "" : Count(jobs, "CI job") + Are(jobs) + "running."; b = "Nothing needs you.";
        if (!Working)
        {
            int w = snap.Windows.Count; b = !Config.Shown("windows") ? "" : w == 0 ? "No windows are open." : Count(w, "window") + Are(w) + "open."; a = Verdict(out c) + ".";
        }
        else if (!Config.HasChats) a = ci;
        else if (!snap.T3Up) { a = "T3 Code is not running."; b = "It should start within a few minutes."; }
        else if (!snap.ChatsKnown) { a = "Chats can\u2019t be read right now."; b = "This can happen after a T3 Code update."; }
        else if (need > 0) { a = need == 1 ? "1 chat needs your answer." : need + " chats need your answer."; c = Amber; b = run > 0 ? run + " more" + Are(run) + "working." : ci != "" ? ci : "Nothing else is running."; }
        else if (run > 0) a = Count(run, "chat") + Are(run) + "working.";
        else if (n > 0) a = Count(n, "chat") + Are(n) + "about to start.";
        else if (jobs > 0) a = ci;
        else { a = "No chats are running."; }
    }
    float Headline(float x, float y, float w)
    {
        string a, b; Color c; Sentences(out a, out b, out c); float px = 54; while (px > 30 && Math.Max(Width_(a, F(Big, px)), Width_(b, F(Big, px))) > w) px -= 4;
        T(a, F(Big, px), c, x, y, w); if (b == "") return y + px * 1.2f;
        T(b, F(Big, px), Dim, x, y + px * 1.18f, w); return y + px * 2.38f;
    }

    // ---------------------------------------------------------------- running work, on one time line that ends now

    class Lane { public string Id, Icon, Title, About, State; public Color Color; public DateTime Since; public bool Runs, Needs; public Action Go; }
    List<Lane> Lanes()
    {
        var l = new List<Lane>();
        foreach (Chat c in snap.Chats.OrderByDescending(q => q.NeedsYou).ThenBy(q => q.State == "running" ? 0 : 1).ThenBy(q => q.Since))
        {
            Chat q = c; bool runs = c.NeedsYou || c.State == "running";
            l.Add(new Lane { Id = "chat" + c.Id + "/" + l.Count, Icon = "\uE8BD", Title = c.Title, About = c.Project + (c.NeedsYou ? " \u00B7 started " + (Ago(c.Since) == "just now" ? "just now" : Ago(c.Since) + " ago") : ""), Runs = runs, Needs = c.NeedsYou, Since = c.Since, Color = c.NeedsYou ? Amber : Accent, Go = () => OpenChat(q), State = runs ? Ago(c.Since) : c.State == "waiting" ? "Waiting" : c.State == "queued" ? "Queued" : "Starting" });
        }
        if (Config.HasLinux || !Config.HasChats) foreach (Job j in snap.Jobs) l.Add(new Lane { Id = "ci" + l.Count, Icon = "\uE9F5", Title = j.Name, About = j.Repo + (j.Repo != "" && j.Step != "" ? " \u00B7 " : "") + j.Step, Runs = true, Since = j.Since, Color = Dim, State = Ago(j.Since) });
        return l;
    }
    void OpenChat(Chat c)
    {
        string url = "http://127.0.0.1:" + Config.T3Port, home = T3Data.Environment_(); if (home != "" && Regex.IsMatch(c.Id, @"^[\w-]+$")) url += "/" + home + "/" + c.Id;
        OpenPage("the chat", url);
    }

    static readonly int[] Spans = { 10, 20, 40, 60, 120, 240, 480, 960, 1440, 2880 };
    static string Back(double min) { return min < 60 ? Math.Round(min) + " min" : (min / 60).ToString("0.#", CultureInfo.InvariantCulture) + " h"; }
    int lanePage;
    void WorkPart(float x, float y, float w, float h)
    {
        const float pad = 28; Fill(Raised, x, y, w, h, 20);
        List<Lane> all = Lanes(); int n = all.Count, jobs = all.Count(l => l.Id.StartsWith("ci")), chats = n - jobs; float hy = y + 22;
        string head = n == 0 ? "Running now" : (chats > 0 ? Count(chats, "chat") : "") + (chats > 0 && jobs > 0 ? ", " : "") + (jobs > 0 ? Count(jobs, "CI job") : "");
        T(head, F(BodyBold, 18), Ink, x + pad, hy); if (snap.Helpers > 0) T(Count(snap.Helpers, "helper agent"), F(Body, 17), Dim, x + pad + Width_(head, F(BodyBold, 18)) + 14, hy + 1);
        if (n == 0)
        {
            bool can = snap.T3Up; string t = !can ? "Your chats show up here when T3 Code runs." : "Chats you start on any device show up here."; float my = y + h / 2 - 40;
            Middle(t, F(Body, 19), Dim, x + w / 2, my, w - 2 * pad); float bw = Width_("Open T3 Code", F(BodyBold, 18)) + 44; if (can) Pill("empty", "Open T3 Code", x + (w - bw) / 2, my + 44, bw, 46, OpenT3); return;
        }

        // The columns: what it is, the time line, how long.
        float end = 116, lx = x + Math.Max(w * 0.44f, Math.Min(w * 0.6f, pad + 40 + 30 + all.Max(l => Width_(l.Title, F(BodyBold, 19))))), now = x + w - pad - end - 18, len = now - lx, ty = y + 72, by = y + h - 18;
        double longest = all.Where(l => l.Runs).Select(l => (DateTime.UtcNow - l.Since).TotalMinutes).DefaultIfEmpty(1).Max(); int span = Spans.FirstOrDefault(s => s >= longest); if (span == 0) span = Spans.Last();
        int room = Math.Max(1, (int)((by - ty) / 56)), shown = n > room ? Math.Max(1, room - 1) : n; float row = Math.Min(n <= 4 ? 92 : 72, (by - ty) / (n > room ? room : n)), bottom = ty + shown * row; if (n <= room) by = Math.Min(by, bottom + 12); else by = bottom;
        using (var p = new Pen(Faint, Math.Max(1, k)))
            for (int i = 0; i < 4; i++)
            {
                float gx = lx + len * i / 4; if (i == 0 || i == 2 && len > 280) T(Back(span * (4 - i) / 4.0) + " ago", F(Body, 15), Dim, gx - (i == 0 ? 0 : Width_(Back(span / 2.0) + " ago", F(Body, 15)) / 2), hy + 3);
                g.DrawLine(p, gx * k, ty * k, gx * k, by * k);
            }
        T("now", F(Body, 15), Dim, now - Width_("now", F(Body, 15)) / 2, hy + 3); using (var p = new Pen(ButtonHot, Math.Max(1, 1.5f * k))) g.DrawLine(p, now * k, ty * k, now * k, by * k);

        if (lanePage * shown >= n) lanePage = 0; int from = lanePage * shown, to = Math.Min(n, from + shown); float cy = ty;
        for (int i = from; i < to; i++, cy += row)
        {
            Lane l = all[i]; bool hot = l.Go != null && hover == l.Id; float mid = cy + row / 2;
            if (hot) Fill(Hover, x + 12, cy + 2, w - 24, row - 4, 12);
            T(l.Icon, F(Icons, 20), l.Needs ? Amber : Dim, x + pad, mid - 10); float tw = lx - x - pad - 40 - 28;
            T(l.Title, F(BodyBold, 19), Ink, x + pad + 40, mid - 25, tw); T(l.About, F(Body, 16), Dim, x + pad + 40, mid + 2, tw);
            if (l.Runs) Bar(l, lx, now, mid, span); else Outline(Dim, now - 6, mid - 6, 12, 12, 6, 2);
            if (l.Needs) { const float bw = 104; Fill(hot ? Ink : Amber, x + w - pad - bw, mid - 19, bw, 38, 19); Middle("Answer", F(BodyBold, 17), hot ? Bg : Look.On(Amber), x + w - pad - bw / 2, mid - 12, bw); }
            else TR(l.State, F(Body, 18), hot ? Ink : l.Runs ? Soft : Dim, x + w - pad - (hot ? 8 : 0), mid - 12);
            if (hot && !l.Needs) T("\uE76C", F(Icons, 12), Ink, x + w - pad, mid - 6);
            if (l.Go != null) Tap(l.Id, x + 12, cy + 2, w - 24, row - 4, l.Go);
        }
        if (n > shown) { var next = all.Skip(to).ToList(); int cs = next.Count(l => !l.Id.StartsWith("ci")), js = next.Count - cs; Pill("lanes", to >= n ? "Back to the first ones" : next.Count + " more: " + (cs > 0 ? Count(cs, "chat") : "") + (cs > 0 && js > 0 ? ", " : "") + (js > 0 ? Count(js, "CI job") : ""), x + 20, y + h - 60, w - 40, 42, () => { lanePage++; Invalidate(); }); }
    }
    // From when it began to now. It fades in from its start, and one that began before the time line starts at its edge.
    void Bar(Lane l, float x, float now, float mid, int span)
    {
        const float h = 14; float w = (float)Math.Max(0.02, Math.Min(1, (DateTime.UtcNow - l.Since).TotalMinutes / span)) * (now - x); w = Math.Max(h, w); float from = now - w; if (Skip(from, mid - h / 2, w, h)) return;
        var r = new RectangleF(from * k, (mid - h / 2) * k, w * k, h * k); var wide = RectangleF.Inflate(r, 2, 2);
        using (var b = new LinearGradientBrush(wide, Color.FromArgb(120, l.Color), l.Color, LinearGradientMode.Horizontal)) using (var p = Round(r.X, r.Y, r.Width, r.Height, h / 2 * k)) g.FillPath(b, p);
    }

    static string More(int n, int from, int to) { return (from + 1) + "\u2013" + to + " of " + n + ". Show " + (to >= n ? "the first ones" : "the next ones"); }
    void Middle(string t, Font f, Color c, float mid, float y, float w) { float tw = Math.Min(w, Width_(t, f) + 1); T(t, f, c, mid - tw / 2, y, tw); }
    void Pill(string id, string text, float x, float y, float w, float h, Action go) { Fill(hover == id ? ButtonHot : Button_, x, y, w, h, 12); Middle(text, F(BodyBold, 18), Ink, x + w / 2, y + h / 2 - 12, w); Tap(id, x, y, w, h, go); }

    // ---------------------------------------------------------------- what Work mode keeps running: one quiet line

    class Tool { public string Name, State; public Color Color; }
    List<Tool> Tools_()
    {
        var l = new List<Tool>();
        if (Config.HasChats)
        {
            l.Add(new Tool { Name = "T3 Code", State = snap.T3Up ? "running" : "stopped", Color = snap.T3Up ? Dim : Red });
            bool can = snap.T3Up && snap.Tunnel; l.Add(new Tool { Name = "Other devices", State = can ? "can connect" : "can\u2019t connect", Color = can ? Dim : Amber });
        }
        // With a CI user, Linux is expected to run all the time. Without one it is fine when it is off.
        bool ci = Config.CiUser != "";
        if (Config.HasLinux) l.Add(new Tool { Name = ci ? "Linux (CI)" : "Linux", State = !snap.Linux ? ci ? "stopped" : "off" : snap.CiJobs > 0 && snap.Jobs.Count == 0 ? "job running" : (ci && snap.Jobs.Count == 0 ? "ready, " : "") + Gb(snap.LinuxBytes), Color = snap.Linux || !ci ? Dim : Red });
        return l;
    }
    void ToolsPart(float x, float y, float w, bool emulator)
    {
        float cx = x, end = x + w;
        if (Config.HasEmulator && emulator)
        {
            bool hot = hover == "emu"; SmallSwitch(false, end - 48, y); float tw = Width_("Android emulator", F(BodyBold, 17)); T("Android emulator", F(BodyBold, 17), hot ? Ink : Soft, end - 62 - tw, y); Tap("emu", end - 72 - tw, y - 8, tw + 80, 40, EmulatorToggle); end -= tw + 100;
        }
        foreach (Tool t in Tools_())
        {
            float a = Width_(t.Name, F(BodyBold, 17)), b = Width_(t.State, F(Body, 17)); if (cx + 20 + a + 8 + b > end) break;
            if (t.Color == Dim) T("\uE73E", F(Icons, 14), Dim, cx, y + 5); else Dot(t.Color, cx + 2, y + 7);
            T(t.Name, F(BodyBold, 17), Soft, cx + 22, y); T(t.State, F(Body, 17), t.Color, cx + 22 + a + 8, y); cx += 22 + a + 8 + b + 36;
        }
    }

    // ---------------------------------------------------------------- right: the PC and the weekly limits

    static double Lately(Queue<double> q) { return q.Count == 0 ? 0 : q.Skip(Math.Max(0, q.Count - 12)).Average(); } // one short peak is not a problem
    double RamPart { get { return 100.0 * snap.RamUsed / Math.Max(1, snap.RamTotal); } }
    double DiskLeft { get { return snap.DiskTotal > 0 ? 100.0 * snap.DiskFree / snap.DiskTotal : 100; } }
    static Color Level(double pct, Color fine) { return pct >= 90 ? Red : pct >= 75 ? Amber : fine; }
    string Verdict(out Color c)
    {
        double r = RamPart, p = Lately(cpu), d = Lately(disk); c = Red;
        if (r >= 96) return "Memory is full"; if (DiskLeft < 5) return "The disk is almost full"; if (r >= 90) return "Memory is almost full"; if (p >= 90) return "The processor is at its limit"; if (d >= 90) { c = Amber; return "The disk is at its limit"; }
        c = Ink; return r >= 75 || p >= 75 || d >= 75 ? "Your PC is busy" : "Your PC has room to spare";
    }

    void SidePart(float x, float y, float w, float floor)
    {
        bool meters = Config.Shown("meters"), apps = Config.Shown("memory"); int accounts = Config.HasLimits ? snap.Limits.Count : 0;
        const float row = 34, limit = 42; float limits = accounts == 0 ? 0 : 58 + Math.Min(accounts, 6) * limit + 30, fixed_ = 46 + (meters ? 92 + 150 : 0) + limits;
        if (meters || apps)
        {
            Color c; string t = Verdict(out c); if (!Working) { t = "This PC"; c = Ink; }
            T(t, F(Big, 26), c, x - 1, y - 4, w); y += 46;
            int rows = apps ? Math.Max(2, Math.Min(meters ? 5 : 10, (int)((floor - y - fixed_ + 46) / row) - (meters ? 1 : 0))) : 0; var top = snap.Apps.OrderByDescending(a => a.Bytes).Take(apps ? rows : 5).ToList();
            if (meters) { MemoryStrip(top, x, y, w); y += 92; }
            if (apps) { for (int i = 0; i < top.Count; i++, y += row) AppRow(Names.Of(top[i].Name), top[i].Bytes, top[i].Cpu, Tone(i), meters, x, y, w); if (meters) { AppRow("Everything else", Math.Max(0, snap.RamUsed - top.Sum(a => a.Bytes)), 0, Look.Now.Shade(0.24), true, x, y, w); y += row; } y += 24; }
            if (meters)
            {
                float half = (w - 32) / 2; AppUse busy = snap.Apps.OrderByDescending(a => a.Cpu).FirstOrDefault(); bool named = busy != null && busy.Cpu >= 3;
                Spark("Processor", Math.Round(snap.Cpu) + "%", named ? Names.Of(busy.Name) + " uses " + Math.Round(busy.Cpu) + "%" : "Nothing uses much", Level(Lately(cpu), Dim), Level(Math.Min(snap.Cpu, Lately(cpu)), Ink), cpu, x, y, half);
                Spark("Disk", (snap.DiskFree >> 30) + " GB free", Math.Round(snap.DiskBusy) + "% busy", Level(Lately(disk), Dim), DiskLeft < 5 ? Red : DiskLeft < 10 ? Amber : Ink, disk, x + half + 32, y, half); y += 150;
            }
        }
        if (accounts > 0) LimitsPart(x, y + (meters || apps ? 12 : -4), w, Math.Max(1, Math.Min(accounts, (int)((floor - y - 58) / limit))), limit);
    }

    Color Tone(int i) { return Look.Now.Shade(new[] { 0.84, 0.69, 0.56, 0.45, 0.36 }[Math.Min(i, 4)]); }
    // All of the memory as one strip: the largest apps, everything else that is used, and what is free.
    void MemoryStrip(List<AppUse> top, float x, float y, float w)
    {
        T("Memory", F(BodyBold, 17), Soft, x, y); string of = " of " + Gb(snap.RamTotal), used = (snap.RamUsed / 1073741824.0).ToString("0.0"); float ow = Width_(of, F(Body, 17));
        TR(of, F(Body, 17), Dim, x + w, y); TR(used, F(BodyBold, 17), Level(RamPart, Ink), x + w - ow, y);
        const float h = 36; y += 32; Fill(Raised, x, y, w, h, 8); if (snap.RamTotal <= 0 || Skip(x, y, w, h)) return;
        float cx = x; double per = w / (double)snap.RamTotal, rest = snap.RamUsed; var parts = new List<float>(); foreach (AppUse a in top) { double b = Math.Min(rest, a.Bytes); parts.Add((float)(b * per)); rest -= b; } parts.Add((float)(rest * per));
        GraphicsState old = g.Save(); using (var p = Round(x * k, y * k, w * k, h * k, 8 * k)) g.SetClip(p, CombineMode.Intersect); g.SmoothingMode = SmoothingMode.None;
        for (int i = 0; i < parts.Count; cx += parts[i++]) using (var b = new SolidBrush(i == parts.Count - 1 ? Look.Now.Shade(0.24) : Tone(i))) if (parts[i] > 3) g.FillRectangle(b, cx * k, y * k, (parts[i] - 2) * k, h * k);
        g.Restore(old);
    }
    void AppRow(string name, long bytes, double cpu, Color tone, bool key, float x, float y, float w)
    {
        float tx = x; if (key) { Fill(tone, x, y + 6, 12, 12, 3); tx += 24; }
        T(name, F(Body, 17), Soft, tx, y, w - 200); TR(Gb(bytes), F(BodyBold, 17), Ink, x + w, y); if (cpu >= 0.5) TR(Math.Round(cpu) + "% CPU", F(Body, 15), Dim, x + w - 88, y + 2);
    }
    void Spark(string name, string value, string note, Color c, Color ink, Queue<double> past, float x, float y, float w)
    {
        T(name, F(BodyBold, 17), Soft, x, y); TR(value, F(BodyBold, 17), ink, x + w, y); T(note, F(Body, 15), name == "Disk" ? c : Dim, x, y + 92, w);
        float gy = y + 34, gh = 48; if (Skip(x, gy, w, gh + 2)) return; double[] v = past.ToArray(); using (var p = new Pen(Button_, Math.Max(1, k))) g.DrawLine(p, x * k, (gy + gh) * k, (x + w) * k, (gy + gh) * k); if (v.Length < 2) return;
        float step = w / 89f, sx = x + w - (v.Length - 1) * step; var pts = new List<PointF>(); for (int i = 0; i < v.Length; i++) pts.Add(new PointF((sx + i * step) * k, (gy + gh - 1 - (gh - 2) * (float)(v[i] / 100)) * k));
        using (var p = new GraphicsPath())
        {
            p.AddLines(pts.ToArray()); p.AddLine(new PointF((x + w) * k, (gy + gh) * k), new PointF(sx * k, (gy + gh) * k)); p.CloseFigure();
            using (var b = new LinearGradientBrush(new RectangleF(x * k, (gy - 1) * k, w * k, (gh + 2) * k), Color.FromArgb(70, c), Color.FromArgb(8, c), LinearGradientMode.Vertical)) g.FillPath(b, p);
        }
        using (var p = new Pen(c, 2 * k) { LineJoin = LineJoin.Round }) g.DrawLines(p, pts.ToArray());
    }

    // ---- how much of the week each AI account has left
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
        DateTime at = l.Resets.ToLocalTime(); double days = (at.Date - DateTime.Today).TotalDays; return days == 0 ? at.ToString("HH:mm") : days < 7 ? at.ToString("ddd HH:mm") : at.ToString("d MMM");
    }
    // Another weekly limit of the same account, only when it is running out.
    static string LimitExtra(Limit l) { return l.Extra == "" || Over(l) || l.ExtraUsed < 75 ? "" : PercentLeft(l.ExtraUsed) + " " + l.Extra; } // the number first, because a long name is cut off
    // The logo tells the provider, so two accounts of the same one only need what sets them apart: "Claude (Work)" becomes "Work".
    string LimitShort(Limit l)
    {
        int a = l.Name.IndexOf('('), b = l.Name.LastIndexOf(')'); if (a < 1 || b < a + 2) return l.Name;
        return snap.Limits.Count(o => o.Driver == l.Driver) > 1 ? l.Name.Substring(a + 1, b - a - 1) : l.Name.Substring(0, a).Trim();
    }
    // How much of the week or month is left, 0 to 1. Someone who uses the limit evenly has this much of it left. Negative: not known.
    static double TimeLeft(Limit l)
    {
        if (l.Resets == DateTime.MinValue || Over(l)) return -1; double t = (l.Resets - DateTime.UtcNow).TotalDays / (l.Monthly ? 30 : 7); return t > 1 ? -1 : t;
    }
    void LimitsPart(float x, float y, float w, int n, float row)
    {
        T("Left this week", F(Big, 22), Ink, x, y); TR("resets", F(Body, 15), Dim, x + w, y + 7); float nx = x + w - 156 - Width_("even pace", F(Body, 15)); T("even pace", F(Body, 15), Dim, nx, y + 7); Fill(Dim, nx - 10, y + 13, 2.5f, 9, 1); y += 46;
        foreach (Limit l in LimitOrder(n)) { LimitRow(l, x, y, w); y += row; }
    }
    void LimitRow(Limit l, float x, float y, float w)
    {
        if (Skip(x, y - 4, w, 34)) return; bool over = Over(l), old = Old(l) && !over; float left = over ? 100 : 100 - (float)l.Used; double t = TimeLeft(l); Color c = old || over ? Dim : l.Used >= 90 ? Red : t < 0 ? l.Used >= 75 ? Amber : Soft : left < 100 * t - 3 ? Amber : Soft; const float size = 20;
        GraphicsPath logo = Logo.Of(l.Driver == "cursor" && l.Name.IndexOf("grok", StringComparison.OrdinalIgnoreCase) >= 0 ? "grok" : l.Driver);
        if (logo != null) using (var q = (GraphicsPath)logo.Clone()) using (var m = new Matrix(size / Logo.Size * k, 0, 0, size / Logo.Size * k, x * k, (y + 2) * k)) using (var b = new SolidBrush(Soft)) { q.Transform(m); g.FillPath(b, q); }
        string extra = LimitExtra(l); T(LimitShort(l), F(Body, 17), Soft, x + 34, y, 108); if (extra != "") T(extra, F(Body, 13.5f), LimitText(l.ExtraUsed), x + 34, y + 20, 120);
        float bx = x + 148, bw = w - 148 - 156, by = y + 8; Fill(Button_, bx, by, bw, 8, 4); if (left > 0) Fill(c, bx, by, Math.Max(8, bw * left / 100), 8, 4);
        if (t >= 0 && !old) Fill(Dim, bx + (float)t * (bw - 2.5f), by + 11, 2.5f, 9, 1); // below the bar: how much is left when the week is used evenly
        TR(PercentLeft(over ? 0 : l.Used), F(BodyBold, 17), old || over ? Dim : c == Soft ? Ink : c, x + w - 100, y); TR(LimitReset(l), F(Body, 15), Dim, x + w, y + 2);
    }
    static Color LimitText(double used) { return used >= 90 ? Red : Amber; }

    // ---------------------------------------------------------------- open windows: a strip above the dock, or the large panel

    void Close_(string id, IntPtr h, float x, float y, float size)
    {
        bool on = hover == id + "x"; if (on) Fill(ButtonHot, x, y, size, size, 8);
        Middle("\uE711", F(Icons, 12), on ? Red : Dim, x + size / 2, y + size / 2 - 6, size); Tap(id + "x", x, y, size, size, () => OpenWindows.Close(h));
    }
    void WindowIcon(Win q, float x, float y) { if (q.Icon != null) g.DrawImage(q.Icon, x * k, y * k, 22 * k, 22 * k); else T("\uE737", F(Icons, 20), Dim, x + 1, y + 1); }

    void Shelf(float x, float y, float w)
    {
        int all = snap.Windows.Count; const float h = 48, gap = 10;
        if (all == 0) { T("No windows are open. Type to open something, or pick an app below.", F(Body, 17), Dim, x, y + 13); return; }
        const float more = 96; int fit = Math.Max(1, (int)((w + gap) / (170 + gap))); bool pages = all > fit; if (pages) fit = Math.Max(1, (int)((w - more) / (170 + gap)));
        int shown = Math.Min(fit, all); if (winPage * shown >= all) winPage = 0; int from = winPage * shown, to = Math.Min(all, from + shown); float tw = Math.Min(310.5f, (w - (pages ? more : -gap)) / shown - gap);
        for (int i = from; i < to; i++, x += tw + gap)
        {
            Win q = snap.Windows[i]; string id = "w" + q.Handle; IntPtr hnd = q.Handle; bool hot = hover == id || hover == id + "x";
            Fill(hot ? Hover : Raised, x, y, tw, h, 12); WindowIcon(q, x + 14, y + 13); T(q.Title, F(Body, 16), hot ? Ink : Soft, x + 46, y + 13, tw - 46 - (hot ? 44 : 14));
            Tap(id, x, y, tw, h, () => OpenWindows.Show(hnd)); if (hot || focus == id + "x") Close_(id, hnd, x + tw - 40, y + 8, 32); else Tap(id + "x", x + tw - 40, y + 8, 32, 32, () => OpenWindows.Close(hnd));
        }
        if (pages) { bool hot = hover == "wins"; T("+" + (all - (to - from)) + " more", F(BodyBold, 16), hot ? Ink : Dim, x + 8, y + 13); Tap("wins", x, y, more - 8, h, () => { winPage++; Invalidate(); }); }
    }

    void WindowsPart(float x, float y, float w, float h)
    {
        Fill(Raised, x, y, w, h, 20); int all = snap.Windows.Count; const float pad = 28, row = 54; T("Open windows", F(BodyBold, 18), Ink, x + pad, y + 22); TR("Ctrl+Alt+D brings you back here", F(Body, 16), Dim, x + w - pad, y + 24);
        if (all == 0) { Middle("Nothing is open. Type to open something, or pick an app below.", F(Body, 19), Dim, x + w / 2, y + h / 2 - 12, w - 2 * pad); return; }
        float cy = y + 66; int fit = Math.Max(2, (int)((y + h - 14 - cy) / row)), shown = all > fit ? fit - 1 : all; if (winPage * shown >= all) winPage = 0; int from = winPage * shown, to = Math.Min(all, from + shown);
        for (int i = from; i < to; i++, cy += row)
        {
            Win q = snap.Windows[i]; string id = "w" + q.Handle; IntPtr hnd = q.Handle; bool hot = hover == id || hover == id + "x";
            if (hot) Fill(Hover, x + 12, cy, w - 24, row - 4, 12); WindowIcon(q, x + pad, cy + 14); T(q.Title, F(Body, 19), hot ? Ink : Soft, x + pad + 40, cy + 12, w - 2 * pad - 90);
            Tap(id, x + 12, cy, w - 24, row - 4, () => OpenWindows.Show(hnd)); Close_(id, hnd, x + w - pad - 28, cy + 7, 36);
        }
        if (all > shown) { T(More(all, from, to), F(Body, 17), hover == "wins" ? Ink : Dim, x + pad + 40, cy + 13); Tap("wins", x + 12, cy, w - 24, row - 4, () => { winPage++; Invalidate(); }); }
    }

    // ---------------------------------------------------------------- the emulator. It only takes room while it runs.

    void PhonePart(float x, float y, float w, float floor)
    {
        string st = emuBusy ? emuText : snap.Emulator == Emu.Ready ? snap.Remote ? "In use by another computer" : snap.EmulatorApp == "" ? "Ready" : snap.EmulatorApp : snap.Emulator == Emu.Stuck ? "Not responding" : "Starting up";
        Color c = emuBusy || snap.Emulator == Emu.Starting || snap.Emulator == Emu.Off ? Amber : snap.Emulator == Emu.Stuck ? Red : Dim;
        T("Android", F(Big, 26), Ink, x, y - 4); Switch_(true, x + w - 60, y); Tap("emu", x + w - 60, y, 60, 32, EmulatorToggle);
        T(st + (snap.EmulatorBytes > 0 ? ", " + Gb(snap.EmulatorBytes) : ""), F(Body, 16), c, x, y + 30, w - 72);
        float top = y + 60, h = floor - top; Fill(Raised, x, top, w, h, 28); const float b = 6; float px = x + b, py = top + b, pw = w - 2 * b, ph = h - 2 * b;
        lock (this)
        {
            var at = new Rectangle((int)Math.Round(px * k), (int)Math.Round(py * k), Math.Max(1, (int)Math.Round(pw * k)), Math.Max(1, (int)Math.Round(ph * k))); phoneSize = at.Size;
            if (phone != null && snap.EmulatorBytes > 0)
            {
                if (!Skip(px, py, pw, ph)) using (var br = new TextureBrush(phone, WrapMode.Clamp)) using (var p = Round(at.X, at.Y, at.Width, at.Height, 22 * k))
                {
                    if (phone.Size != at.Size) br.ScaleTransform((float)at.Width / phone.Width, (float)at.Height / phone.Height); // only until the next picture
                    br.TranslateTransform(at.X, at.Y, MatrixOrder.Append); g.SmoothingMode = SmoothingMode.None; g.FillPath(br, p); g.SmoothingMode = SmoothingMode.AntiAlias;
                }
            }
            else { Middle(emuBusy ? emuText : "No picture yet", F(BodyBold, 18), Ink, x + w / 2, top + h / 2 - 26, w - 40); Middle("Starting takes a minute or two.", F(Body, 16), Dim, x + w / 2, top + h / 2 + 4, w - 30); }
        }
    }

    // ---------------------------------------------------------------- the dock: left to open something, right for this screen and the PC

    void OpenT3() { OpenPage("T3 Code", "http://127.0.0.1:" + Config.T3Port); }
    class Shortcut { public string Name, Icon, More = ""; public Action Go; }
    List<Shortcut> Apps_()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); var l = new List<Shortcut>();
        if (Config.HasChats) l.Add(new Shortcut { Name = "T3 Code", Icon = "\uE8BD", Go = OpenT3 });
        l.Add(new Shortcut { Name = "Browser", Icon = "\uE774", Go = () => { if (Config.Browser != "") Launch("Browser", Config.Browser, ""); else OpenPage("Browser", "https://www.google.com/"); } });
        l.Add(new Shortcut { Name = "Terminal", Icon = "\uE756", Go = () => Launch("Terminal", Config.Terminal, "") });
        if (Config.Editor != "") l.Add(new Shortcut { Name = Config.EditorName, Icon = "\uE943", Go = () => Launch(Config.EditorName, Config.Editor, "") });
        l.Add(new Shortcut { Name = "Files", Icon = "\uE8B7", More = "folders explorer", Go = () => Launch("Files", "explorer.exe", "/separate,\"" + home + "\"") });
        l.Add(new Shortcut { Name = "Tasks", Icon = "\uE9D9", More = "task manager", Go = () => Launch("Task Manager", "taskmgr.exe", "") });
        l.Add(new Shortcut { Name = "Settings", Icon = "\uE713", More = "windows", Go = () => Settings_("ms-settings:") });
        return l;
    }
    bool GameBusy { get { return wanted != null || switching && mode == Mode.Work && gm.Phase != State.Off || gm.Busy; } }
    void DockPart(float x, float y, float right)
    {
        float bx = x - 14; foreach (Shortcut s in Apps_()) { DockApp(s.Name, s.Icon, bx, y, 90, s.Go); bx += 92; }
        float rx = right + 14; rx -= 90; DockApp("Power", "\uE7E8", rx, y, 90, PowerMenu); rx -= 118; DockApp("Show desktop", "\uE7F4", rx, y, 116, () => ToDesktop(Mode.Desktop)); rx -= 100; DockApp("Customise", "\uE790", rx, y, 98, () => Tune(true));
        if (!Config.HasGaming) return;
        bool busy = GameBusy, hot = hover == "game" && !busy; string t = gm.Phase == State.TurningOff ? "Starting work tools..." : busy ? "Switching..." : "Turn on Gaming mode"; Font f = F(BodyBold, 18); float w = Width_(t, f) + 84; rx -= w + 20;
        if (rx < bx) { DockApp("Play", "\uE7FC", rx + w - 90, y, 90, busy ? (Action)null : GamingOn); return; }
        Fill(busy ? Raised : hot ? ButtonHot : Button_, rx, y + 10, w, 56, 14); T("\uE7FC", F(Icons, 24), busy ? Dim : Ink, rx + 22, y + 26); T(t, f, busy ? Dim : Ink, rx + 60, y + 26); if (!busy) Tap("game", rx, y + 10, w, 56, GamingOn);
    }
    void DockApp(string name, string icon, float x, float y, float w, Action go)
    {
        bool hot = hover == "a" + name; if (hot) Fill(Hover, x, y, w, DockHeight, 14);
        Middle(icon, F(Icons, 26), hot ? Ink : Soft, x + w / 2, y + 12, w); Middle(name, F(Body, 15.5f), hot ? Ink : Dim, x + w / 2, y + 46, w); Tap("a" + name, x, y, w, DockHeight, go);
    }
}
