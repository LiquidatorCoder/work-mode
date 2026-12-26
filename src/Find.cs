using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

// Typing anywhere on the screen finds windows, chats, apps and actions. The Start menu is closed in Work mode, so this takes its place.
partial class Dashboard
{
    class Found { public string Id, Title, Kind, Icon, Link, From = "", More = ""; public Bitmap Picture; public Action Go; public int Rank; public bool First; } // From: the file that holds its picture
    string find; int findAt; // null: closed
    static volatile List<Found> menu = new List<Found>(); static DateTime menuAt; static readonly Dictionary<string, Bitmap> pictures = new Dictionary<string, Bitmap>();
    const int FindRows = 8;

    void Find(string text) { drawer = false; if (find == null) ReadMenu(); find = text; findAt = 0; hover = ""; focus = ""; Redraw(); }
    void FindClose() { find = null; hover = ""; Redraw(); }

    // The shortcuts of the Start menu, by name. Looked through again when that was more than five minutes ago, but only new and changed ones are opened.
    class Link_ { public DateTime Written; public string Target = "", Icon = ""; }
    static Dictionary<string, Link_> links = new Dictionary<string, Link_>(StringComparer.OrdinalIgnoreCase); static bool reading;
    static readonly Regex NoApp = new Regex(@"\b(uninstall|readme|release notes|license|website|manual|documentation|help|updater|error reporter)\b", RegexOptions.IgnoreCase), Page = new Regex(@"\.(url|html?|txt|pdf|chm|rtf|md|docx?|ini|cfg)$", RegexOptions.IgnoreCase);
    void ReadMenu()
    {
        if (demo || reading || menuAt != DateTime.MinValue && Math.Abs((DateTime.UtcNow - menuAt).TotalMinutes) < 5) return; reading = true;
        Later(ListMenu, ok => { reading = false; if (ok) menuAt = DateTime.UtcNow; if (ok && (drawer || find != null)) Redraw(); });
    }
    static bool ListMenu()
    {
        var l = new List<Found>(); var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var seen = new Dictionary<string, Link_>(StringComparer.OrdinalIgnoreCase); dynamic shell = null;
        foreach (var root in new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms }) foreach (string f in Links(Environment.GetFolderPath(root)))
        {
            string name = Words.Clean(Path.GetFileNameWithoutExtension(f)); if (name == "" || NoApp.IsMatch(name) || names.Contains(name)) continue;
            Link_ k; bool read = true; DateTime at = File.GetLastWriteTimeUtc(f);
            if (!links.TryGetValue(f, out k) || k.Written != at)
            {
                k = new Link_ { Written = at }; if (shell == null) shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                try { dynamic s = shell.CreateShortcut(f); k.Target = s.TargetPath ?? ""; k.Icon = s.IconLocation ?? ""; } catch (Exception) { read = false; }
            }
            if (read) seen[f] = k; if (Page.IsMatch(k.Target)) continue; // a page to read, not an app
            names.Add(name); l.Add(new Found { Id = "f" + f, Title = name, Kind = "App", Icon = "\uE71D", Link = f, From = IconFile(k.Icon, k.Target) });
        }
        links = seen; menu = l.OrderBy(x => x.Title, StringComparer.CurrentCultureIgnoreCase).ToList(); return true;
    }
    // A folder that cannot be read is left out.
    static IEnumerable<string> Links(string dir)
    {
        string[] files, folders; try { files = Directory.GetFiles(dir, "*.lnk"); folders = Directory.GetDirectories(dir); } catch (IOException) { yield break; } catch (UnauthorizedAccessException) { yield break; } catch (ArgumentException) { yield break; }
        foreach (string f in files) yield return f; foreach (string d in folders) if (!Path.GetFileName(d).Equals("Startup", StringComparison.OrdinalIgnoreCase)) foreach (string f in Links(d)) yield return f;
    }

    // 0: does not match. The start of the name counts most, then the start of a word, then anywhere. Every word that was typed has to match.
    public static int Match_(string name, string more, string typed) { typed = typed.Trim(); return Match_(name, more, typed, typed.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)); }
    static int Match_(string name, string more, string typed, string[] words)
    {
        const StringComparison Any = StringComparison.OrdinalIgnoreCase; if (words.Length == 0) return 1;
        foreach (string w in words) if (name.IndexOf(w, Any) < 0 && more.IndexOf(w, Any) < 0) return 0;
        string first = words[0]; int at = name.IndexOf(first, Any); if (at < 0) return 1; if (at == 0) return name.Equals(typed, Any) ? 5 : 4;
        for (; at > 0; at = name.IndexOf(first, at + 1, Any)) if (!char.IsLetterOrDigit(name[at - 1]) && name[at - 1] != '_') return 3; return 2;
    }

    List<Found> matches; // kept until something changes
    List<Found> Matches() { return matches ?? (matches = Search()); }
    List<Found> Search()
    {
        var l = new List<Found>(); string typed = (find ?? "").Trim(); string[] words = typed.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        Action<Found> add = f => { int m = Match_(f.Title, f.More, typed, words); if (m > 0) { f.Rank = 2 * m + (f.First ? 3 : 0); l.Add(f); } }; // a chat that waits for an answer moves up
        foreach (Win q in snap.Windows) { IntPtr h = q.Handle; add(new Found { Id = "fw" + h, Title = q.Title, Kind = "Open window", Icon = "\uE737", Picture = q.Icon, Go = () => OpenWindows.Show(h) }); }
        if (Config.HasChats) { int n = 0; foreach (Chat c in snap.Chats.OrderByDescending(c => c.NeedsYou)) { Chat q = c; add(new Found { Id = "fc" + c.Id + "/" + n++, Title = c.Title, More = c.Project, First = c.NeedsYou, Kind = c.NeedsYou ? "Needs your answer" : "Chat in " + c.Project, Icon = "\uE8BD", Go = () => OpenChat(q) }); } }
        var own = new HashSet<string>(StringComparer.OrdinalIgnoreCase); foreach (Shortcut s in Apps_()) { own.Add(s.Name); add(new Found { Id = "fa" + s.Name, Title = s.Name, More = s.More, Kind = "App", Icon = s.Icon, Go = s.Go }); }
        if (typed != "")
        {
            foreach (Found f in menu) if (!own.Contains(f.Title)) { string file = f.Link, name = f.Title; f.Go = () => Launch(name, file, ""); add(f); }
            Action<string, string, string, Action> act = (name, icon, more, go) => add(new Found { Id = "fd" + name, Title = name, Kind = "Action", Icon = icon, More = more, Go = go });
            act("Show desktop", "\uE7F4", "windows taskbar", () => ToDesktop(Mode.Desktop)); act("Customise Work mode", "\uE790", "theme colours panels", () => Tune(true));
            if (typed.Length > 2) { act("Shut down", "\uE7E8", "power off", PowerMenu); act("Restart", "\uE777", "power reboot", PowerMenu); } // not by accident
            if (Config.HasGaming && !GameBusy) act("Turn on Gaming mode", "\uE7FC", "play", GamingOn); if (Config.HasEmulator && !emuBusy) act(snap.EmulatorBytes > 0 ? "Turn off the Android emulator" : "Turn on the Android emulator", "\uE8EA", "phone", EmulatorToggle);
        }
        return l.OrderByDescending(f => f.Rank).Take(FindRows).ToList(); // equal ones keep the order from above
    }

    void Open_(Found f) { FindClose(); f.Go(); }

    // Icons are looked up on the side, only for what is on the screen.
    Bitmap Picture(Found f)
    {
        if (f.Picture != null || string.IsNullOrEmpty(f.From)) return f.Picture; string from = f.From;
        lock (pictures) { Bitmap b; if (pictures.TryGetValue(from, out b)) return b; pictures[from] = null; }
        Later(() => LoadPicture(from), ok => { if (ok) Redraw(); }); return null;
    }
    // For an app without a picture of its own.
    void Letter(string name, float x, float y, float size) { Fill(ButtonHot, x, y, size, size, 7); Middle(name.Substring(0, 1).ToUpper(), F(BodyBold, size * 0.52f), Soft, x + size / 2, y + size * 0.15f, size); }
    static bool LoadPicture(string from) { Bitmap b = OpenWindows.IconIn(from); lock (pictures) pictures[from] = b; return b != null; }

    // Windows gives a shortcut itself only the picture of an empty page, so the picture comes from the program it opens. Empty when there is none.
    // Only from a drive of this PC: asking a server for a picture would send it the user's sign-in, and could take minutes.
    public static string IconFile(string icon, string target)
    {
        foreach (string x in new[] { Regex.Replace(icon, @",-?\d+$", ""), target })
        {
            string f = Environment.ExpandEnvironmentVariables(x.Trim('"', ' ')); if (!Regex.IsMatch(f, @"^[a-z]:\\.*\.(exe|ico)\z", RegexOptions.IgnoreCase)) continue;
            try { if (new DriveInfo(f.Substring(0, 1)).DriveType != DriveType.Network && File.Exists(f)) return f; } catch (Exception) { }
        }
        return "";
    }

    void FindPart(float W, float H)
    {
        Veil(Color.FromArgb(Look.Now.Light ? 110 : 170, 6, 7, 9), 0, H + 1, W);
        hits.Clear(); List<Found> l = Matches(); findAt = Math.Max(0, Math.Min(findAt, l.Count - 1)); const float w = 760, row = 58, head = 72; float x = (W - w) / 2, y = 26, h = head + Math.Max(1, l.Count) * row + 14 + 40;
        Fill(Panel, x, y, w, h, 20); Outline(Button_, x, y, w, h, 20, 1); T("\uE721", F(Icons, 22), Dim, x + 28, y + 25);
        Font f = F(Body, 24); string shown = find; while (shown.Length > 1 && Width_(shown, f) > w - 110) shown = shown.Substring(1); // the end stays in view
        float cx = x + 68; if (find == "") T("Open an app, window or chat", f, Dim, cx + 6, y + 19); else { T(shown, f, Ink, cx, y + 19); cx += Width_(shown, f) + 2; } Fill(Accent, cx, y + 21, 2.5f, 30, 1); Rule(x, y + head, w); y += head + 8;
        if (l.Count == 0) T("Nothing here has that name.", F(Body, 19), Dim, x + 28, y + 16);
        for (int i = 0; i < l.Count; i++, y += row)
        {
            Found q = l[i]; bool on = i == findAt; if (on) Fill(Button_, x + 10, y, w - 20, row - 4, 12); Bitmap pic = Picture(q);
            if (pic != null) Image_(pic, x + 28, y + 14, 26); else if (q.Link != null) Letter(q.Title, x + 28, y + 14, 26); else T(q.Icon, F(Icons, 22), on ? Ink : Dim, x + 30, y + 16);
            float kw = Math.Min(230, Width_(q.Kind, F(Body, 16)) + 1); T(q.Title, F(on ? BodyBold : Body, 19), on ? Ink : Soft, x + 72, y + 14, w - 72 - kw - 60); T(q.Kind, F(Body, 16), q.Kind == "Needs your answer" ? Amber : Dim, x + w - 28 - kw, y + 17, kw); Tap(q.Id, x + 10, y, w - 20, row - 4, () => Open_(q));
        }
        if (l.Count == 0) y += row; T("\u2191\u2193 Move    Enter Open    Esc Close", F(Body, 15), Dim, x + 28, y + 12);
    }

    // ---------------------------------------------------------------- the drawer: every app, over the button that opens it

    bool drawer; int drawerRow, drawerMax, drawerSeen = 6; float drawerTop; const int DrawerColumns = 4; // it opens below the CPU, memory and disk, so those stay in view
    void Drawer(bool open) { drawer = open; drawerRow = 0; hover = ""; focus = ""; if (open) ReadMenu(); Redraw(); }
    void DrawerScroll(int rows) { int to = Math.Max(0, Math.Min(drawerMax, drawerRow + rows)); if (to != drawerRow) { drawerRow = to; hover = ""; Redraw(); } }

    void DrawerPart(float W, float x, float bottom)
    {
        List<Shortcut> main = Apps_(); List<Found> all = menu; int rows = Math.Max(1, (all.Count + DrawerColumns - 1) / DrawerColumns), seen = Math.Min(rows, drawerSeen = Math.Max(4, Math.Min(10, (int)((bottom - 14 - drawerTop - 246) / 48)))); drawerMax = rows - seen; drawerRow = Math.Min(drawerRow, drawerMax);
        const float pad = 24, cell = 270, row = 48, tile = 104; float w = pad * 2 + cell * DrawerColumns + 12, h = pad + 34 + tile + 22 + 38 + seen * row + pad, y = bottom - 14 - h;
        Veil(Color.FromArgb(Look.Now.Light ? 70 : 130, 6, 7, 9), drawerTop - Gap / 2, bottom - 7 - drawerTop + Gap / 2, W);
        hits.RemoveAll(q => q.Id != "apps"); Fill(Panel, x, y, w, h, 20); Outline(Button_, x, y, w, h, 20, 1);

        float cy = y + pad, tw = (w - 2 * pad + 10) / main.Count; T("Pinned", F(BodyBold, 18), Dim, x + pad, cy - 4);
        bool on = hover == "search"; Fill(on ? ButtonHot : Button_, x + w - pad - 320, cy - 12, 320, 36, 10); T("\uE721", F(Icons, 15), Dim, x + w - pad - 306, cy - 1); T("Type to search", F(Body, 16), on ? Ink : Dim, x + w - pad - 280, cy - 5); cy += 34;
        for (int i = 0; i < main.Count; i++)
        {
            Shortcut s = main[i]; string id = "m" + s.Name; bool hot = hover == id; float cx = x + pad + i * tw; Fill(hot ? ButtonHot : Button_, cx, cy, tw - 10, tile, 14);
            float mid = cx + (tw - 10) / 2; Middle(s.Icon, F(Icons, 32), Ink, mid, cy + 20, tw); Middle(s.Name, F(BodyBold, 17), Ink, mid, cy + 66, tw - 12); Tap(id, cx, cy, tw - 10, tile, () => { Drawer(false); s.Go(); });
        }
        cy += tile + 22; float sy = y + pad; T("All apps", F(BodyBold, 18), Dim, x + pad, cy); cy += 38; if (all.Count == 0) T("Looking for your apps...", F(Body, 18), Dim, x + pad, cy + 10);
        for (int i = drawerRow * DrawerColumns; i < Math.Min(all.Count, (drawerRow + seen) * DrawerColumns); i++)
        {
            Found f = all[i]; float cx = x + pad + i % DrawerColumns * cell, ry = cy + (i / DrawerColumns - drawerRow) * row; bool hot = hover == f.Id; string link = f.Link, name = f.Title; if (hot) Fill(Button_, cx - 8, ry, cell - 6, row - 4, 10); Bitmap pic = Picture(f);
            if (pic != null) Image_(pic, cx, ry + 8, 28); else Letter(f.Title, cx, ry + 8, 28); T(name, F(Body, 17), hot ? Ink : Soft, cx + 42, ry + 10, cell - 64); Tap(f.Id, cx - 8, ry, cell - 6, row - 4, () => { Drawer(false); Launch(name, link, ""); });
        }
        Tap("search", x + w - pad - 320, sy - 12, 320, 36, () => Find(""));
        if (drawerMax > 0) { float bh = seen * row - 4, th = Math.Max(40, bh * seen / rows); Fill(Button_, x + w - 16, cy, 5, bh, 2.5f); Fill(Dim, x + w - 16, cy + (bh - th) * drawerRow / drawerMax, 5, th, 2.5f); }
    }
    // The arrow keys move the frame that Tab moves too.
    bool DrawerKey(Keys key)
    {
        if (key == Keys.Escape) { Drawer(false); focus = "apps"; return true; } if (key == Keys.PageDown || key == Keys.PageUp) { focus = ""; DrawerScroll(key == Keys.PageDown ? drawerSeen : -drawerSeen); return true; }
        int step = key == Keys.Right ? 1 : key == Keys.Left ? -1 : key == Keys.Down ? DrawerColumns : key == Keys.Up ? -DrawerColumns : 0; if (step == 0) return false;
        var l = hits.Where(q => q.Go != null && q.Id != "apps" && q.Id != "search").ToList(); if (l.Count == 0) return true; int tools = l.Count(q => q.Id[0] == 'm'), at = l.FindIndex(q => q.Id == focus), to = at < 0 ? 0 : at + step;
        if (at >= 0 && at < tools && step == DrawerColumns) to = tools + Math.Min(at * DrawerColumns / tools, l.Count - tools - 1); else if (at >= tools && to < tools && step == -DrawerColumns) { if (drawerRow > 0) { DrawerScroll(-1); return true; } to = Math.Min(tools - 1, (at - tools) * tools / DrawerColumns); }
        if (to >= l.Count) { if (drawerRow == drawerMax) return true; string under = Below(tools, at, step); DrawerScroll(1); focus = under; return true; }
        focus = l[Math.Max(0, to)].Id; Redraw(); return true;
    }
    // The app below or after the one that has the frame, one row further down than what is on the screen.
    string Below(int tools, int at, int step) { var a = menu; return a[Math.Min(a.Count - 1, drawerRow * DrawerColumns + at - tools + step)].Id; }

    // Returns true when the key was used.
    bool FindKey(Keys key)
    {
        if (find == null) return false; List<Found> l;
        switch (key)
        {
            case Keys.Escape: FindClose(); return true;
            case Keys.Down: case Keys.Tab: findAt = findAt + 1 >= Matches().Count ? 0 : findAt + 1; Redraw(); return true;
            case Keys.Up: case Keys.Tab | Keys.Shift: findAt = findAt == 0 ? Math.Max(0, Matches().Count - 1) : findAt - 1; Redraw(); return true;
            case Keys.Enter: l = Matches(); if (findAt < l.Count) Open_(l[findAt]); return true;
            case Keys.Back: if (find == "") FindClose(); else Find(find.Substring(0, find.Length - 1)); return true;
            case Keys.Control | Keys.Back: Find(Regex.Replace(find, @"\S*\s*$", "")); return true;
        }
        return false;
    }
    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        if (!char.IsControl(e.KeyChar) && mode == Mode.Work && !welcome && ask == null && !tuning && (find != null || e.KeyChar != ' ') && (find ?? "").Length < 100) { Find((find ?? "") + e.KeyChar); e.Handled = true; }
        base.OnKeyPress(e);
    }
}
