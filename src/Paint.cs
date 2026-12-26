using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// How the screen gets painted. The layout (Screen.cs, Find.cs) only writes a list of what should be there. That list is compared with
// the one before, and only the places that differ are painted again, into a picture that is kept. So a screen where nothing changed costs nothing.
enum Ink_ { Text, Para, Fill, Ground, Line, Outline, Bar, Image, Phone, Graph, Parts, Logo }

struct Mark
{
    public Ink_ What; public RectangleF R; public Rectangle Box; public Color C; public float A; public Font F; public object O; // R: where, in pixels. Box: every pixel it can touch. A: a corner or a line width

    public bool Same(ref Mark m)
    {
        if (What != m.What || R != m.R || C != m.C || A != m.A || F != m.F) return false; if (ReferenceEquals(O, m.O)) return true;
        if (O == null || m.O == null) return false;
        float[] a = O as float[], b = m.O as float[]; if (a == null || b == null) return O.Equals(m.O); if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false; return true;
    }
    public int Hash() { unchecked { int h = (int)What * 397 ^ R.X.GetHashCode(); h = h * 397 ^ R.Y.GetHashCode(); h = h * 397 ^ R.Width.GetHashCode(); h = h * 397 ^ C.ToArgb(); return O is string ? h * 397 ^ O.GetHashCode() : h; } }
}

static class Marks
{
    // The places that differ. Everything outside of them looks the same in both lists.
    public static List<Rectangle> Changed(List<Mark> old, List<Mark> now, Rectangle all)
    {
        var dirty = new List<Rectangle>(); int from = 0, a = old.Count, b = now.Count; Mark x, y;
        while (from < a && from < b) { x = old[from]; y = now[from]; if (!x.Same(ref y)) break; from++; }
        while (a > from && b > from) { x = old[a - 1]; y = now[b - 1]; if (!x.Same(ref y)) break; a--; b--; }
        if (from == a && from == b) return dirty;

        // What is left is matched up one to one. A mark without a partner, or one that is painted in another order than before, is a change.
        var by = new Dictionary<int, List<int>>(); for (int i = from; i < a; i++) { int h = old[i].Hash(); List<int> l; if (!by.TryGetValue(h, out l)) by[h] = l = new List<int>(1); l.Add(i); }
        var kept = new bool[a]; int last = -1;
        for (int i = from; i < b; i++)
        {
            y = now[i]; List<int> l; int at = -1;
            if (by.TryGetValue(y.Hash(), out l)) for (int n = 0; n < l.Count; n++) { x = old[l[n]]; if (l[n] > last && !kept[l[n]] && x.Same(ref y)) { at = l[n]; break; } }
            if (at < 0) Add(dirty, y.Box, all); else { kept[at] = true; last = at; }
        }
        for (int i = from; i < a; i++) if (!kept[i]) Add(dirty, old[i].Box, all);
        return Joined(dirty);
    }

    static void Add(List<Rectangle> l, Rectangle r, Rectangle all) { r.Intersect(all); if (r.Width > 0 && r.Height > 0) l.Add(r); }

    // Places that touch are painted together, and so are places when painting them one by one would take longer.
    static List<Rectangle> Joined(List<Rectangle> l)
    {
        for (bool again = true; again; )
        {
            again = false;
            for (int i = 0; i < l.Count; i++) for (int n = l.Count - 1; n > i; n--)
            {
                Rectangle u = Rectangle.Union(l[i], l[n]); if (!l[i].IntersectsWith(l[n]) && Area(u) > Area(l[i]) + Area(l[n]) + 6000) continue;
                l[i] = u; l.RemoveAt(n); again = true;
            }
        }
        return l;
    }
    public static long Area(Rectangle r) { return (long)r.Width * r.Height; }

    public static GraphicsPath Round(float x, float y, float w, float h, float r)
    {
        var p = new GraphicsPath(); r = Math.Min(r, Math.Min(w, h) / 2); if (r < 0.5f) { p.AddRectangle(new RectangleF(x, y, w, h)); return p; }
        float d = r * 2; p.AddArc(x, y, d, d, 180, 90); p.AddArc(x + w - d, y, d, d, 270, 90); p.AddArc(x + w - d, y + h - d, d, d, 0, 90); p.AddArc(x, y + h - d, d, d, 90, 90); p.CloseFigure(); return p;
    }
    static GraphicsPath Round(RectangleF r, float corner) { return Round(r.X, r.Y, r.Width, r.Height, corner); }

    public static readonly StringFormat OneLine = new StringFormat(StringFormat.GenericTypographic) { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces }, Wrapped = new StringFormat(StringFormat.GenericTypographic);

    public static void Ready(Graphics g) { g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAlias; }

    // Paints this place. A mark that cannot be painted is left out, so one bad picture or letter never takes the whole screen with it.
    public static void Paint(Graphics g, List<Mark> l, Rectangle place, Color back)
    {
        g.ResetClip(); g.SetClip(place); int from = l.Count - 1; while (from >= 0 && !Hides(l[from], place)) from--; // what lies under a panel that fills this place cannot be seen
        if (from < 0) { from = 0; g.Clear(back); }
        for (int i = from; i < l.Count; i++)
        {
            Mark m = l[i]; if (!m.Box.IntersectsWith(place)) continue;
            try { One(g, ref m); }
            catch (Exception e) { Failed("painting " + m.What + ": " + e.GetType().Name + ": " + e.Message); g.ResetClip(); g.SetClip(place); Ready(g); }
        }
        g.ResetClip();
    }
    static bool Hides(Mark m, Rectangle place) { if (m.What == Ink_.Ground) return m.Box.Contains(place); if (m.What != Ink_.Fill || m.C.A != 255) return false; RectangleF r = m.R; float e = Math.Min(m.A, Math.Min(r.Width, r.Height) / 2) * 0.3f + 1; r.Inflate(-e, -e); return r.Contains(place); }
    static readonly HashSet<string> failed = new HashSet<string>();
    public static void Failed(string t) { lock (failed) if (failed.Count < 50 && failed.Add(t)) Note.Write(t); } // once each, because it can happen every second

    // A picture that lies under a veil of this color.
    static ImageAttributes Under(Color v)
    {
        var a = new ImageAttributes(); a.SetWrapMode(WrapMode.Clamp); if (v.A == 0) return a; float t = v.A / 255f, k = 1 - t;
        a.SetColorMatrix(new ColorMatrix(new[] { new[] { k, 0, 0, 0, 0 }, new[] { 0, k, 0, 0, 0 }, new[] { 0, 0, k, 0, 0 }, new float[] { 0, 0, 0, 1, 0 }, new[] { t * v.R / 255, t * v.G / 255, t * v.B / 255, 0, 1 } })); return a;
    }
    // The same color as with this veil over it.
    public static Color Under(Color c, Color v) { int t = v.A, k = 255 - t; return Color.FromArgb(c.A, (c.R * k + v.R * t + 127) / 255, (c.G * k + v.G * t + 127) / 255, (c.B * k + v.B * t + 127) / 255); }

    static void One(Graphics g, ref Mark m)
    {
        RectangleF r = m.R;
        switch (m.What)
        {
            case Ink_.Text: case Ink_.Para: using (var b = new SolidBrush(m.C)) g.DrawString((string)m.O, m.F, b, r, m.What == Ink_.Text ? OneLine : Wrapped); break;
            case Ink_.Ground: g.SmoothingMode = SmoothingMode.None; using (var b = new SolidBrush(m.C)) g.FillRectangle(b, m.Box); g.SmoothingMode = SmoothingMode.AntiAlias; break; // whole pixels, up to the edge
            case Ink_.Line: using (var p = new Pen(m.C, m.A)) g.DrawLine(p, r.X, r.Y, r.Right, r.Bottom); break;
            case Ink_.Outline: using (var p = new Pen(m.C, m.A)) using (var q = Round(r, (float)m.O)) g.DrawPath(p, q); break;
            case Ink_.Image:
            {
                var pic = (Bitmap)m.O; if (m.C.A == 0) { g.DrawImage(pic, r); break; }
                using (ImageAttributes a = Under(m.C)) g.DrawImage(pic, new[] { r.Location, new PointF(r.Right, r.Y), new PointF(r.X, r.Bottom) }, new RectangleF(0, 0, pic.Width, pic.Height), GraphicsUnit.Pixel, a); break;
            }
            case Ink_.Fill:
            {
                // Smooth edges are slow, so only the outer part gets them. The middle overlaps it a little.
                int e = (int)Math.Ceiling(m.A * 0.3f) + 2; var mid = Rectangle.FromLTRB((int)Math.Ceiling(r.X) + e, (int)Math.Ceiling(r.Y) + e, (int)r.Right - e, (int)r.Bottom - e);
                using (var b = new SolidBrush(m.C)) using (var p = Round(r, m.A))
                {
                    bool split = m.C.A == 255 && mid.Width > 8 && mid.Height > 8; if (split) p.AddRectangle(Rectangle.Inflate(mid, -2, -2));
                    g.FillPath(b, p); if (split) { g.SmoothingMode = SmoothingMode.None; g.FillRectangle(b, mid); g.SmoothingMode = SmoothingMode.AntiAlias; }
                }
                break;
            }
            case Ink_.Bar: // fades in from its left end
                using (var b = new LinearGradientBrush(RectangleF.Inflate(r, 2, 2), Color.FromArgb(120, m.C), m.C, LinearGradientMode.Horizontal)) using (var p = Round(r, r.Height / 2)) g.FillPath(b, p); break;
            case Ink_.Phone:
            {
                var pic = (Bitmap)m.O;
                using (ImageAttributes a = Under(m.C)) using (var b = new TextureBrush(pic, new Rectangle(0, 0, pic.Width, pic.Height), a)) using (var p = Round(r, m.A))
                {
                    if (pic.Width != r.Width || pic.Height != r.Height) b.ScaleTransform(r.Width / pic.Width, r.Height / pic.Height); // only until the next picture
                    b.TranslateTransform(r.X, r.Y, MatrixOrder.Append); g.SmoothingMode = SmoothingMode.None; g.FillPath(b, p); g.SmoothingMode = SmoothingMode.AntiAlias;
                }
                break;
            }
            case Ink_.Logo: using (var q = (GraphicsPath)((GraphicsPath)m.O).Clone()) using (var x = new Matrix(m.A, 0, 0, m.A, r.X, r.Y)) using (var b = new SolidBrush(m.C)) { q.Transform(x); g.FillPath(b, q); } break;
            case Ink_.Graph: case Ink_.Parts:
            {
                GraphicsState old = g.Save(); float k = m.A; // both lie at the bottom of a panel and follow its round corners
                using (var p = Round(r, 20 * k)) g.SetClip(p, CombineMode.Intersect); if (m.What == Ink_.Graph) Graph(g, r, k, m.C, (float[])m.O); else Parts(g, r, k, m.C, (float[])m.O); g.Restore(old); break;
            }
        }
    }

    public const float Base = 64; // the lower part of a panel, for its graph
    static void Graph(Graphics g, RectangleF r, float k, Color c, float[] v)
    {
        float end = r.Bottom, step = r.Width / 89f, sx = r.Right - (v.Length - 1) * step; var pts = new PointF[v.Length]; for (int i = 0; i < v.Length; i++) pts[i] = new PointF(sx + i * step, end - (14 + (Base - 17) * v[i] / 100) * k);
        using (var p = new GraphicsPath())
        {
            p.AddLines(pts); p.AddLine(new PointF(r.Right, end), new PointF(sx, end)); p.CloseFigure();
            using (var b = new LinearGradientBrush(new RectangleF(r.X, end - (Base + 1) * k, r.Width, (Base + 2) * k), Color.FromArgb(110, c), Color.FromArgb(24, c), LinearGradientMode.Vertical)) g.FillPath(b, p);
        }
        using (var p = new Pen(c, 2.5f * k) { LineJoin = LineJoin.Round }) g.DrawLines(p, pts);
    }
    // v: where it starts, how wide it is and how strong, for every part.
    static void Parts(Graphics g, RectangleF r, float k, Color c, float[] v)
    {
        g.SmoothingMode = SmoothingMode.None; const float h = 40;
        for (int i = 0; i + 2 < v.Length; i += 3) using (var b = new SolidBrush(Color.FromArgb((int)v[i + 2], c))) g.FillRectangle(b, v[i], r.Bottom - h * k, v[i + 1], h * k);
    }
}

// The picture of the screen. It is kept, so that showing it again is one copy.
class Canvas : IDisposable
{
    [StructLayout(LayoutKind.Sequential)] struct Info { public int Size, Width, Height; public short Planes, Bits; public int Compression, Image, X, Y, Used, Important, Colors; }
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref Info i, int use, out IntPtr bits, IntPtr section, int offset);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr to, int x, int y, int w, int h, IntPtr from, int fx, int fy, int op);

    public readonly Size Size; public readonly Bitmap Picture; public readonly Graphics G; IntPtr dc, dib, before;
    public Canvas(Size z)
    {
        Size = z; IntPtr bits; var i = new Info { Size = 40, Width = z.Width, Height = -z.Height, Planes = 1, Bits = 32 };
        dc = CreateCompatibleDC(IntPtr.Zero); dib = CreateDIBSection(dc, ref i, 0, out bits, IntPtr.Zero, 0); if (dc == IntPtr.Zero || dib == IntPtr.Zero) { Free(); throw new OutOfMemoryException("no memory for a picture of " + z); }
        before = SelectObject(dc, dib); try { Picture = new Bitmap(z.Width, z.Height, z.Width * 4, PixelFormat.Format32bppRgb, bits); G = Graphics.FromImage(Picture); Marks.Ready(G); } catch (Exception) { if (Picture != null) Picture.Dispose(); Free(); throw; }
    }
    public void Show(Graphics to, Rectangle r)
    {
        G.Flush(FlushIntention.Sync); IntPtr h = to.GetHdc(); try { BitBlt(h, r.X, r.Y, r.Width, r.Height, dc, r.X, r.Y, 0xCC0020); } finally { to.ReleaseHdc(h); }
    }
    void Free() { if (before != IntPtr.Zero) SelectObject(dc, before); if (dib != IntPtr.Zero) DeleteObject(dib); if (dc != IntPtr.Zero) DeleteDC(dc); before = dib = dc = IntPtr.Zero; }
    public void Dispose() { G.Dispose(); Picture.Dispose(); Free(); }
}

partial class Dashboard
{
    List<Mark> now = new List<Mark>(400), shown = new List<Mark>(400); Canvas canvas; bool stale = true, asked; int failures; Color shownBack;
    static readonly Bitmap ruler = new Bitmap(1, 1); static readonly Graphics measure = Graphics.FromImage(ruler);
    struct Said : IEquatable<Said> { public string T; public Font F; public bool Equals(Said o) { return ReferenceEquals(F, o.F) && T == o.T; } public override int GetHashCode() { return T.GetHashCode() ^ System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(F); } }
    readonly Dictionary<Said, float> widths = new Dictionary<Said, float>(); readonly Dictionary<Font, float> heights = new Dictionary<Font, float>();

    // Something changed. However often this is called, the screen is laid out once, as soon as the current message is handled.
    void Redraw()
    {
        stale = true; matches = null; if (asked || !IsHandleCreated || !Visible) return; // a hidden window is laid out when it shows
        asked = true; BeginInvoke((Action)(() => { asked = false; Frame(); }));
    }
    void Frame() { if (!stale || !Visible || closing) return; foreach (Rectangle r in Compose(ClientSize)) Invalidate(r); Update(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (ClientSize.Width < 1 || ClientSize.Height < 1) return;
        try { if (stale || canvas == null || canvas.Size != ClientSize) foreach (Rectangle r in Compose(ClientSize)) Invalidate(r); /* what Windows asked for can have gaps */ canvas.Show(e.Graphics, e.ClipRectangle); }
        catch (Exception x) { Marks.Failed("showing the screen: " + x.Message); } // an error that leaves OnPaint would make Windows Forms show a red cross until the next start
    }

    // Brings the picture up to date and returns the places that changed.
    List<Rectangle> Compose(Size z)
    {
        var all = new Rectangle(Point.Empty, z); bool fresh = canvas == null || canvas.Size != z;
        if (z.Width < 1 || z.Height < 1) return new List<Rectangle>(); stale = false;
        if (fresh) { DropCanvas(); canvas = new Canvas(z); }
        var works = hits.ToList(); try { Layout_(z); failures = 0; }
        catch (Exception e)
        {
            Marks.Failed("the screen could not be laid out: " + e); if (!fresh && ++failures < 5) { now.Clear(); hits.Clear(); hits.AddRange(works); return new List<Rectangle>(); } // the picture from before stays, and so does everything on it that can be clicked
            now.Clear(); hits.Clear(); T("This screen could not be drawn. Click anywhere for your normal desktop.", F(Body, 24), Ink, 56, 56); hits.Add(new Hit { Id = "help", R = all, Go = () => ToDesktop(Mode.Desktop) });
        }
        List<Rectangle> l = fresh || shownBack != Bg ? new List<Rectangle> { all } : Marks.Changed(shown, now, all);
        foreach (Rectangle r in l) Marks.Paint(canvas.G, now, r, Bg);
        shownBack = Bg; var old = shown; shown = now; now = old; now.Clear(); return l;
    }
    void DropCanvas() { if (canvas != null) canvas.Dispose(); canvas = null; shown.Clear(); stale = true; }

    // The whole screen at once, for pictures.
    void Draw(Graphics to, Size z) { Layout_(z); Marks.Ready(to); Marks.Paint(to, now, new Rectangle(Point.Empty, z), Bg); now.Clear(); }

    // ---------------------------------------------------------------- what the layout is made of

    Font F(string name, float px) { var key = new KeyValuePair<string, float>(name, px * k); Font f; if (!fonts.TryGetValue(key, out f)) fonts[key] = f = new Font(name, px * k, FontStyle.Regular, GraphicsUnit.Pixel); return f; }
    float Width_(string t, Font f)
    {
        var s = new Said { T = t, F = f }; float w; if (widths.TryGetValue(s, out w)) return w / k; if (widths.Count > 3000) widths.Clear(); // numbers and times never stop being new
        measure.TextRenderingHint = TextRenderingHint.AntiAlias; widths[s] = w = measure.MeasureString(t, f, 10000, Marks.OneLine).Width; return w / k;
    }
    void Put(Ink_ what, RectangleF r, Color c, float a = 0, Font f = null, object o = null, float edge = 2, float low = 0)
    {
        now.Add(new Mark { What = what, R = r, C = c, A = a, F = f, O = o, Box = Rectangle.FromLTRB((int)Math.Floor(r.Left - edge), (int)Math.Floor((low > 0 ? r.Bottom - low : r.Top) - edge), (int)Math.Ceiling(r.Right + edge), (int)Math.Ceiling(r.Bottom + edge)) });
    }
    RectangleF Px(float x, float y, float w, float h) { return new RectangleF(x * k, y * k, w * k, h * k); }

    void T(string t, Font f, Color c, float x, float y, float w = 2000)
    {
        if (string.IsNullOrEmpty(t) || w <= 0) return; float h; if (!heights.TryGetValue(f, out h)) heights[f] = h = f.Height * 1.2f; // Font.Height asks the screen each time
        Put(Ink_.Text, new RectangleF(x * k, y * k, w * k, h), c, 0, f, t); Mark m = now[now.Count - 1]; // the box holds only the letters, not all of the room they were given
        int edge = 3 + (int)(f.Size * 0.12f), end = (int)Math.Ceiling(x * k + Math.Min(w, Width_(t, f)) * k) + edge; m.Box = Rectangle.FromLTRB(m.Box.Left - edge, m.Box.Top, end, m.Box.Bottom); now[now.Count - 1] = m;
    }
    void TR(string t, Font f, Color c, float right, float y) { T(t, f, c, right - Width_(t, f), y); }
    void Para(string t, Font f, Color c, float x, float y, float w, float h) { Put(Ink_.Para, Px(x, y, w, h), c, 0, f, t); }
    void Fill(Color c, float x, float y, float w, float h, float r) { if (w > 0 && h > 0) Put(Ink_.Fill, Px(x, y, w, h), c, r * k); }
    // Dims what is there so far. Mixing the veil into the colors gives the same picture as painting it on top, without touching every pixel twice.
    void Veil(Color v, float y, float h, float W)
    {
        Rectangle at = Rectangle.Round(Px(0, y, W + 1, h));
        for (int i = 0; i < now.Count; i++) { Mark m = now[i]; if (!m.Box.IntersectsWith(at) || at.Top > 0 && m.R.Top < at.Top) continue; /* what begins above it stays bright */ m.C = m.What == Ink_.Image || m.What == Ink_.Phone ? v : Marks.Under(m.C, v); now[i] = m; }
        now.Insert(0, new Mark { What = Ink_.Ground, R = at, Box = at, C = Marks.Under(Bg, v) });
    }
    void Stroke(Color c, float thick, float x, float y, float x2, float y2) { float a = Math.Max(1, thick * k); Put(Ink_.Line, new RectangleF(x * k, y * k, (x2 - x) * k, (y2 - y) * k), c, a, null, null, a + 1); }
    void Rule(float x, float y, float w) { Stroke(Line, 1, x, y, x + w, y); }
    void Outline(Color c, float x, float y, float w, float h, float r, float thick) { Put(Ink_.Outline, Px(x, y, w, h), c, thick * k, null, r * k, thick * k + 1); }
    void Dot(Color c, float x, float y) { Fill(c, x, y, 10, 10, 5); }
    void Image_(Bitmap b, float x, float y, float size) { Put(Ink_.Image, Px(x, y, size, size), Color.Empty, 0, null, b); }
    void Tap(string id, float x, float y, float w, float h, Action go)
    {
        hits.Add(new Hit { Id = id, R = Px(x, y, w, h), Go = go }); if (focus == id) Outline(Ink, x - 4, y - 4, w + 8, h + 8, 12, 2);
    }
}
