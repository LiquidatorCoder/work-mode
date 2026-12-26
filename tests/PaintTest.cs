using System; using System.Collections.Generic; using System.Diagnostics; using System.Drawing; using System.Drawing.Imaging; using System.IO; using System.Linq; using System.Runtime.InteropServices;
// The screen is painted in parts. After every change it has to look exactly as if all of it had been painted again. Also: what happens when something cannot be painted.
partial class Dashboard
{
    [DllImport("user32.dll")] static extern int GetGuiResources(IntPtr process, int what);
    static int bad; static void Is(string what, bool ok, string more = "") { if (!ok) bad++; Console.WriteLine((ok ? "PASS " : "FAIL ") + what + (ok ? "" : " " + more)); }
    static int[] Pixels(Bitmap b)
    {
        var d = b.LockBits(new Rectangle(Point.Empty, b.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb); var p = new int[b.Width * b.Height]; Marshal.Copy(d.Scan0, p, 0, p.Length); b.UnlockBits(d); for (int i = 0; i < p.Length; i++) p[i] &= 0xFFFFFF; return p;
    }
    static Dashboard Demo_(string scene)
    {
        var d = new Dashboard { snap = new Snap(), demo = true }; Demo(scene, d.snap); for (int i = 0; i < 90; i++) { d.cpu.Add(20 + i % 17); d.disk.Add(i % 9); }
        foreach (Win w in d.snap.Windows) w.Icon = Square(32, Color.Orange); return d;
    }
    static Bitmap Square(int n, Color c) { var b = new Bitmap(n, n * 2 - n, PixelFormat.Format32bppPArgb); using (var g = Graphics.FromImage(b)) { g.Clear(Color.Transparent); using (var s = new SolidBrush(c)) g.FillEllipse(s, 1, 1, n - 3, n - 3); } return b; }

    // One thing that can happen while the screen is open.
    static string Change(Dashboard d, Random r)
    {
        Snap s = d.snap; int what = r.Next(17); d.matches = null;
        switch (what)
        {
            case 0: case 1: s.Cpu = r.Next(101); s.DiskBusy = r.Next(101); s.RamUsed = (long)(s.RamTotal * r.NextDouble()); d.cpu.Add(s.Cpu); d.disk.Add(s.DiskBusy); return "numbers";
            case 2: foreach (AppUse a in s.Apps) { a.Bytes = (long)r.Next(1, 3000) << 20; a.Cpu = r.Next(30); } return "apps";
            case 3: case 4: case 5: d.Compose(d.canvas == null ? new Size(1920, 1080) : d.canvas.Size); var l = d.hits.ToList(); d.hover = l.Count == 0 ? "" : l[r.Next(l.Count)].Id; return "mouse over " + d.hover;
            case 6: d.focus = d.hits.Count == 0 ? "" : d.hits[r.Next(d.hits.Count)].Id; return "keyboard on " + d.focus;
            case 7: d.find = d.find == null ? "" : d.find.Length > 3 ? null : d.find + "seto"[r.Next(4)]; d.findAt = r.Next(4); return "search " + d.find;
            case 8: d.drawer = !d.drawer; d.find = null; d.drawerRow = r.Next(6); return "drawer";
            case 9: d.drawerRow = r.Next(8); return "scroll";
            case 10: d.tuning = !d.tuning; return "customise";
            case 11: if (d.ask == null) d.PowerMenu(); else d.ask = null; return "question";
            case 12: d.toast = d.toast == "" ? "Opening something..." : ""; d.toastBad = r.Next(2) == 0; return "message";
            case 13: if (s.Chats.Count > 0 && r.Next(2) == 0) s.Chats.RemoveAt(r.Next(s.Chats.Count)); else s.Chats.Add(new Chat { Id = "n" + r.Next(999), Title = "A new chat with a long name, number " + r.Next(99), Project = "shop", State = "running", Since = DateTime.UtcNow.AddMinutes(-r.Next(300)), NeedsYou = r.Next(3) == 0 }); return "chats";
            case 14: if (s.Windows.Count > 0 && r.Next(2) == 0) s.Windows.RemoveAt(0); else s.Windows.Add(new Win { Title = "Window " + r.Next(99), Handle = (IntPtr)r.Next(100, 999), Icon = Square(32, Color.SkyBlue) }); return "windows";
            case 15: s.EmulatorBytes = s.EmulatorBytes == 0 ? 2L << 30 : 0; s.Emulator = Emu.Ready; d.phone = r.Next(3) == 0 ? null : Square(200 + r.Next(3) * 60, Color.Tomato); return "emulator";
            default: Config.Theme = Look.Themes[r.Next(Look.Themes.Length)].Id; Config.UseLook(); return "theme " + Config.Theme;
        }
    }

    // A small picture that is painted in two parts can be rounded differently by 1 of 255, which nobody can see.
    static bool Far(int a, int b) { return a != b && (Math.Abs((a & 255) - (b & 255)) > 2 || Math.Abs((a >> 8 & 255) - (b >> 8 & 255)) > 2 || Math.Abs((a >> 16) - (b >> 16)) > 2); }
    static bool SameAsNew(Dashboard d, Size z, out string where)
    {
        using (var b = new Bitmap(z.Width, z.Height, PixelFormat.Format32bppRgb))
        {
            // The bars of the running chats grow with the clock. When that happened in between, both pictures are made again.
            for (int i = 0; i < 9; i++) { using (var g = Graphics.FromImage(b)) d.Draw(g, z); if (d.Compose(z).Count == 0) break; } int[] want = Pixels(b), got = Pixels(d.canvas.Picture); int n = 0, first = -1;
            for (int i = 0; i < want.Length; i++) if (Far(want[i], got[i])) { n++; if (first < 0) first = i; } where = n + " pixels differ, the first at " + first % z.Width + "," + first / z.Width; return n == 0;
        }
    }

    public static int Test(string dir, int seed, int steps)
    {
        Note.Dir = dir; Directory.CreateDirectory(dir); Config.Load(Path.Combine(dir, "none"));
        menu = "Calculator|Calendar|Camera|Clock|Settings Tool|Docker|Figma|Git Bash|GIMP|Notepad|Obsidian|Paint|Photos|PowerShell|Steam|Terminal|Weather|Zoom|Sets|Setup A|Setup B|Setup C|Outlook|Tone|Toast|Teams|Edge|Editor".Split('|').Select(t => new Found { Id = "f" + t, Title = t, Kind = "App", Icon = "\uE71D", Link = t }).ToList();

        // the same picture, whatever happens
        var r = new Random(seed); var sizes = new[] { new Size(1920, 1080), new Size(1536, 864), new Size(2560, 1440), new Size(1600, 1200) }; string wrong = ""; double part = 0; int frames = 0;
        for (int round = 0; round < 4 && wrong == ""; round++)
        {
            Config.Theme = ""; Config.UseLook(); Dashboard d = Demo_(new[] { "demo-all", "demo-phone", "demo-basic", "demo-ci" }[round]); Size z = sizes[round]; d.Compose(z); string story = "";
            for (int i = 0; i < steps && wrong == ""; i++)
            {
                string did = Change(d, r); story += did + "; "; part += d.Compose(z).Sum(q => (double)Marks.Area(q)) / z.Width / z.Height; frames++; string where; if (!SameAsNew(d, z, out where)) wrong = "round " + round + ", " + where + " after: " + story;
            }
            d.DropCanvas();
        }
        Is("painted in parts, it looks the same as painted at once (" + frames + " changes, " + Math.Round(100 * part / frames) + "% of the screen painted on average)", wrong == "", wrong);

        // no work without a change, little work for a small one
        Config.Theme = ""; Config.UseLook(); var e = Demo_("demo-all"); var full = new Size(1920, 1080); e.Compose(full); Is("nothing changed: nothing is painted", e.Compose(full).Count == 0);
        e.hover = e.hits.First(h => h.Id.StartsWith("chat")).Id; Is("the mouse over one row paints less than 5% of the screen", e.Compose(full).Sum(q => Marks.Area(q)) < 1920 * 1080 / 20); e.hover = ""; e.Compose(full);
        e.snap.Cpu = 77; e.cpu.Add(77); Is("a new number and a longer graph paint less than 5%", e.Compose(full).Sum(q => Marks.Area(q)) < 1920 * 1080 / 20);

        // what cannot be painted is left out, and only that
        var gone = Square(32, Color.Red); gone.Dispose(); Config.Show("chats", false); Config.FoundChats = false; e.snap.Chats.Clear(); e.snap.Jobs.Clear(); e.snap.Windows[0].Icon = gone; e.Compose(full); int[] p = Pixels(e.canvas.Picture);
        Is("a broken picture does not stop the rest", p.Skip(1900 * 1).Take(1920 * 100).Any(x => x == (Ink.ToArgb() & 0xFFFFFF)) && File.ReadAllText(Path.Combine(dir, "log.txt")).Contains("painting Image")); e.snap.Windows[0].Icon = null;
        e.Compose(full); p = Pixels(e.canvas.Picture); Snap keep = e.snap; int can = e.hits.Count; e.snap = null; Is("a layout that fails leaves the picture from before, and its buttons work", e.Compose(full).Count == 0 && e.Compose(full).Count == 0 && Pixels(e.canvas.Picture).SequenceEqual(p) && e.hits.Count == can);
        for (int i = 0; i < 5; i++) e.Compose(full); Is("when it keeps failing, a click anywhere opens the desktop", e.hits.Count == 1 && e.hits[0].Id == "help");
        e.DropCanvas(); for (int i = 0; i < 3; i++) e.Compose(full); Is("without a picture from before there is a way out", e.hits.Count == 1 && e.hits[0].Go != null && Pixels(e.canvas.Picture).Any(x => x != (Bg.ToArgb() & 0xFFFFFF))); e.snap = keep; e.Compose(full); string w; Is("and it recovers", e.hits.Count > 5 && SameAsNew(e, full, out w));

        // the drawer dims what is below the numbers, and nothing above
        var o = Demo_("demo-phone"); o.phone = Square(300, Color.Tomato); o.Compose(full); int[] lit = Pixels(o.canvas.Picture); o.drawer = true; o.Compose(full); int[] dim = Pixels(o.canvas.Picture); int above = 1920 * ((int)o.drawerTop - 12);
        Is("the drawer leaves what is above it alone", dim.Take(above).SequenceEqual(lit.Take(above))); o.drawer = false; Config.Show("meters", false); o.Compose(full); lit = Pixels(o.canvas.Picture); o.drawer = true; o.Compose(full); dim = Pixels(o.canvas.Picture); above = 1920 * ((int)o.drawerTop - 12); Is("also without the numbers", dim.Take(above).SequenceEqual(lit.Take(above))); Config.Show("meters", true);

        // nothing piles up
        IntPtr me = Process.GetCurrentProcess().Handle; Action some = () => { for (int i = 0; i < 40; i++) { e.snap.Cpu = i; e.cpu.Add(i); e.find = i % 2 == 0 ? "s" : null; e.matches = null; if (i % 20 == 0) e.DropCanvas(); e.Compose(full); } };
        some(); GC.Collect(); GC.WaitForPendingFinalizers(); int before = GetGuiResources(me, 0); some(); some(); some(); Is("no Windows drawing objects pile up", GetGuiResources(me, 0) <= before + 2, before + " -> " + GetGuiResources(me, 0));
        for (int i = 0; i < 4000; i++) e.Width_("n" + i, e.F(Body, 18)); Is("measured texts do not pile up", e.widths.Count <= 3001);

        // only for reading: how long things take here
        e.find = null; Action<string, int, Action> time = (name, n, a) => { a(); var c = Stopwatch.StartNew(); for (int i = 0; i < n; i++) a(); Console.WriteLine("      {0}: {1:0.00} ms", name, c.Elapsed.TotalMilliseconds / n); }; int k_ = 0;
        time("the whole screen", 20, () => { e.shown.Clear(); e.Compose(full); }); time("nothing changed", 100, () => e.Compose(full)); time("one second later", 50, () => { e.snap.Cpu = k_++ % 90; e.cpu.Add(e.snap.Cpu); e.disk.Add(k_ % 7); e.Compose(full); }); time("one more letter in the search", 50, () => { e.matches = null; e.find = k_++ % 2 == 0 ? "se" : "set"; e.Compose(full); });
        return bad;
    }
}
static class PaintTest { [STAThread] static int Main(string[] a) { int bad = Dashboard.Test(Path.GetFullPath(a[0]), a.Length > 1 ? int.Parse(a[1]) : 7, a.Length > 2 ? int.Parse(a[2]) : 60); Console.WriteLine(bad == 0 ? "PASS" : "FAIL"); return bad; } }
