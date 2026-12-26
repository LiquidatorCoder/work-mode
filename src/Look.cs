using System;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

// The colors of the screen. A theme sets all of them; accent, background and text can then be changed one by one.
class Look
{
    public class Theme { public string Id, Name, Accent; public Color Bg, Ink, Dim; }
    public class Accent_ { public string Id; public Color OnDark, OnLight; }

    public static readonly Theme[] Themes = {
        new Theme { Id = "dark", Name = "Dark", Accent = "green", Bg = Rgb(13, 15, 18), Ink = Rgb(236, 239, 242), Dim = Rgb(154, 163, 174) },
        new Theme { Id = "black", Name = "Black", Accent = "teal", Bg = Rgb(0, 0, 0), Ink = Rgb(240, 240, 240), Dim = Rgb(156, 160, 164) },
        new Theme { Id = "midnight", Name = "Midnight", Accent = "blue", Bg = Rgb(13, 19, 36), Ink = Rgb(230, 236, 250), Dim = Rgb(150, 164, 196) },
        new Theme { Id = "plum", Name = "Plum", Accent = "violet", Bg = Rgb(25, 16, 31), Ink = Rgb(243, 235, 247), Dim = Rgb(178, 160, 188) },
        new Theme { Id = "light", Name = "Light", Accent = "green", Bg = Rgb(246, 247, 249), Ink = Rgb(22, 26, 31), Dim = Rgb(84, 93, 104) },
        new Theme { Id = "paper", Name = "Paper", Accent = "teal", Bg = Rgb(243, 237, 226), Ink = Rgb(43, 36, 28), Dim = Rgb(98, 85, 70) } };
    public static readonly Accent_[] Accents = {
        new Accent_ { Id = "green", OnDark = Rgb(0, 204, 106), OnLight = Rgb(0, 132, 70) },
        new Accent_ { Id = "teal", OnDark = Rgb(45, 200, 190), OnLight = Rgb(13, 118, 112) },
        new Accent_ { Id = "blue", OnDark = Rgb(92, 160, 255), OnLight = Rgb(28, 98, 214) },
        new Accent_ { Id = "violet", OnDark = Rgb(180, 140, 255), OnLight = Rgb(112, 66, 204) },
        new Accent_ { Id = "pink", OnDark = Rgb(244, 124, 184), OnLight = Rgb(186, 40, 118) },
        new Accent_ { Id = "grey", OnDark = Rgb(160, 170, 182), OnLight = Rgb(84, 94, 106) } };

    public static Look Now = Make("", "", "", "");

    public Color Bg, Raised, Panel, Hover, Line, Button, ButtonHot, Ink, Soft, Dim, Accent, AccentHot, OnAccent, Good, Amber, Red, OnRed, Knob;
    public bool Light; public string AccentId = ""; // empty: a color of the user's own

    // Everything can be empty: then the theme decides. Text that could not be read on the background is replaced.
    public static Look Make(string theme, string accent, string background, string text)
    {
        Theme t = Themes.FirstOrDefault(x => x.Id == theme) ?? Themes[0]; Color own; var l = new Look { Bg = t.Bg, Ink = t.Ink };
        bool changed = Parse(background, out own); if (changed) l.Bg = own;
        if (Parse(text, out own)) { l.Ink = own; changed = true; }
        if (Contrast(l.Ink, l.Bg) < 4.5) l.Ink = Contrast(Color.White, l.Bg) > Contrast(Color.Black, l.Bg) ? Color.White : Color.Black;
        l.Light = Bright(l.Bg) > Bright(l.Ink);
        l.Raised = l.Shade(0.05); l.Panel = l.Shade(0.075); l.Hover = l.Shade(0.105); l.Line = l.Shade(0.12); l.Button = l.Shade(0.16); l.ButtonHot = l.Shade(0.22); l.Soft = l.Shade(0.9);
        l.Dim = l.Clear(changed ? l.Shade(0.66) : t.Dim, 4.5, l.Panel); // small text, also on the customise panel
        if (Parse(accent, out own)) l.Accent = l.Clear(own, 3);
        else { Accent_ a = Accents.FirstOrDefault(x => x.Id == accent) ?? Accents.First(x => x.Id == t.Accent); l.AccentId = a.Id; l.Accent = l.Clear(l.Light ? a.OnLight : a.OnDark, 3); }
        l.AccentHot = Mix(l.Accent, l.Light ? Color.Black : Color.White, 0.15); l.OnAccent = On(l.Accent, Rgb(5, 26, 15));
        l.Knob = Contrast(Color.White, l.Accent) < 1.5 ? Color.Black : Color.White;
        // These say how something is going, so they do not follow the accent.
        l.Good = l.Clear(l.Light ? Accents[0].OnLight : Accents[0].OnDark, 3);
        l.Amber = l.Clear(l.Light ? Rgb(150, 84, 0) : Rgb(240, 173, 62), 4.5); l.Red = l.Clear(l.Light ? Rgb(190, 40, 34) : Rgb(240, 98, 88), 4.5); l.OnRed = On(l.Red, Rgb(18, 12, 12));
        return l;
    }

    public static bool Parse(string text, out Color c)
    {
        c = Color.Empty; if (!Regex.IsMatch(text ?? "", "^#?[0-9a-fA-F]{6}$")) return false;
        int n = int.Parse(text.TrimStart('#'), NumberStyles.HexNumber); c = Rgb(n >> 16, n >> 8 & 255, n & 255); return true;
    }
    public static string Hex(Color c) { return "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2"); }

    static Color Rgb(int r, int g, int b) { return Color.FromArgb(r, g, b); }
    static Color Mix(Color a, Color b, double t) { return Rgb((int)Math.Round(a.R + (b.R - a.R) * t), (int)Math.Round(a.G + (b.G - a.G) * t), (int)Math.Round(a.B + (b.B - a.B) * t)); }
    static Color On(Color back, Color dark) { return Contrast(dark, back) >= Contrast(Color.White, back) ? dark : Color.White; }
    public static Color On(Color back) { return On(back, Rgb(18, 12, 12)); }
    public Color Shade(double t) { return Mix(Bg, Ink, t); }
    // Moves a color towards the text color until it stands out enough from the background.
    Color Clear(Color c, double least) { return Clear(c, least, Bg); }
    Color Clear(Color c, double least, Color back) { for (int i = 0; i < 10; i++) { Color m = Mix(c, Ink, i / 10.0); if (Contrast(m, back) >= least) return m; } return Ink; }

    // Brightness and contrast as WCAG defines them.
    static double Bright(Color c) { Func<int, double> f = v => { double s = v / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }; return 0.2126 * f(c.R) + 0.7152 * f(c.G) + 0.0722 * f(c.B); }
    public static double Contrast(Color a, Color b) { double x = Bright(a), y = Bright(b); return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05); }
}
