using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

// The screen in Work mode. It answers three questions, in this order: does anything need me, is the PC all right, and what is running.
// Accent stands for work that is running, amber and red for something to look at. Everything else stays grey.
partial class Dashboard
{
    const float Gap = 20, DockHeight = 60;
    Color Faint { get { return Look.Now.Shade(0.13); } }
    bool Working { get { return Config.HasChats || snap.Jobs.Count > 0; } } // without chats and CI jobs the open windows get the large panel

    void Screen_(float W, float H, float M)
    {
        float right = tuning ? W - TuneWidth - 40 : W - M, dock = H - 32 - DockHeight, top = 116, floor = dock - 28; // everything stays clear of the customise panel, so each change shows
        bool meters = Config.Shown("meters"), wins = Config.Shown("windows"), apps = Config.Shown("memory");
        TopBar(M, right);

        bool running = snap.EmulatorBytes > 0 || emuBusy; float edge = right;
        if (Config.HasEmulator && running && !tuning) { float pw = (floor - top - 86) * 0.45f; PhonePart(right - pw, top, pw, floor); edge -= pw + 2 * Gap; }

        Headline(M, top - 6, edge - M); float y = top + 86, third = (edge - M - 2 * Gap) / 3; if (meters) { Resources(M, y, third); y += ResourceHeight + Gap; } // everything below keeps to the same three columns
        drawerTop = y;
        bool side = Config.HasLimits && snap.Limits.Count > 0 || apps && !(meters && Working) || Tools_().Count > 0 || Config.HasEmulator && !running, main = Working || wins;
        float w = side && main ? edge - M - third - Gap : edge - M;
        if (Working) WorkPart(M, y, w, floor - y); else if (wins) WindowsPart(M, y, w, floor - y);
        if (side) SidePart(main ? edge - third : M, y, main ? third : w, floor, apps, !running);
        DockPart(M, dock, right, wins && Working);

        if (tuning) TunePart(W, H);
        if (drawer && ask == null) DrawerPart(M, dock);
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
        string ci = jobs == 0 ? "" : Count(jobs, "CI job") + Are(jobs) + "running."; b = "Nothing needs an answer.";
        if (!Working)
        {
            int w = snap.Windows.Count; b = !Config.Shown("windows") ? "" : w == 0 ? "No windows are open." : Count(w, "window") + Are(w) + "open."; a = Verdict(out c) + ".";
        }
        else if (!Config.HasChats) a = ci;
        else if (!snap.T3Up) { a = "T3 Code is not running."; b = "It should start within a few minutes."; }
        else if (!snap.ChatsKnown) { a = "Chats can\u2019t be read right now."; b = "This can happen after a T3 Code update."; }
        else if (need > 0) { a = need == 1 ? "1 chat needs your answer." : need + " chats need your answer."; c = Amber; b = run > 0 ? run + " more" + Are(run) + "working." : ci != "" ? ci : "Nothing else is running."; }
        else if (run > 0) { a = Count(run, "chat") + Are(run) + "working."; b = run == 1 ? "It needs nothing from you." : "None needs an answer."; }
        else if (n > 0) a = Count(n, "chat") + Are(n) + "about to start.";
        else if (jobs > 0) a = ci;
        else { a = "No chats are running."; }
    }
    float Headline(float x, float y, float w)
    {
        string a, b; Color c; Sentences(out a, out b, out c); float px = 50; while (px > 28 && Width_(a + "  " + b, F(Big, px)) > w) px -= 2;
        Font f = F(Big, px); T(a, f, c, x, y, w); if (b != "") { float aw = Width_(a + " ", f) + 4; T(b, f, Dim, x + aw, y, w - aw); } return y + px * 1.24f;
    }

    // ---------------------------------------------------------------- CPU, memory and disk, large enough to read from across the desk

    const float ResourceHeight = 204;
    class Detail { public string Name, Value; public int Tone = -1; public bool Hot; }
    static readonly int[] Tones = { 190, 140, 100, 70, 40 }; // how strong each part of the memory is, the last one is everything else
    static string Short(string name) { return name == "Compressed memory" ? "Compressed" : name == "Android emulator" ? "Emulator" : name.StartsWith("Windows ") && name != "Windows core" ? name.Substring(8, 1).ToUpper() + name.Substring(9) : name; }
    static Color Hot(double pct) { return pct >= 90 ? Red : Dim; } // amber is kept for what waits for the user
    void Resources(float x, float y, float pw)
    {
        const float gap = Gap; bool names = Config.Shown("memory");
        double now = Math.Min(snap.Cpu, Lately(cpu)); var top = snap.Apps.OrderByDescending(a => a.Bytes).Take(3).ToList(); var busy = new List<Detail>(); var big = new List<Detail>();
        if (names) foreach (AppUse a in snap.Apps.OrderByDescending(a => a.Cpu).Where(a => a.Cpu >= 1).Take(3)) busy.Add(new Detail { Name = Short(Names.Of(a.Name)), Value = Math.Round(a.Cpu) + "%" });
        if (names) for (int i = 0; i < top.Count; i++) big.Add(new Detail { Name = Short(Names.Of(top[i].Name)), Value = Gb(top[i].Bytes), Tone = i });
        double other = snap.Cpu - snap.Apps.OrderByDescending(a => a.Cpu).Take(3).Sum(a => a.Cpu); if (busy.Count == 3 && other >= 1) busy.Add(new Detail { Name = "The rest", Value = Math.Round(other) + "%" }); if (names) big.Add(new Detail { Name = "The rest", Value = Gb(Math.Max(0, snap.RamUsed - top.Sum(a => a.Bytes))), Tone = 4 });
        Color cc = Hot(now), mc = Hot(RamPart), dc = Hot(Lately(disk)), left = DiskLeft < 5 ? Red : Ink;
        Resource("CPU", Environment.ProcessorCount + " threads", Math.Round(snap.Cpu).ToString(), "%", cc == Dim ? Ink : cc, cc, busy, x, y, pw); Graph(cpu, cc, x, y, pw); x += pw + gap;
        Resource("Memory", "of " + (snap.RamTotal / 1073741824.0).ToString("0.#") + " GB", (snap.RamUsed / 1073741824.0).ToString("0.0"), "GB", mc == Dim ? Ink : mc, mc, big, x, y, pw); Parts(names ? top : new List<AppUse>(), mc, x, y, pw); x += pw + gap;
        Resource("Disk", "of " + (snap.DiskTotal >> 30) + " GB", (snap.DiskFree >> 30).ToString(), "GB free", left, dc, new List<Detail> { new Detail { Name = "Busy", Value = Math.Round(snap.DiskBusy) + "%", Hot = dc == Red } }, x, y, pw); Graph(disk, dc, x, y, pw);
    }
    // A name, one large number, and on the right what is behind it.
    void Resource(string name, string of, string number, string unit, Color ink, Color c, List<Detail> more, float x, float y, float w)
    {
        Fill(Raised, x, y, w, ResourceHeight, 20); if (Skip(x, y, w, ResourceHeight)) return; const float pad = 24; Font f = F(Big, 80), u = F(BodyBold, 22);
        T(name, F(BodyBold, 20), Ink, x + pad, y + 18); T(of, F(Body, 17), Dim, x + pad + Width_(name, F(BodyBold, 20)) + 10, y + 20); float nw = Width_(number, f); T(number, f, ink, x + pad - 3, y + 38); T(unit, u, Dim, x + pad + nw + 6, y + 98);
        float from = x + pad + nw + 6 + Width_(unit, u) + 24, end = x + w - pad, dy = y + 20; if (end - from < 110) return; from = Math.Max(from, end - 220);
        foreach (Detail d in more)
        {
            float vw = Width_(d.Value, F(BodyBold, 17)), tx = from; if (d.Tone >= 0) { Fill(Color.FromArgb(Tones[d.Tone], c == Dim ? Ink : c), from, dy + 6, 12, 12, 3); tx += 20; }
            T(d.Name, F(Body, 17), Dim, tx, dy, end - tx - vw - 10); T(d.Value, F(BodyBold, 17), d.Hot ? Red : Soft, end - vw, dy); dy += 27;
        }
    }
    const float Base = 64; // the lower part of a panel, for its graph
    void Inside(float x, float y, float w, Action draw)
    {
        if (Skip(x, y + ResourceHeight - Base, w, Base)) return; GraphicsState old = g.Save();
        using (var p = Round(x * k, y * k, w * k, ResourceHeight * k, 20 * k)) g.SetClip(p, CombineMode.Intersect); draw(); g.Restore(old);
    }
    void Graph(Queue<double> past, Color c, float x, float y, float w)
    {
        double[] v = past.ToArray(); if (v.Length < 2) return;
        Inside(x, y, w, () =>
        {
            float end = y + ResourceHeight, step = w / 89f, sx = x + w - (v.Length - 1) * step; var pts = new List<PointF>(); for (int i = 0; i < v.Length; i++) pts.Add(new PointF((sx + i * step) * k, (end - 14 - (Base - 17) * (float)(v[i] / 100)) * k));
            using (var p = new GraphicsPath())
            {
                p.AddLines(pts.ToArray()); p.AddLine(new PointF((x + w) * k, end * k), new PointF(sx * k, end * k)); p.CloseFigure();
                using (var b = new LinearGradientBrush(new RectangleF(x * k, (end - Base - 1) * k, w * k, (Base + 2) * k), Color.FromArgb(110, c), Color.FromArgb(24, c), LinearGradientMode.Vertical)) g.FillPath(b, p);
            }
            using (var p = new Pen(c, 2.5f * k) { LineJoin = LineJoin.Round }) g.DrawLines(p, pts.ToArray());
        });
    }
    // All of the memory from left to right: the largest apps, everything else that is used, and what is free.
    void Parts(List<AppUse> top, Color c, float x, float y, float w)
    {
        if (snap.RamTotal <= 0) return; if (c == Dim) c = Ink;
        Inside(x, y, w, () =>
        {
            double per = w / (double)snap.RamTotal, rest = snap.RamUsed; float cx = x; const float h = 40; g.SmoothingMode = SmoothingMode.None;
            for (int i = 0; i <= top.Count; i++)
            {
                double bytes = i < top.Count ? Math.Min(rest, top[i].Bytes) : rest; rest -= bytes; float pw = (float)(bytes * per);
                if (pw > 3) using (var b = new SolidBrush(Color.FromArgb(i < top.Count ? Tones[i] : Tones[4], c))) g.FillRectangle(b, cx * k, (y + ResourceHeight - h) * k, (pw - 2) * k, h * k); cx += pw;
            }
        });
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

    static readonly int[] Spans = { 10, 20, 30, 40, 60, 90, 120, 180, 240, 360, 480, 720, 1440, 2880 };
    static string Back(double min) { return min < 60 ? Math.Round(min) + " min" : (min / 60).ToString("0.#", CultureInfo.InvariantCulture) + " h"; }
    int lanePage;
    void WorkPart(float x, float y, float w, float h)
    {
        const float pad = 28; Fill(Raised, x, y, w, h, 20);
        List<Lane> all = Lanes(); int n = all.Count, jobs = all.Count(l => l.Id.StartsWith("ci")), chats = n - jobs; float hy = y + 22;
        string head = n == 0 ? "Running now" : (chats > 0 ? Count(chats, "chat") : "") + (chats > 0 && jobs > 0 ? ", " : "") + (jobs > 0 ? Count(jobs, "CI job") : "");
        T(head, F(BodyBold, 20), Ink, x + pad, hy - 2); if (snap.Helpers > 0) T(Count(snap.Helpers, "helper agent"), F(Body, 17), Dim, x + pad + Width_(head, F(BodyBold, 20)) + 14, hy + 1);
        if (n == 0)
        {
            bool can = snap.T3Up; string t = !can ? "Your chats show up here when T3 Code runs." : "Chats you start on any device show up here."; float my = y + h / 2 - 40;
            Middle(t, F(Body, 19), Dim, x + w / 2, my, w - 2 * pad); float bw = Width_("Open T3 Code", F(BodyBold, 18)) + 44; if (can) Pill("empty", "Open T3 Code", x + (w - bw) / 2, my + 44, bw, 46, OpenT3); return;
        }

        // The columns: what it is, the time line, how long.
        float end = 116, lx = x + Math.Max(w * 0.44f, Math.Min(w * 0.54f, pad + 40 + 30 + all.Max(l => Width_(l.Title, F(BodyBold, 19))))), now = x + w - pad - end - 18, len = now - lx, ty = y + 72, by = y + h - 18;
        double longest = all.Where(l => l.Runs).Select(l => (DateTime.UtcNow - l.Since).TotalMinutes).DefaultIfEmpty(1).Max(); int span = Spans.FirstOrDefault(s => s >= longest); if (span == 0) span = Spans.Last();
        bool close = n * 56 > by - ty; int room = Math.Max(1, (int)((by - ty) / (close ? 47 : 56))), shown = n > room ? Math.Max(1, room - 1) : n; float row = Math.Min(n <= 4 ? 92 : 72, (by - ty) / (n > room ? room : n)), bottom = ty + shown * row; if (n <= room) by = Math.Min(by, bottom + 12); else by = bottom;
        using (var p = new Pen(Faint, Math.Max(1, k)))
            for (int i = 0; i < 4; i++)
            {
                float gx = lx + len * i / 4; if (i == 0 || i == 2 && len > 280) T(Back(span * (4 - i) / 4.0) + " ago", F(Body, 16), Dim, gx - (i == 0 ? 0 : Width_(Back(span / 2.0) + " ago", F(Body, 16)) / 2), hy + 3);
                g.DrawLine(p, gx * k, ty * k, gx * k, by * k);
            }
        T("now", F(Body, 16), Dim, now - Width_("now", F(Body, 16)) / 2, hy + 3); using (var p = new Pen(ButtonHot, Math.Max(1, 1.5f * k))) g.DrawLine(p, now * k, ty * k, now * k, by * k);

        if (lanePage * shown >= n) lanePage = 0; int from = lanePage * shown, to = Math.Min(n, from + shown); float cy = ty;
        for (int i = from; i < to; i++, cy += row)
        {
            Lane l = all[i]; bool hot = l.Go != null && hover == l.Id; float mid = cy + row / 2;
            if (hot) Fill(Hover, x + 12, cy + 1, w - 24, row - 2, 12);
            T(l.Icon, F(Icons, 20), l.Needs ? Amber : Dim, x + pad, mid - 10); float tw = lx - x - pad - 40 - 28;
            if (close) { T(l.Title, F(BodyBold, 18), Ink, x + pad + 40, mid - 23, tw); T(l.About, F(Body, 15), Dim, x + pad + 40, mid + 1, tw); }
            else { T(l.Title, F(BodyBold, 20), Ink, x + pad + 40, mid - 26, tw); T(l.About, F(Body, 17), Dim, x + pad + 40, mid + 2, tw); }
            if (l.Runs) Bar(l, lx, now, mid, span); else Outline(Dim, now - 6, mid - 6, 12, 12, 6, 2);
            if (l.Needs) { const float bw = 104; Fill(hot ? Ink : Amber, x + w - pad - bw, mid - (close ? 17 : 19), bw, close ? 34 : 38, 19); Middle("Answer", F(BodyBold, 17), hot ? Bg : Look.On(Amber), x + w - pad - bw / 2, mid - 12, bw); }
            else TR(l.State, F(Body, 18), hot ? Ink : l.Runs ? Soft : Dim, x + w - pad - (hot ? 8 : 0), mid - 12);
            if (hot && !l.Needs) T("\uE76C", F(Icons, 12), Ink, x + w - pad, mid - 6);
            if (l.Go != null) Tap(l.Id, x + 12, cy + 2, w - 24, row - 4, l.Go);
        }
        if (n > shown) { var next = all.Skip(to).ToList(); int cs = next.Count(l => !l.Id.StartsWith("ci")), js = next.Count - cs; Pill("lanes", to >= n ? "Back to the first ones" : next.Count + " more: " + (cs > 0 ? Count(cs, "chat") : "") + (cs > 0 && js > 0 ? ", " : "") + (js > 0 ? Count(js, "CI job") : ""), x + 20, y + h - 56, w - 40, 40, () => { lanePage++; Invalidate(); }); }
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

    // ---------------------------------------------------------------- what Work mode keeps running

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

    void SidePart(float x, float y, float w, float floor, bool apps, bool emulator)
    {
        List<Tool> tools = Tools_(); emulator &= Config.HasEmulator; int accounts = Config.HasLimits ? snap.Limits.Count : 0, lines = tools.Count + (emulator ? 1 : 0); const float row = 40, limit = 44, head = 46, gap = 26;
        Fill(Raised, x, y, w, floor - y, 20); x += 24; w -= 48; y += 20; float below = lines == 0 ? 0 : head + lines * row;
        if (accounts > 0) { int n = Math.Max(1, Math.Min(accounts, (int)((floor - y - head - below - gap) / limit))); LimitsPart(x, y, w, n, limit); y += head + n * limit + gap; }
        int rows = apps ? Math.Min(10, (int)((floor - y - below - gap - head) / 38)) : 0;
        if (rows >= 3)
        {
            T("Using the most memory", F(BodyBold, 20), Ink, x, y, w); y += head;
            foreach (AppUse a in snap.Apps.OrderByDescending(a => a.Bytes).Take(rows)) { T(Names.Of(a.Name), F(Body, 18), Soft, x, y, w - 210); TR(Gb(a.Bytes), F(BodyBold, 18), Ink, x + w, y); if (a.Cpu >= 0.5) TR(Math.Round(a.Cpu) + "% CPU", F(Body, 16), Dim, x + w - 96, y + 2); y += 38; }
            y += gap;
        }
        if (lines == 0) return; T("Tools", F(BodyBold, 20), Ink, x, y); y += head;
        foreach (Tool t in tools) { if (t.Color == Dim) T("\uE73E", F(Icons, 15), Dim, x + 2, y + 5); else Dot(t.Color, x + 4, y + 8); T(t.Name, F(Body, 18), Soft, x + 34, y, w / 2); TR(t.State, F(Body, 18), t.Color, x + w, y); y += row; }
        if (emulator) { bool hot = hover == "emu"; T("\uE8EA", F(Icons, 17), hot ? Ink : Dim, x + 1, y + 4); T("Android emulator", F(Body, 18), hot ? Ink : Soft, x + 34, y); SmallSwitch(false, x + w - 48, y); Tap("emu", x - 8, y - 7, w + 16, 38, EmulatorToggle); }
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
        T("Left this week", F(BodyBold, 20), Ink, x, y); TR("resets", F(Body, 16), Dim, x + w, y + 3); float nx = x + w - 164 - Width_("even pace", F(Body, 16)); T("even pace", F(Body, 16), Dim, nx, y + 3); Fill(Dim, nx - 10, y + 8, 2.5f, 9, 1); y += 46;
        foreach (Limit l in LimitOrder(n)) { LimitRow(l, x, y, w); y += row; }
    }
    void LimitRow(Limit l, float x, float y, float w)
    {
        if (Skip(x, y - 4, w, 34)) return; bool over = Over(l), old = Old(l) && !over; float left = over ? 100 : 100 - (float)l.Used; double t = TimeLeft(l); Color c = old || over ? Dim : l.Used >= 90 ? Red : t < 0 ? l.Used >= 75 ? Amber : Soft : left < 100 * t - 3 ? Amber : Soft; const float size = 20;
        GraphicsPath logo = Logo.Of(l.Driver == "cursor" && l.Name.IndexOf("grok", StringComparison.OrdinalIgnoreCase) >= 0 ? "grok" : l.Driver);
        if (logo != null) using (var q = (GraphicsPath)logo.Clone()) using (var m = new Matrix(size / Logo.Size * k, 0, 0, size / Logo.Size * k, x * k, (y + 2) * k)) using (var b = new SolidBrush(Soft)) { q.Transform(m); g.FillPath(b, q); }
        string extra = LimitExtra(l); T(LimitShort(l), F(Body, 18), Soft, x + 34, y, 112); if (extra != "") T(extra, F(Body, 13.5f), LimitText(l.ExtraUsed), x + 34, y + 20, 120);
        float bx = x + 148, bw = w - 148 - 164, by = y + 7; Fill(Button_, bx, by, bw, 10, 5); if (left > 0) Fill(c, bx, by, Math.Max(10, bw * left / 100), 10, 5);
        if (t >= 0 && !old) Fill(Dim, bx + (float)t * (bw - 2.5f), by + 13, 2.5f, 9, 1); // below the bar: how much is left when the week is used evenly
        TR(PercentLeft(over ? 0 : l.Used), F(BodyBold, 18), old || over ? Dim : c == Soft ? Ink : c, x + w - 102, y); TR(LimitReset(l), F(Body, 16), Dim, x + w, y + 2);
    }
    static Color LimitText(double used) { return used >= 90 ? Red : Amber; }

    // ---------------------------------------------------------------- open windows: in the dock, or the large panel

    void Close_(string id, IntPtr h, float x, float y, float size)
    {
        bool on = hover == id + "x"; if (on) Fill(ButtonHot, x, y, size, size, 8);
        Middle("\uE711", F(Icons, 12), on ? Red : Dim, x + size / 2, y + size / 2 - 6, size); Tap(id + "x", x, y, size, size, () => OpenWindows.Close(h));
    }
    void WindowIcon(Win q, float x, float y) { if (q.Icon != null) g.DrawImage(q.Icon, x * k, y * k, 22 * k, 22 * k); else T("\uE737", F(Icons, 20), Dim, x + 1, y + 1); }

    void Shelf(float x, float y, float w)
    {
        int all = snap.Windows.Count; const float h = DockHeight, gap = 10; if (all == 0) { T("No windows are open", F(Body, 17), Dim, x + 8, y + 19, w); return; }
        const float more = 92; int fit = Math.Max(1, (int)((w + gap) / (170 + gap))); bool pages = all > fit; if (pages) fit = Math.Max(1, (int)((w - more) / (170 + gap)));
        int shown = Math.Min(fit, all); if (winPage * shown >= all) winPage = 0; int from = winPage * shown, to = Math.Min(all, from + shown); float tw = Math.Min(310.5f, (w - (pages ? more : -gap)) / shown - gap);
        for (int i = from; i < to; i++, x += tw + gap)
        {
            Win q = snap.Windows[i]; string id = "w" + q.Handle; IntPtr hnd = q.Handle; bool hot = hover == id || hover == id + "x";
            Fill(hot ? Hover : Raised, x, y, tw, h, 14); WindowIcon(q, x + 16, y + 19); T(q.Title, F(Body, 17), hot ? Ink : Soft, x + 48, y + 18, tw - 48 - (hot ? 44 : 14));
            Tap(id, x, y, tw, h, () => OpenWindows.Show(hnd)); if (hot || focus == id + "x") Close_(id, hnd, x + tw - 40, y + 14, 32); else Tap(id + "x", x + tw - 40, y + 14, 32, 32, () => OpenWindows.Close(hnd));
        }
        if (pages) { bool hot = hover == "wins"; T("+" + (all - (to - from)) + " more", F(BodyBold, 17), hot ? Ink : Dim, x + 8, y + 18); Tap("wins", x, y, more - 8, h, () => { winPage++; Invalidate(); }); }
    }

    void WindowsPart(float x, float y, float w, float h)
    {
        Fill(Raised, x, y, w, h, 20); int all = snap.Windows.Count; const float pad = 28, row = 54; T("Open windows", F(BodyBold, 18), Ink, x + pad, y + 22); TR("Ctrl+Alt+D brings you back here", F(Body, 16), Dim, x + w - pad, y + 24);
        if (all == 0) { Middle("Nothing is open. Type to open something, or pick it from Apps.", F(Body, 19), Dim, x + w / 2, y + h / 2 - 12, w - 2 * pad); return; }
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
        Color c = emuBusy || snap.Emulator == Emu.Starting || snap.Emulator == Emu.Off ? Dim : snap.Emulator == Emu.Stuck ? Red : Dim;
        T("Android", F(BodyBold, 20), Ink, x, y + 8); Switch_(true, x + w - 60, y + 16); Tap("emu", x + w - 60, y + 16, 60, 32, EmulatorToggle);
        T(st + (snap.EmulatorBytes > 0 ? ", " + Gb(snap.EmulatorBytes) : ""), F(Body, 17), c, x, y + 36, w - 72);
        float top = y + 86, h = floor - top; Fill(Raised, x, top, w, h, 28); const float b = 6; float px = x + b, py = top + b, pw = w - 2 * b, ph = h - 2 * b;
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

    // ---------------------------------------------------------------- the dock: all apps, the open windows, and what is for this screen and the PC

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
    void DockPart(float x, float y, float right, bool windows)
    {
        bool hot = hover == "apps" || drawer; const float aw = 124; Fill(hot ? ButtonHot : Button_, x, y, aw, DockHeight, 14); for (int i = 0; i < 9; i++) Fill(Ink, x + 22 + i % 3 * 8, y + 19 + i / 3 * 8, 5.5f, 5.5f, 1.8f); T("Apps", F(BodyBold, 19), Ink, x + 56, y + 17); Tap("apps", x, y, aw, DockHeight, () => Drawer(!drawer));
        float rx = right + 12; rx -= 84; DockApp("Power", "\uE7E8", rx, y, 84, PowerMenu); rx -= 114; DockApp("Show desktop", "\uE7F4", rx, y, 112, () => ToDesktop(Mode.Desktop)); rx -= 96; DockApp("Customise", "\uE790", rx, y, 94, () => Tune(true));
        if (Config.HasGaming)
        {
            bool busy = GameBusy; string t = gm.Phase == State.TurningOff ? "Starting tools..." : busy ? "Switching..." : "Gaming mode"; float w = busy ? 140 : 114; rx -= w + 2; DockApp(t, "\uE7FC", rx, y, w, busy ? (Action)null : GamingOn);
        }
        if (windows) Shelf(x + aw + 14, y, rx - x - aw - 34);
    }
    void DockApp(string name, string icon, float x, float y, float w, Action go)
    {
        bool hot = go != null && hover == "a" + name; if (hot) Fill(Hover, x, y - 2, w, DockHeight + 4, 14);
        Middle(icon, F(Icons, 23), hot ? Ink : Soft, x + w / 2, y + 6, w); Middle(name, F(Body, 15.5f), hot ? Ink : Dim, x + w / 2, y + 35, w); Tap("a" + name, x, y - 2, w, DockHeight + 4, go);
    }
}
