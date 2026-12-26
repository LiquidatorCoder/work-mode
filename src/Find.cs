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
    class Found { public string Id, Title, Kind, Icon, Link, More = ""; public Bitmap Picture; public Action Go; public int Rank; }
    string find; int findAt; // null: closed
    static volatile List<Found> menu = new List<Found>(); static DateTime menuAt; static readonly Dictionary<string, Bitmap> pictures = new Dictionary<string, Bitmap>();
    const int FindRows = 8;

    void Find(string text) { if (find == null) ReadMenu(); find = text; findAt = 0; hover = ""; focus = ""; Invalidate(); }
    void FindClose() { find = null; hover = ""; Invalidate(); }

    // The shortcuts of the Start menu. Read again when they are older than five minutes.
    void ReadMenu()
    {
        if (demo || (DateTime.UtcNow - menuAt).TotalMinutes < 5) return; menuAt = DateTime.UtcNow;
        Later(() =>
        {
            var l = new List<Found>();
            foreach (var root in new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms }) foreach (string f in Links(Environment.GetFolderPath(root)))
            {
                string name = Path.GetFileNameWithoutExtension(f); if (Regex.IsMatch(name, @"\b(uninstall|readme|release notes|license|website|manual|documentation|help)\b", RegexOptions.IgnoreCase) || l.Any(x => x.Title.Equals(name, StringComparison.OrdinalIgnoreCase))) continue;
                l.Add(new Found { Id = "f" + f, Title = name, Kind = "App", Icon = "\uE71D", Link = f });
            }
            menu = l; return true;
        }, ok => Invalidate());
    }
    // A folder that cannot be read is left out.
    static IEnumerable<string> Links(string dir)
    {
        string[] files, folders; try { files = Directory.GetFiles(dir, "*.lnk"); folders = Directory.GetDirectories(dir); } catch (IOException) { yield break; } catch (UnauthorizedAccessException) { yield break; } catch (ArgumentException) { yield break; }
        foreach (string f in files) yield return f; foreach (string d in folders) if (!Path.GetFileName(d).Equals("Startup", StringComparison.OrdinalIgnoreCase)) foreach (string f in Links(d)) yield return f;
    }

    // 0: does not match. The start of the name counts most, then the start of a word, then anywhere. Every word that was typed has to match.
    public static int Match_(string name, string more, string typed)
    {
        string[] words = typed.Trim().ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); string n = name.ToLowerInvariant(), all = n + " " + more.ToLowerInvariant(); if (words.Length == 0) return 1;
        if (words.Any(w => !all.Contains(w))) return 0; string first = words[0];
        return n == typed.Trim().ToLowerInvariant() ? 5 : n.StartsWith(first) ? 4 : Regex.IsMatch(n, @"\b" + Regex.Escape(first)) ? 3 : n.Contains(first) ? 2 : 1;
    }

    List<Found> Matches()
    {
        var l = new List<Found>(); string typed = find ?? "";
        foreach (Win q in snap.Windows) { IntPtr h = q.Handle; l.Add(new Found { Id = "fw" + h, Title = q.Title, Kind = "Open window", Icon = "\uE737", Picture = q.Icon, Go = () => OpenWindows.Show(h) }); }
        if (Config.HasChats) foreach (Chat c in snap.Chats.OrderByDescending(c => c.NeedsYou)) { Chat q = c; l.Add(new Found { Id = "fc" + c.Id + "/" + l.Count, Title = c.Title, More = c.Project, Rank = c.NeedsYou ? 1 : 0, Kind = c.NeedsYou ? "Needs your answer" : "Chat in " + c.Project, Icon = "\uE8BD", Go = () => OpenChat(q) }); }
        foreach (Shortcut s in Apps_()) l.Add(new Found { Id = "fa" + s.Name, Title = s.Name, More = s.More, Kind = "App", Icon = s.Icon, Go = s.Go });
        if (typed.Trim() != "")
        {
            foreach (Found f in menu) if (!l.Any(x => x.Kind == "App" && x.Title.Equals(f.Title, StringComparison.OrdinalIgnoreCase))) { string file = f.Link, name = f.Title; f.Go = () => Launch(name, file, ""); l.Add(f); }
            Action<string, string, string, Action> act = (name, icon, more, go) => l.Add(new Found { Id = "fd" + name, Title = name, Kind = "Action", Icon = icon, More = more, Go = go });
            act("Show desktop", "\uE7F4", "windows taskbar", () => ToDesktop(Mode.Desktop)); act("Customise Work mode", "\uE790", "theme colours panels", () => Tune(true));
            if (typed.Trim().Length > 2) { act("Shut down", "\uE7E8", "power off", PowerMenu); act("Restart", "\uE777", "power reboot", PowerMenu); } // not by accident
            if (Config.HasGaming && !GameBusy) act("Turn on Gaming mode", "\uE7FC", "play", GamingOn); if (Config.HasEmulator && !emuBusy) act(snap.EmulatorBytes > 0 ? "Turn off the Android emulator" : "Turn on the Android emulator", "\uE8EA", "phone", EmulatorToggle);
        }
        foreach (Found f in l) { int m = Match_(f.Title, f.More, typed); f.Rank = m == 0 ? 0 : 2 * m + 3 * f.Rank; } // a chat that waits for an answer moves up
        return l.Where(f => f.Rank > 0).OrderByDescending(f => f.Rank).Take(FindRows).ToList(); // equal ones keep the order from above
    }

    void Open_(Found f) { FindClose(); f.Go(); }

    // Icons are looked up on the side, only for what is on the screen.
    Bitmap Picture(Found f)
    {
        if (f.Picture != null || f.Link == null) return f.Picture; string link = f.Link;
        lock (pictures) { Bitmap b; if (pictures.TryGetValue(link, out b)) return b; pictures[link] = null; }
        Later(() => { string from = IconFile(link); if (from == "") return false; using (Icon i = Icon.ExtractAssociatedIcon(from)) { Bitmap b = i.ToBitmap(); lock (pictures) pictures[link] = b; } return true; }, ok => { if (ok) Invalidate(); }); return null;
    }

    // Windows gives a shortcut itself only the picture of an empty page, so the picture comes from the program it opens. Empty when there is none.
    static string IconFile(string link)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")), l = shell.CreateShortcut(link); string icon = l.IconLocation, target = l.TargetPath;
        return new[] { Regex.Replace(icon ?? "", @",-?\d+$", ""), target ?? "" }.Select(f => Environment.ExpandEnvironmentVariables(f.Trim('"', ' '))).FirstOrDefault(f => Regex.IsMatch(f, @"\.(exe|ico)$", RegexOptions.IgnoreCase) && File.Exists(f)) ?? "";
    }

    void FindPart(float W, float H)
    {
        using (var b = new SolidBrush(Color.FromArgb(Look.Now.Light ? 110 : 170, 6, 7, 9))) g.FillRectangle(b, 0, 0, W * k + 1, H * k + 1);
        hits.Clear(); List<Found> l = Matches(); findAt = Math.Max(0, Math.Min(findAt, l.Count - 1)); const float w = 760, row = 58, head = 72; float x = (W - w) / 2, y = 26, h = head + Math.Max(1, l.Count) * row + 14 + 40;
        Fill(Panel, x, y, w, h, 20); Outline(Button_, x, y, w, h, 20, 1); T("\uE721", F(Icons, 22), Dim, x + 28, y + 25);
        Font f = F(Body, 24); string shown = find; while (shown.Length > 1 && Width_(shown, f) > w - 110) shown = shown.Substring(1); // the end stays in view
        float cx = x + 68; if (find == "") T("Open an app, window or chat", f, Dim, cx + 6, y + 19); else { T(shown, f, Ink, cx, y + 19); cx += Width_(shown, f) + 2; } Fill(Accent, cx, y + 21, 2.5f, 30, 1); Rule(x, y + head, w); y += head + 8;
        if (l.Count == 0) T("Nothing here has that name.", F(Body, 19), Dim, x + 28, y + 16);
        for (int i = 0; i < l.Count; i++, y += row)
        {
            Found q = l[i]; bool on = i == findAt; if (on) Fill(Button_, x + 10, y, w - 20, row - 4, 12); Bitmap pic = Picture(q);
            if (pic != null) g.DrawImage(pic, (x + 28) * k, (y + 14) * k, 26 * k, 26 * k); else T(q.Icon, F(Icons, 22), on ? Ink : Dim, x + 30, y + 16);
            float kw = Math.Min(230, Width_(q.Kind, F(Body, 16)) + 1); T(q.Title, F(on ? BodyBold : Body, 19), on ? Ink : Soft, x + 72, y + 14, w - 72 - kw - 60); T(q.Kind, F(Body, 16), q.Kind == "Needs your answer" ? Amber : Dim, x + w - 28 - kw, y + 17, kw); Tap(q.Id, x + 10, y, w - 20, row - 4, () => Open_(q));
        }
        if (l.Count == 0) y += row; T("\u2191\u2193 Move    Enter Open    Esc Close", F(Body, 15), Dim, x + 28, y + 12);
    }

    // Returns true when the key was used.
    bool FindKey(Keys key)
    {
        if (find == null) return false; List<Found> l;
        switch (key)
        {
            case Keys.Escape: FindClose(); return true;
            case Keys.Down: case Keys.Tab: findAt = findAt + 1 >= Matches().Count ? 0 : findAt + 1; Invalidate(); return true;
            case Keys.Up: case Keys.Tab | Keys.Shift: findAt = findAt == 0 ? Math.Max(0, Matches().Count - 1) : findAt - 1; Invalidate(); return true;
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
