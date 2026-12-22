using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Booth.Core.Tours;

namespace Booth.App;

/// Draws a walkthrough's moving pictures: small versions of Booth's own screens, in Booth's colours
/// (coral = your voice and recording, lilac = what Booth does). Each picture is a function of Drawn (0..1),
/// and is complete and still at 1.
public sealed class TourStage : Control
{
    public static readonly StyledProperty<TourArt> ArtProperty = AvaloniaProperty.Register<TourStage, TourArt>(nameof(Art));
    public static readonly StyledProperty<IReadOnlyList<string>?> LabelsProperty = AvaloniaProperty.Register<TourStage, IReadOnlyList<string>?>(nameof(Labels));
    public static readonly StyledProperty<double> DrawnProperty = AvaloniaProperty.Register<TourStage, double>(nameof(Drawn));
    static TourStage() => AffectsRender<TourStage>(ArtProperty, LabelsProperty, DrawnProperty);
    public TourArt Art { get => GetValue(ArtProperty); set => SetValue(ArtProperty, value); }
    public IReadOnlyList<string>? Labels { get => GetValue(LabelsProperty); set => SetValue(LabelsProperty, value); }
    public double Drawn { get => GetValue(DrawnProperty); set => SetValue(DrawnProperty, value); }

    // Everything is laid out on a 720 x 280 page, scaled to fit.
    const double W = 720, H = 280;
    static readonly IBrush Ground = Ink.Brush(0x141216), Stage = Ink.Brush(0x1E1B22), Mint = Ink.Brush(0x7EE0A8), Blue = Ink.Brush(0x7FB2FF);
    static readonly IBrush[] LaneInks = [Ink.Coral, Ink.Lilac, Blue, Ink.Mist, Mint];

    DrawingContext c = null!;
    double p;
    string[] L = [];

    public override void Render(DrawingContext ctx)
    {
        c = ctx;
        p = Drawn;
        L = Labels?.ToArray() ?? [];
        ctx.DrawRectangle(Ground, null, new Rect(Bounds.Size));
        var k = Math.Min(Bounds.Width / W, Bounds.Height / H);
        using (ctx.PushClip(new Rect(Bounds.Size)))
        using (ctx.PushTransform(Matrix.CreateScale(k, k) * Matrix.CreateTranslation((Bounds.Width - W * k) / 2, (Bounds.Height - H * k) / 2)))
            switch (Art)
            {
                case TourArt.Sing: Sing(); break;
                case TourArt.Chords: Chords(); break;
                case TourArt.Lanes: Lanes(); break;
                case TourArt.Cards: Cards(); break;
                case TourArt.Steps: Steps(); break;
                case TourArt.Paste: Paste(); break;
                case TourArt.Chat: Chat(); break;
                case TourArt.Sliders: Sliders(); break;
                case TourArt.Versions: Versions(); break;
                case TourArt.Master: Master(); break;
                case TourArt.HandOff: HandOff(); break;
                case TourArt.Jump: Map(loops: false); break;
                case TourArt.SongMap: Map(loops: true); break;
                case TourArt.File: FileIn(); break;
                case TourArt.Mic: Mic(); break;
                case TourArt.Range: Range(); break;
                case TourArt.Words: Words(); break;
                case TourArt.Voices: Voices(); break;
                case TourArt.Takes: Takes(); break;
            }
    }

    // ---------- drawing helpers ----------

    string Label(int i) => i < L.Length ? L[i] : "";

    /// Eased 0..1 while Drawn goes from a to b.
    double At(double a, double b)
    {
        var x = Math.Clamp((p - a) / (b - a), 0, 1);
        return x * x * (3 - 2 * x);
    }
    static double Mix(double a, double b, double t) => a + (b - a) * t;

    void Box(double x, double y, double w, double h, IBrush? fill, double r = 8, IPen? pen = null)
    {
        if (w > 0 && h > 0) c.DrawRectangle(fill, pen, new RoundedRect(new Rect(x, y, w, h), Math.Min(r, Math.Min(w, h) / 2)));
    }

    /// Text placed by its left (0), middle (0.5) or right (1) edge, centred on y. Shrinks to fit maxW.
    double Say(string s, double x, double y, double size, IBrush ink, double align = 0, FontWeight w = FontWeight.Medium, bool mono = false, double maxW = 1000)
    {
        if (s.Length == 0) return 0;
        var t = Ink.Text(s, mono ? Ink.Mono : Ink.Body(w), size, ink);
        while (t.Width > maxW && size > 8) t = Ink.Text(s, mono ? Ink.Mono : Ink.Body(w), size -= 0.5, ink);
        c.DrawText(t, new Point(x - t.Width * align, y - t.Height / 2));
        return t.Width;
    }

    void Icon(string key, double x, double y, double size, IBrush ink)
    {
        if (Application.Current?.FindResource(key) is not Geometry g) return;
        using (c.PushTransform(Matrix.CreateScale(size / 24, size / 24) * Matrix.CreateTranslation(x - size / 2, y - size / 2))) c.DrawGeometry(ink, null, g);
    }

    void Tick(double x, double y, double grow)
    {
        if (grow <= 0) return;
        c.DrawEllipse(Mint, null, new Point(x, y), 11 * grow, 11 * grow);
        if (grow > 0.6) Icon("IconCheck", x, y, 14, Ground);
    }

    static readonly Geometry Arrow = Geometry.Parse("M0,0 L0,19 L4.6,14.8 L7.8,22 L11,20.6 L7.9,13.6 L14,13.2 Z");

    /// The pointer moving through points, pressing at the end of each move. Stops: (time, x, y).
    void Pointer(params (double T, double X, double Y)[] stops)
    {
        double x = stops[0].X, y = stops[0].Y, ring = 0;
        for (var i = 1; i < stops.Length; i++)
        {
            var m = At(stops[i].T - 0.13, stops[i].T);
            x = Mix(x, stops[i].X, m);
            y = Mix(y, stops[i].Y, m);
            if (p > stops[i].T && p < stops[i].T + 0.1) ring = (p - stops[i].T) / 0.1;
        }
        if (ring > 0) c.DrawEllipse(null, new Pen(Ink.Brush(0xF4F1EC, 1 - ring), 2), new Point(x, y), 6 + 16 * ring, 6 + 16 * ring);
        using (c.PushTransform(Matrix.CreateTranslation(x, y))) c.DrawGeometry(Ink.Paper, new Pen(Ground, 1.5), Arrow);
    }

    /// A made-up but steady melody, 0..1 high.
    static double Melody(double x) => 0.5 + 0.26 * Math.Sin(x * 7.1) + 0.14 * Math.Sin(x * 17 + 1.3);
    /// Loudness of a sung phrase, 0..1, with gaps for breath.
    static double Loud(double x) => (0.35 + 0.65 * Math.Abs(Math.Sin(x * 23) * Math.Cos(x * 9 + 0.6))) * (x % 0.34 > 0.29 ? 0.12 : 1);

    void Wave(double x, double y, double w, double h, IBrush ink, double from = 0, double to = 1, Func<double, double>? shape = null)
    {
        const double step = 6;
        for (double i = 0; i < w - 3; i += step)
        {
            var f = i / w;
            if (f < from || f > to) continue;
            var bar = Math.Max(3, h * (shape ?? Loud)(f));
            Box(x + i, y - bar / 2, 3.5, bar, ink, 2);
        }
    }

    void SungLine(double x, double y, double w, double h, double upTo, IBrush ink, double shift = 0)
    {
        const double step = 9;
        for (double i = 0; i < w * upTo; i += step)
        {
            var f = i / w;
            if (f % 0.34 > 0.3) continue;   // a breath
            Box(x + i, y + h * (1 - Melody(f)) + shift - 3.5, 8, 7, ink, 3.5);
        }
    }

    void ScaleLines(double x, double y, double w, double h)
    {
        for (var i = 0; i < 7; i++) Box(x, y + h * i / 6, w, 1.2, Ink.Brush(0xB9A8FF, i == 3 ? 0.45 : 0.18), 0);
    }

    // ---------- the pictures ----------

    void Sing()
    {
        Box(60, 40, 600, 200, Stage, 16);
        Say(Label(0), 84, 66, 15, Ink.Mist);
        ScaleLines(84, 100, 552, 110);
        var sung = At(0.06, 0.95) * 1;
        SungLine(84, 100, 552, 110, sung, Ink.Coral);
        if (sung < 1)
        {
            var f = sung;
            c.DrawEllipse(Ink.Brush(0xFF6A3D, 0.25), null, new Point(84 + 552 * f, 100 + 110 * (1 - Melody(f))), 13, 13);
        }
        // the tally light
        c.DrawEllipse(Ink.Brush(0xFF6A3D, 0.55 + 0.45 * Math.Cos(p * 30)), null, new Point(632, 66), 6, 6);
    }

    void Chords()
    {
        ScaleLines(60, 48, 600, 84);
        SungLine(60, 48, 600, 84, At(0, 0.5), Ink.Coral);
        var n = Math.Max(1, L.Length);
        var w = (600 - 14.0 * (n - 1)) / n;
        var playing = (int)Math.Floor(Math.Clamp((p - 0.5) / 0.46, 0, 0.999) * n);
        for (var i = 0; i < n; i++)
        {
            var show = At(0.12 + 0.36 * i / n, 0.24 + 0.36 * i / n);
            if (show <= 0) continue;
            var x = 60 + i * (w + 14);
            var on = p > 0.5 && i == playing;
            using (c.PushOpacity(show))
            {
                Box(x, 166 + 14 * (1 - show), w, 70, on ? Ink.LilacDeep : Stage, 12, new Pen(on ? Ink.Lilac : Ink.Line2, on ? 2 : 1));
                Say(L[i], x + w / 2, 201 + 14 * (1 - show), 26, on ? Ink.Lilac : Ink.Paper, 0.5, FontWeight.SemiBold);
            }
        }
    }

    void Lanes()
    {
        var n = Math.Max(1, L.Length);
        var rowH = Math.Min(54, 216.0 / n);
        var top = (H - n * rowH) / 2;
        for (var i = 0; i < n; i++)
        {
            var show = At(0.04 + 0.5 * i / n, 0.2 + 0.5 * i / n);
            if (show <= 0) continue;
            var y = top + i * rowH;
            var ink = LaneInks[(n == 3 ? i + 1 : i) % LaneInks.Length];   // three lanes = the band without a voice
            using (c.PushOpacity(show))
            {
                Say(L[i], 60, y + rowH / 2, 16, Ink.Paper, 0, FontWeight.SemiBold);
                Box(190, y + 6, 470, rowH - 12, Ink.Raised, 8);
                for (var b = 0; b < 4; b++)
                {
                    if (i == n - 2 && b == 0) continue;   // the bass waits a part
                    var grow = At(0.1 + 0.5 * i / n + b * 0.04, 0.22 + 0.5 * i / n + b * 0.04);
                    Box(190 + b * 118.5, y + 6, 114 * grow, rowH - 12, ink, 8);
                }
            }
        }
        var play = At(0.62, 1);
        if (p > 0.62) Box(188 + 470 * play, top - 6, 3, n * rowH + 12, Ink.Paper, 1.5);
    }

    void Cards()
    {
        var n = Math.Max(1, L.Length);
        var w = (620 - 18.0 * (n - 1)) / n;
        var pick = n / 2;
        double X(int i) => 50 + i * (w + 18);
        for (var i = 0; i < n; i++)
        {
            var show = At(0.02 + i * 0.05, 0.14 + i * 0.05);
            var on = i == 0 ? p is > 0.32 and < 0.6 : i == pick && p > 0.6;
            var chosen = i == pick && p > 0.84;
            using (c.PushOpacity(show))
            {
                Box(X(i), 52, w, 176, chosen ? Ink.LilacDeep : Stage, 16, new Pen(chosen ? Ink.Lilac : Ink.Line2, chosen ? 2.5 : 1));
                Say(L[i], X(i) + 20, 84, 19, Ink.Paper, 0, FontWeight.SemiBold, maxW: w - 60);
                Wave(X(i) + 20, 138, w - 40, 46, on ? Ink.Coral : Ink.Line2, shape: f => Loud(f + i * 0.21) * (on ? 0.75 + 0.25 * Math.Sin(p * 60 + f * 20) : 0.8));
                Box(X(i) + 20, 182, 34, 30, on ? Ink.Coral : Ink.Raised, 15);
                Icon(on ? "IconStop" : "IconPlay", X(i) + 37, 197, 14, on ? Ground : Ink.Paper);
                if (i == pick) Tick(X(i) + w - 26, 84, At(0.84, 0.92));
            }
        }
        Pointer((0, 660, 262), (0.32, X(0) + 40, 200), (0.6, X(pick) + 40, 200), (0.84, X(pick) + w * 0.6, 100));
    }

    void Steps()
    {
        var n = Math.Max(1, L.Length);
        var rowH = Math.Min(54, 212.0 / n);
        var top = (H - n * rowH) / 2;
        for (var i = 0; i < n; i++)
        {
            var y = top + (i + 0.5) * rowH;
            var opened = i == 1 && p > 0.82;
            if (opened) Box(150, y - rowH / 2 + 3, 420, rowH - 6, Ink.LilacDeep, 10, new Pen(Ink.Lilac, 1.5));
            c.DrawEllipse(null, new Pen(Ink.Line2, 2), new Point(180, y), 11, 11);
            var done = At(0.06 + 0.56 * i / n, 0.14 + 0.56 * i / n);
            Tick(180, y, done);
            Say(L[i], 210, y, 18, done > 0 ? Ink.Paper : Ink.Haze);
            if (opened) Icon("IconPencil", 544, y, 16, Ink.Lilac);
        }
        if (p > 0.62) Pointer((0.62, 620, 250), (0.82, 500, top + 1.5 * rowH));
    }

    void Paste()
    {
        var lines = Math.Max(1, L.Length - 1);
        Box(60, 34, 340, 212, Stage, 14, new Pen(Ink.Line2, 1));
        for (var i = 0; i < lines; i++)
        {
            // the words arrive as if typed
            var s = Label(i);
            var typed = (int)Math.Round(s.Length * At(0.04 + 0.44 * i / lines, 0.04 + 0.44 * (i + 1) / lines));
            Say(s[..typed], 82, 66 + i * 40, 16, Ink.Paper, mono: true, maxW: 300);
        }
        // Booth reads down the page
        if (p is > 0.52 and < 0.76) Box(66, 44 + 190 * At(0.52, 0.76), 328, 3, Ink.Lilac, 1.5);
        var got = At(0.74, 0.88);
        Icon("IconArrowRight", 432, 140, 26, Ink.Brush(0xB9A8FF, At(0.52, 0.62)));
        using (c.PushOpacity(got))
        {
            Box(464, 96 + 10 * (1 - got), 206, 88, Ink.LilacDeep, 14, new Pen(Ink.Lilac, 1.5));
            Tick(567, 122, At(0.82, 0.92));
            Say(Label(L.Length - 1), 567, 156, 15, Ink.Paper, 0.5, maxW: 186);
        }
    }

    void Chat()
    {
        string ask = Label(0), answer = Label(1);
        var typed = ask[..(int)Math.Round(ask.Length * Math.Clamp((p - 0.04) / 0.34, 0, 1))];
        var sent = At(0.44, 0.54);
        // the box you type in
        Box(90, 206, 540, 46, Stage, 14, new Pen(sent > 0 ? Ink.Line2 : Ink.Lilac, 1.5));
        Box(586, 212, 34, 34, Ink.Raised, 10);
        Icon("IconArrowUp", 603, 229, 16, Ink.Paper);
        if (sent <= 0)
        {
            var end = Say(typed, 110, 229, 16, Ink.Paper);
            if (p * 20 % 1 < 0.6) Box(112 + end, 219, 2, 20, Ink.Lilac, 1);
        }
        else
        {
            var w = Ink.Text(ask, Ink.Body(FontWeight.Medium), 16, Ink.Paper).Width + 36;
            var y = Mix(196, 36, sent);
            Box(630 - w, y, w, 46, Ink.Raised, 16);
            Say(ask, 630 - w / 2, y + 23, 16, Ink.Paper, 0.5);
        }
        var back = At(0.72, 0.82);
        if (p is > 0.54 and < 0.74)
            for (var i = 0; i < 3; i++) c.DrawEllipse(Ink.Brush(0xB9A8FF, 0.35 + 0.65 * Math.Abs(Math.Sin(p * 40 - i))), null, new Point(110 + i * 18, 128), 5, 5);
        using (c.PushOpacity(back))
        {
            var w = Ink.Text(answer, Ink.Body(FontWeight.Medium), 16, Ink.Paper).Width + 62;
            Box(90, 104, w, 48, Ink.LilacDeep, 16);
            Icon("IconSparkle", 114, 128, 16, Ink.Lilac);
            Say(answer, 134, 128, 16, Ink.Paper);
        }
    }

    void Sliders()
    {
        var n = Math.Max(1, L.Length);
        double[] from = [0.5, 0.2, 0.05, 0.1], to = [0.78, 0.66, 0.36, 0.52];
        double Value(int i) => Mix(from[i % 4], to[i % 4], At(0.1 + 0.68 * i / n, 0.22 + 0.68 * i / n));
        // the voice answers the sliders: fuller, then more even
        double even = Value(Math.Min(1, n - 1)), all = Enumerable.Range(0, n).Average(Value);
        Wave(60, 76, 600, 88, Ink.Coral, shape: f => Mix(Loud(f) * 0.7, 0.62, even * 0.7) * (0.7 + 0.5 * all));
        var w = (600 - 28.0 * (n - 1)) / n;
        for (var i = 0; i < n; i++)
        {
            var x = 60 + i * (w + 28);
            var v = Value(i);
            var on = p > 0.1 + 0.68 * i / n - 0.02 && p < 0.24 + 0.68 * i / n;
            Say(L[i], x, 176, 17, on ? Ink.Lilac : Ink.Paper, 0, FontWeight.SemiBold, maxW: w);
            Box(x, 212, w, 5, Ink.Line2, 2.5);
            Box(x, 212, w * v, 5, Ink.Lilac, 2.5);
            c.DrawEllipse(Ink.Paper, null, new Point(x + w * v, 214.5), on ? 12 : 9, on ? 12 : 9);
        }
    }

    void Versions()
    {
        var n = Math.Max(1, L.Length);
        var w = Math.Min(130, 420.0 / n);
        var x0 = (W - n * w) / 2;
        // last one, back to the first, and forward again
        var now = p < 0.4 ? n - 1 : p < 0.74 ? 0 : n - 1;
        Box(x0 - 6, 34, n * w + 12, 52, Stage, 26, new Pen(Ink.Line2, 1));
        for (var i = 0; i < n; i++)
        {
            if (i == now) Box(x0 + i * w, 40, w, 40, Ink.Paper, 20);
            Say(L[i], x0 + (i + 0.5) * w, 60, 16, i == now ? Ground : Ink.Paper, 0.5, FontWeight.SemiBold, maxW: w - 16);
        }
        // each version sounds different; the spot in the song stays put
        var at = At(0, 1);
        IBrush[] inks = [Ink.Coral, Blue, Ink.Lilac];
        var ink = inks[(now + 3 - n % 3) % 3];
        double Shape(double f) => 0.25 + 0.75 * Loud(f * (1 + now * 0.35) + now * 0.17);
        Wave(60, 172, 600, 110, Ink.Line2, shape: Shape);
        Wave(60, 172, 600, 110, ink, 0, at, Shape);
        Box(60 + 600 * at, 108, 3, 128, Ink.Paper, 1.5);
        Pointer((0, 640, 250), (0.4, x0 + w * 0.62, 64), (0.74, x0 + (n - 0.38) * w, 64));
    }

    void Master()
    {
        var sweep = At(0.2, 0.86);
        Box(60, 60, 600, 2, Ink.Brush(0x7EE0A8, 0.5), 0);
        Box(60, 218, 600, 2, Ink.Brush(0x7EE0A8, 0.5), 0);
        Wave(60, 140, 600, 74, Ink.Haze, sweep, 1);
        Wave(60, 140, 600, 150, Ink.Lilac, 0, sweep, f => 0.72 + 0.28 * Loud(f));
        if (sweep is > 0 and < 1) Box(59 + 600 * sweep, 50, 3, 180, Ink.Paper, 1.5);
        using (c.PushOpacity(1 - At(0.55, 0.75))) Say(Label(0), 660, 34, 16, Ink.Haze, 1);
        using (c.PushOpacity(At(0.55, 0.75)))
        {
            Tick(71, 34, At(0.6, 0.75));
            Say(Label(1), 92, 34, 16, Ink.Paper, 0, FontWeight.SemiBold);
        }
    }

    void HandOff()
    {
        void Window(double x, string name, bool booth, double fill)
        {
            Box(x, 40, 250, 200, Stage, 14, new Pen(booth ? Ink.Lilac : Ink.Line2, 1.5));
            Say(name, x + 125, 64, 17, Ink.Paper, 0.5, FontWeight.SemiBold, maxW: 220);
            for (var i = 0; i < 4; i++)
            {
                Box(x + 18, 90 + i * 34, 214, 24, Ink.Raised, 6);
                var g = booth ? 1 : Math.Clamp(fill * 4 - i, 0, 1);
                Box(x + 18 + (i == 2 ? 50 : 0), 90 + i * 34, (i == 2 ? 164 : i == 3 ? 180 : 214) * g, 24, LaneInks[i], 6);
            }
        }
        Window(50, Label(0), true, 1);
        Window(420, Label(1), false, At(0.3, 0.9));
        // parts on their way across
        for (var i = 0; i < 4; i++)
        {
            var go = At(0.1 + i * 0.15, 0.36 + i * 0.15);
            if (go is > 0 and < 1) Box(Mix(240, 400, go), 90 + i * 34 - 26 * Math.Sin(go * Math.PI), 54, 24, LaneInks[i], 6);
        }
        Icon("IconArrowRight", 360, 214, 26, Ink.Haze);
    }

    void Map(bool loops)
    {
        var n = Math.Max(1, L.Length);
        var w = 620.0 / n;
        const double x0 = 50, y = 92, h = 74;
        var target = n / 2;   // the part that gets clicked, then looped
        var pos = p < 0.34 ? 0.1 * p / 0.34 * n : target + (loops ? (p - 0.34) / 0.66 * 2 % 1 : (p - 0.34) / 0.66 * 0.8);
        for (var i = 0; i < n; i++)
        {
            var on = (int)pos == i;
            Box(x0 + i * w, y, w - 6, h, on ? Ink.LilacDeep : Ink.Raised, 12, on ? new Pen(Ink.Lilac, 2) : null);
            Say(L[i], x0 + i * w + (w - 6) / 2, y + h / 2, 17, on ? Ink.Paper : Ink.Mist, 0.5, FontWeight.SemiBold, maxW: w - 20);
        }
        var loop = loops ? At(0.52, 0.62) : 0;
        if (loop > 0)
            using (c.PushOpacity(loop))
            {
                c.DrawRectangle(null, new Pen(Ink.Coral, 3, new DashStyle([3, 2], 0)), new RoundedRect(new Rect(x0 + target * w - 5, y - 6, w + 4, h + 12), 15));
                Icon("IconLoop", x0 + (target + 0.5) * w - 3, y + h + 32, 26, Ink.Coral);
            }
        Box(x0 + pos * w, y - 12, 4, h + 24, Ink.Paper, 2);
        if (p < 0.6) Pointer((0, 330, 250), (0.34, x0 + (target + 0.12) * w, y + h * 0.6));
    }

    void FileIn()
    {
        var drop = At(0.1, 0.36);
        var read = At(0.42, 0.88);
        Box(60, 76, 600, 164, Stage, 18, new Pen(drop < 1 ? Ink.Line2 : Ink.Lilac, 2, drop < 1 ? new DashStyle([4, 3], 0) : null));
        if (drop >= 1)
        {
            Wave(90, 144, 540, 84, Ink.Line2);
            Wave(90, 144, 540, 84, Ink.Coral, 0, read);
            if (read is > 0 and < 1) Box(90 + 540 * read, 96, 3, 96, Ink.Lilac, 1.5);
        }
        // the file itself: falls in, then sits as the caption
        var settle = At(0.36, 0.46);
        double y = Mix(Mix(-50, 130, drop), 28, settle), w = Math.Max(150, Ink.Text(Label(0), Ink.Body(FontWeight.Medium), 16, Ink.Paper).Width + 70);
        Box(360 - w / 2, y, w, 42, Ink.Raised, 12, new Pen(Ink.Line2, 1));
        Icon("IconWave", 360 - w / 2 + 26, y + 21, 20, Ink.Coral);
        Say(Label(0), 360 - w / 2 + 48, y + 21, 16, Ink.Paper);
        var done = At(0.86, 0.95);
        using (c.PushOpacity(done))
        {
            var lw = Ink.Text(Label(1), Ink.Body(FontWeight.SemiBold), 16, Ink.Paper).Width;
            Tick(360 - lw / 2 - 8, 215, done);
            Say(Label(1), 360 - lw / 2 + 12, 215, 16, Ink.Paper, 0, FontWeight.SemiBold);
        }
    }

    void Mic()
    {
        c.DrawEllipse(Stage, new Pen(Ink.Coral, 2), new Point(130, 140), 52 + 5 * Math.Abs(Math.Sin(p * 26)) * (p < 1 ? 1 : 0), 52 + 5 * Math.Abs(Math.Sin(p * 26)) * (p < 1 ? 1 : 0));
        Icon("IconMic", 130, 140, 52, Ink.Coral);
        var good = At(0.5, 0.66);
        var level = Mix(0.26, 0.66, good) + (p < 1 ? 0.05 * Math.Sin(p * 47) : 0);
        const double x = 220, w = 440;
        Box(x, 118, w, 44, Stage, 10);
        Box(x + w * 0.5, 110, w * 0.32, 60, Ink.Brush(0x7EE0A8, 0.14), 10, new Pen(Ink.Brush(0x7EE0A8, 0.6), 1.5));
        Box(x, 118, w * level, 44, good > 0.5 ? Mint : Ink.Haze, 10);
        using (c.PushOpacity(1 - good)) Say(Label(0), x, 196, 18, Ink.Haze);
        using (c.PushOpacity(good)) { Tick(x + 11, 196, good); Say(Label(1), x + 32, 196, 18, Mint, 0, FontWeight.SemiBold); }
    }

    void Range()
    {
        // two octaves of keys, the singer's range on them, and the tune moving to fit inside it
        const double x0 = 60, kw = 40;
        var grow = At(0.04, 0.3);
        double lo = 4, hi = Mix(4, 11, grow);
        for (var i = 0; i < 15; i++)
        {
            var inside = i >= lo && i < hi;
            Box(x0 + i * kw, 150, kw - 3, 84, inside ? Ink.Lilac : Ink.Mist, 5);
        }
        for (var i = 0; i < 14; i++) if (i % 7 is not (2 or 6)) Box(x0 + i * kw + 27, 150, 23, 50, Ground, 4);
        Box(x0 + lo * kw, 246, (hi - lo) * kw - 3, 5, Ink.Lilac, 2.5);
        var move = At(0.56, 0.82);
        var shift = Mix(4, 0, move) * kw;
        using (c.PushOpacity(At(0.3, 0.42)))
        {
            double[] tune = [4.2, 6, 7, 9, 10, 8, 7, 5.2];
            for (var i = 0; i < tune.Length; i++)
            {
                var x = x0 + tune[i] * kw + shift;
                var fits = x < x0 + 11 * kw;
                Box(x - 4, 60 + i * 9, 30, 9, fits ? (move >= 1 ? Mint : Ink.Paper) : Ink.Coral, 4.5);
            }
        }
        Say(Label(0), x0, 30, 16, Ink.Mist);
        using (c.PushOpacity(At(0.84, 0.94))) { Tick(x0 + 500, 30, At(0.84, 0.94)); Say("Fits", x0 + 520, 30, 16, Mint, 0, FontWeight.SemiBold); }
        Say(Label(1), x0 + 600, 266, 15, Ink.Lilac, 1);
    }

    void Words()
    {
        Say(Label(0).ToUpperInvariant(), 360, 48, 14, Ink.Lilac, 0.5, FontWeight.SemiBold);
        var n = Math.Max(1, L.Length - 1);
        for (var i = 0; i < n; i++)
        {
            var words = Label(i + 1).Split(' ');
            var from = 0.06 + 0.86 * i / n;
            var y = 110 + i * 66 - 8 * At(from + 0.7 / n, from + 0.95 / n) * (n - 1);
            var full = Ink.Text(Label(i + 1), Ink.Body(FontWeight.SemiBold), 30, Ink.Paper).Width;
            var size = 30 * Math.Min(1, 620 / full);
            var space = size * 0.28;
            var ws = words.Select(s => Ink.Text(s, Ink.Body(FontWeight.SemiBold), size, Ink.Paper).Width).ToArray();
            var x = 360 - (ws.Sum() + space * (words.Length - 1)) / 2;
            for (var k = 0; k < words.Length; k++)
            {
                var lit = p >= from + 0.8 / n * k / words.Length;
                Say(words[k], x, y, size, lit ? Ink.Paper : Ink.Line2, 0, FontWeight.SemiBold);
                x += ws[k] + space;
            }
        }
        // the beat underneath
        for (var i = 0; i < 8; i++)
        {
            var on = p < 1 && (int)(p * 16) % 8 == i;
            c.DrawEllipse(on ? Ink.Coral : Ink.Line2, null, new Point(276 + i * 24, 246), on ? 6 : 4, on ? 6 : 4);
        }
    }

    void Voices()
    {
        IBrush[] inks = [Ink.Coral, Ink.Lilac, Blue];
        double[] shift = [0, -52, 52];
        for (var i = 0; i < Math.Min(3, L.Length); i++)
        {
            var show = i == 0 ? 1 : At(0.3 + i * 0.12, 0.44 + i * 0.12);
            if (show <= 0) continue;
            using (c.PushOpacity(show))
            {
                SungLine(170, 96, 490, 88, i == 0 ? At(0, 0.3) : 1, inks[i], shift[i] * show);
                Say(L[i], 60, 140 + shift[i] * show * 1.3, 18, inks[i], 0, FontWeight.SemiBold);
            }
        }
    }

    void Takes()
    {
        var n = Math.Max(1, L.Length);
        var rowH = 62.0;
        var top = (H - n * rowH) / 2;
        for (var i = 0; i < n; i++)
        {
            var show = At(0.04 + 0.2 * i, 0.16 + 0.2 * i);
            if (show <= 0) continue;
            var y = top + i * rowH;
            var chosen = i == n - 1 && p > 0.82;
            using (c.PushOpacity(show))
            {
                Box(110, y + 4, 500, rowH - 10, chosen ? Ink.LilacDeep : Stage, 12, new Pen(chosen ? Ink.Lilac : Ink.Line2, chosen ? 2 : 1));
                Box(120, y + 10, 40, rowH - 22, Ink.Raised, 9);
                Say($"{i + 1}", 140, y + rowH / 2 - 1, 16, Ink.Paper, 0.5, FontWeight.SemiBold);
                Wave(178, y + rowH / 2 - 1, 240, 32, Ink.Coral, 0, At(0.08 + 0.2 * i, 0.24 + 0.2 * i), f => Loud(f + i * 0.13));
                using (c.PushOpacity(At(0.2 + 0.2 * i, 0.28 + 0.2 * i))) Say(L[i], 566, y + rowH / 2 - 1, 15, i == n - 1 ? Mint : Ink.Haze, 1);
                if (i == n - 1) Tick(590, y + rowH / 2 - 1, At(0.82, 0.92));
            }
        }
        if (p > 0.62) Pointer((0.62, 660, 262), (0.82, 470, top + (n - 0.4) * rowH));
    }
}
