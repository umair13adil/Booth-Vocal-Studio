using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Booth.Core.Model;
using Booth.Core.Music;

namespace Booth.App;

/// The booth screen's words: the line to sing is big and lights up word by word, the next ones wait below, sung ones fade
/// above. Everything is drawn from one clock, the sound as it is heard, so words, beat dots and count-in agree.
public sealed class BoothLyrics : Control
{
    public static readonly StyledProperty<SheetTimeline?> TimelineProperty = AvaloniaProperty.Register<BoothLyrics, SheetTimeline?>(nameof(Timeline));
    public static readonly StyledProperty<double> TextSizeProperty = AvaloniaProperty.Register<BoothLyrics, double>(nameof(TextSize), 1);
    public static readonly StyledProperty<bool> MovingProperty = AvaloniaProperty.Register<BoothLyrics, bool>(nameof(Moving));
    public static readonly StyledProperty<int> TapLineProperty = AvaloniaProperty.Register<BoothLyrics, int>(nameof(TapLine), -1);
    public static readonly StyledProperty<Take?> TakeProperty = AvaloniaProperty.Register<BoothLyrics, Take?>(nameof(Take));
    public static readonly StyledProperty<double> SecondsProperty = AvaloniaProperty.Register<BoothLyrics, double>(nameof(Seconds));
    static BoothLyrics() => AffectsRender<BoothLyrics>(TimelineProperty, TextSizeProperty, MovingProperty, TapLineProperty, TakeProperty, SecondsProperty);
    public SheetTimeline? Timeline { get => GetValue(TimelineProperty); set => SetValue(TimelineProperty, value); }
    public double TextSize { get => GetValue(TextSizeProperty); set => SetValue(TextSizeProperty, value); }
    /// The music runs: draw every frame.
    public bool Moving { get => GetValue(MovingProperty); set => SetValue(MovingProperty, value); }
    /// While tapping, the line that waits for its tap; else -1.
    public int TapLine { get => GetValue(TapLineProperty); set => SetValue(TapLineProperty, value); }
    /// The take whose lines can be marked; null hides the boxes.
    public Take? Take { get => GetValue(TakeProperty); set => SetValue(TakeProperty, value); }
    /// Only to draw again when the playhead is moved by hand.
    public double Seconds { get => GetValue(SecondsProperty); set => SetValue(SecondsProperty, value); }

    /// The time to draw, asked once per frame.
    public Func<double>? Clock { get; set; }
    public event Action<int>? LineClicked;
    public event Action<int>? MarkClicked;

    static readonly IBrush Ground = Ink.Brush(0x0C0B0E), Unsung = Ink.Brush(0x6F6878), Mint = Ink.Brush(0x7EE0A8), Dark = Ink.Brush(0x141216);
    static readonly FontFamily Display = new("avares://Booth/Assets/Fonts#Bricolage Grotesque");
    const double HeaderHeight = 104, Side = 64, MarkWidth = 96;

    sealed record Piece(FormattedText Lit, FormattedText Off, Rect Box, TimedWord? Word, bool RightToLeft, bool IsHold = false);
    sealed record Block(List<Piece> Pieces, FormattedText? Cue, double Height, double WordsHeight);
    sealed record Item(int Line, FormattedText? Title, Block? Small, Block? Big);

    List<Item> items = [];
    (SheetTimeline?, double, double) laidOut;
    double scroll = double.NaN;
    TimeSpan lastFrame;
    bool waiting, settling;
    readonly List<(Rect Box, int Line, bool Mark)> hits = [];

    // ---------- layout ----------

    static Typeface Face(Tone t) => new(Display, t == Tone.Soft ? FontStyle.Italic : FontStyle.Normal, FontWeight.SemiBold);

    static bool IsRightToLeft(string s) => s.FirstOrDefault(char.IsLetter) is >= '\u0590' and <= '\u08FF';

    static Block Lay(TimedLine line, double size, double width)
    {
        var pieces = new List<Piece>();
        var rtl = IsRightToLeft(line.Line.Plain);
        double x = 0, y = 0, high = size * 1.22, space = size * 0.26;
        void Put(string text, IBrush lit, IBrush off, Tone tone, TimedWord? word, bool keepWithLast = false)
        {
            var a = Ink.Text(text, Face(tone), size, lit);
            var w = a.WidthIncludingTrailingWhitespace;
            if (x > 0 && x + w > width && !keepWithLast) { x = 0; y += high; }
            pieces.Add(new Piece(a, ReferenceEquals(lit, off) ? a : Ink.Text(text, Face(tone), size, off), new Rect(rtl ? width - x - w : x, y, w, high), word, rtl));
            x += w + space;
        }
        foreach (var t in line.Words)
        {
            var w = t.Word;
            var text = w.Tone == Tone.Loud ? w.Text.ToUpper(CultureInfo.InvariantCulture) : w.Text;
            Put(text, Ink.Paper, Unsung, w.Tone, t);
            if (w.Hold)
            {
                var bar = size * 1.7;
                if (x + bar > width) { x = 0; y += high; }
                pieces.Add(new Piece(pieces[^1].Lit, pieces[^1].Off, new Rect(rtl ? width - x - bar : x, y, bar, high), t, rtl, IsHold: true));
                x += bar + space;
            }
            if (w.Breath != Breath.None) Put(w.Breath == Breath.Quick ? "/" : "//", Mint, Mint, Tone.Normal, null, keepWithLast: true);
        }
        FormattedText? cue = null;
        if (line.Line.Cue is { } c)
        {
            cue = Ink.Text(c, Ink.Body(FontWeight.Medium), Math.Max(15, size * 0.36), Ink.Mist);
            cue.MaxTextWidth = width;
        }
        var words = y + high;
        return new Block(pieces, cue, words + (cue is null ? 0 : cue.Height + 6), words);
    }

    /// The line being sung, big. A little smaller when that keeps it on one row.
    static Block Biggest(TimedLine l, double k, double width)
    {
        var big = Lay(l, 60 * k, width);
        var fit = big.WordsHeight > 60 * k * 1.3 ? Lay(l, 50 * k, width) : big;
        return fit.WordsHeight <= 50 * k * 1.3 ? fit : big;
    }

    void LayOut(SheetTimeline t, double width)
    {
        if (laidOut == (t, width, TextSize)) return;
        laidOut = (t, width, TextSize);
        items = [];
        var k = TextSize * Math.Clamp(Bounds.Width / 1440, 0.7, 1.5);
        for (var p = 0; p < t.Parts.Count; p++)
        {
            var part = t.Parts[p];
            var note = part.Section is { } s && s.Notes.Count > 0 ? "  ·  " + string.Join("  ·  ", s.Notes) : "";
            var title = Ink.Text($"{part.Name}{(part.Cue.Length > 0 ? $"  ·  {part.Cue}" : "")}{note}", Ink.Body(FontWeight.Medium), 17, Ink.Haze);
            title.MaxTextWidth = Math.Max(100, width);
            title.SetForegroundBrush(Ink.Mist, 0, part.Name.Length);
            title.SetFontWeight(FontWeight.SemiBold, 0, part.Name.Length);
            items.Add(new Item(-1 - p, title, null, null));
            foreach (var l in t.Lines.Where(l => l.Part == p)) items.Add(new Item(l.Index, null, Lay(l, 36 * k, width), Biggest(l, k, width)));
        }
        scroll = double.NaN;
    }

    // ---------- drawing ----------

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == MovingProperty || change.Property == IsVisibleProperty) InvalidateVisual();
    }

    void AskForFrame()
    {
        if (waiting || !IsEffectivelyVisible || TopLevel.GetTopLevel(this) is not { } top) return;
        waiting = true;
        top.RequestAnimationFrame(_ => { waiting = false; InvalidateVisual(); });
    }

    public override void Render(DrawingContext ctx)
    {
        var bounds = new Rect(Bounds.Size);
        ctx.FillRectangle(Ground, bounds);
        hits.Clear();
        if (Timeline is not { Lines.Count: > 0 } t || bounds.Width < 200) return;
        var width = Math.Min(bounds.Width - Side * 2, 1500) - MarkWidth - 32;
        var left = Math.Max(Side, (bounds.Width - 1500) / 2);
        LayOut(t, width);

        var now = Clock?.Invoke() ?? Seconds;
        var current = TapLine >= 0 ? Math.Min(TapLine, t.Lines.Count - 1) : t.LineAt(now);

        // Where every item is, with the current line big.
        double y = 0, target = 0;
        var tops = new double[items.Count];
        for (var i = 0; i < items.Count; i++)
        {
            var it = items[i];
            if (it.Title is { } title) { y += 26; tops[i] = y; y += title.Height + 8; continue; }
            var big = it.Line == current;
            tops[i] = y;
            var h = (big ? it.Big! : it.Small!).Height;
            if (big) target = y + h / 2;
            y += h + (big ? 26 : 18);
        }
        var room = bounds.Height - HeaderHeight;
        var goal = HeaderHeight + room * 0.42 - target;
        Glide(goal);

        using (ctx.PushClip(new Rect(0, HeaderHeight, bounds.Width, room)))
        {
            for (var i = 0; i < items.Count; i++)
            {
                var top = tops[i] + scroll;
                var it = items[i];
                var block = it.Line == current ? it.Big : it.Small;
                var height = it.Title?.Height ?? block!.Height;
                if (top + height < HeaderHeight || top > bounds.Height) continue;
                // Fade into the dark at both ends.
                var edge = Math.Min((top + height - HeaderHeight) / 90, (bounds.Height - top) / 120);
                var strength = Math.Clamp(edge, 0, 1) * (it.Title is not null ? 0.9 : it.Line == current ? 1 : it.Line < current ? 0.4 : 0.72);
                using (ctx.PushOpacity(strength))
                {
                    if (it.Title is { } title) { ctx.DrawText(title, new Point(left, top)); continue; }
                    DrawLine(ctx, block!, left, top, it.Line == current && TapLine < 0 ? now : double.NaN);
                }
                var box = new Rect(left, top, width, height);
                if (!Moving)
                    using (ctx.PushOpacity(Math.Clamp(edge, 0, 1)))
                        DrawMark(ctx, new Rect(left + width + 32, top + (block!.WordsHeight - 40) / 2, MarkWidth, 40), it.Line);
                hits.Add((box, it.Line, false));
            }
        }
        DrawHeader(ctx, t, now, left, bounds.Width);
        if (TapLine < 0 && t.CountIn(now) is { } count) DrawCount(ctx, count, bounds.Width - left);
        if (Moving || settling) AskForFrame(); else lastFrame = default;
    }

    /// Glides to where the current line belongs, in about a third of a second whatever the frame rate.
    void Glide(double goal)
    {
        var clock = TimeSpan.FromMilliseconds(Environment.TickCount64);
        var dt = lastFrame == default ? 0.016 : Math.Clamp((clock - lastFrame).TotalSeconds, 0, 0.1);
        lastFrame = clock;
        scroll = double.IsNaN(scroll) || Math.Abs(goal - scroll) > Bounds.Height * 1.5 ? goal : scroll + (goal - scroll) * (1 - Math.Exp(-dt * 9));
        settling = Math.Abs(goal - scroll) > 0.4;
        if (!settling) scroll = goal;
    }

    static void DrawLine(DrawingContext ctx, Block b, double left, double top, double now)
    {
        foreach (var p in b.Pieces)
        {
            var at = new Point(left + p.Box.X, top + p.Box.Y);
            // Lines that aren't being sung are drawn whole; their strength comes from the fade.
            var share = double.IsNaN(now) || p.Word is not { } w ? 1
                : p.IsHold ? Share(now, w.End, w.HoldEnd) : Share(now, w.Start, w.End);
            if (p.IsHold)
            {
                var bar = new Rect(at.X, at.Y + p.Box.Height * 0.54, p.Box.Width, Math.Max(4, p.Box.Height * 0.11));
                ctx.DrawRectangle(Unsung, null, new RoundedRect(bar, bar.Height / 2));
                if (share > 0) ctx.DrawRectangle(Ink.Paper, null, new RoundedRect(Part(bar, share, p.RightToLeft), bar.Height / 2));
                continue;
            }
            if (share < 1) ctx.DrawText(p.Off, at);
            if (share <= 0) continue;
            if (share >= 1) { ctx.DrawText(p.Lit, at); continue; }
            using (ctx.PushClip(Part(new Rect(at.X, at.Y - 4, p.Box.Width, p.Box.Height + 8), share, p.RightToLeft))) ctx.DrawText(p.Lit, at);
        }
        if (b.Cue is { } cue) ctx.DrawText(cue, new Point(left, top + b.WordsHeight + 4));
    }
    static double Share(double now, double from, double to) => to <= from ? (now >= from ? 1 : 0) : Math.Clamp((now - from) / (to - from), 0, 1);
    static Rect Part(Rect r, double share, bool fromRight) => new(fromRight ? r.Right - r.Width * share : r.X, r.Y, r.Width * share, r.Height);

    void DrawMark(DrawingContext ctx, Rect box, int line)
    {
        if (Take is not { } take) return;
        var mark = TakeLog.MarkOf(take, line);
        var label = Ink.Text(mark switch { LineMark.Good => "Good", LineMark.Redo => "Redo", _ => $"Take {take.Number}" }, Ink.Body(FontWeight.SemiBold), 14,
            mark switch { LineMark.Good => Dark, LineMark.Redo => Ink.Coral, _ => Ink.Haze });
        ctx.DrawRectangle(mark == LineMark.Good ? Mint : null, new Pen(mark switch { LineMark.Good => Mint, LineMark.Redo => Ink.Coral, _ => Ink.Line2 }, 1.5), new RoundedRect(box, 10));
        ctx.DrawText(label, new Point(box.X + (box.Width - label.Width) / 2, box.Y + (box.Height - label.Height) / 2));
        hits.Add((box, line, true));
    }

    /// The part, how to sing it, the beat, and the parts of the song as a bar that fills.
    void DrawHeader(DrawingContext ctx, SheetTimeline t, double now, double left, double width)
    {
        var part = t.PartAt(now);
        var right = width - left;
        var clock = Ink.Text((t.Beat is { } b0 ? $"bar {(int)(now / b0 / 4) + 1}.{(int)(now / b0) % 4 + 1}   " : "") + BoothColors.Time(Math.Max(0, now)), Ink.Mono, 18, Ink.Haze);
        ctx.DrawText(clock, new Point(right - clock.Width, 30));
        var free = right - clock.Width - 28;
        if (t.Beat is { } beat)
        {
            var on = (int)(now / beat) % 4;
            for (var i = 0; i < 4; i++) ctx.DrawEllipse(i == on ? Ink.Paper : Ink.Line2, null, new Point(free - (3 - i) * 24 - 8, 41), 8, 8);
            free -= 120;
        }
        if (part is not null)
        {
            var name = Ink.Text(part.Name, new Typeface(Display, FontStyle.Normal, FontWeight.Bold), 30, Ink.Paper);
            ctx.DrawText(name, new Point(left, 22));
            var cue = Ink.Text(part.Cue, Ink.Body(), 19, Ink.Mist);
            cue.MaxTextWidth = Math.Max(40, free - left - name.Width - 20);
            cue.MaxLineCount = 1;
            cue.Trimming = TextTrimming.CharacterEllipsis;
            ctx.DrawText(cue, new Point(left + name.Width + 20, 31));
        }
        var all = Math.Max(t.Seconds, 1);
        foreach (var p in t.Parts)
        {
            var x = left + (right - left) * p.Start / all;
            var w = Math.Max(2, (right - left) * (p.End - p.Start) / all - 5);
            var bar = new Rect(x, 76, w, 7);
            ctx.DrawRectangle(Ink.Line2, null, new RoundedRect(bar, 3.5));
            var share = Share(now, p.Start, p.End);
            if (share > 0) ctx.DrawRectangle(Ink.Mist, null, new RoundedRect(Part(bar, share, false), 3.5));
        }
    }

    static void DrawCount(DrawingContext ctx, (int Bar, int Bars, int Beat) c, double right)
    {
        var number = Ink.Text($"{c.Beat}", new Typeface(Display, FontStyle.Normal, FontWeight.Bold), 150, Ink.Paper);
        var label = Ink.Text(c.Bars == 1 ? "Next line in" : c.Bar == c.Bars ? "Sing on the next 1" : $"Count-in, bar {c.Bar} of {c.Bars}", Ink.Body(FontWeight.Medium), 18, Ink.Mist);
        var w = Math.Max(number.Width, label.Width) + 56;
        var box = new Rect(right - w, HeaderHeight + 14, w, number.Height + 46);
        ctx.DrawRectangle(Dark, new Pen(Ink.Line2, 1), new RoundedRect(box, 22));
        ctx.DrawText(number, new Point(box.Center.X - number.Width / 2, box.Y + 2));
        ctx.DrawText(label, new Point(box.Center.X - label.Width / 2, box.Bottom - 36));
    }

    // ---------- clicks ----------

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var at = e.GetPosition(this);
        if (Moving || at.Y < HeaderHeight) return;
        var i = hits.FindIndex(h => h.Mark && h.Box.Contains(at));
        if (i < 0) i = hits.FindIndex(h => h.Box.Contains(at));
        if (i < 0) return;
        var (_, line, mark) = hits[i];
        if (mark) MarkClicked?.Invoke(line); else LineClicked?.Invoke(line);
        InvalidateVisual();
        e.Handled = true;
    }
}
