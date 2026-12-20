using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Booth.Core.Audio;
using Booth.Core.Music;

namespace Booth.App;

static class Ink
{
    public static readonly IBrush Paper = Brush(0xF4F1EC), Raised = Brush(0x25212A), LilacDeep = Brush(0x2A2436), Lilac = Brush(0xB9A8FF),
        Haze = Brush(0x9A93A3), Mist = Brush(0xC9C3D1), Coral = Brush(0xFF6A3D), Line2 = Brush(0x3A3440);
    public static IBrush Brush(uint rgb, double opacity = 1) =>
        new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb), opacity);
    public static Typeface Body(FontWeight w = FontWeight.Normal) => new(new FontFamily("fonts:Inter#Inter"), FontStyle.Normal, w);
    public static readonly Typeface Mono = new(new FontFamily("avares://Booth/Assets/Fonts#JetBrains Mono"));
    public static FormattedText Text(string s, Typeface t, double size, IBrush b) =>
        new(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, t, size, b);
}

/// Recent sung pitches (MIDI note numbers, NaN = unvoiced), newest last. Shared by the monitor and the lane.
public sealed class PitchBuffer
{
    public const int Capacity = 120;
    readonly List<double> items = [];
    public event Action? Changed;
    public int Voiced { get; private set; }
    public int InKey { get; private set; }
    public MusicalKey Key { get; set; } = new(9, true);

    public IReadOnlyList<double> Items { get { lock (items) return items.ToArray(); } }

    public void Push(double midi)
    {
        lock (items)
        {
            items.Add(midi);
            if (items.Count > Capacity) items.RemoveRange(0, items.Count - Capacity);
            if (!double.IsNaN(midi)) { Voiced++; if (PitchDetector.IsInKey(midi, Key)) InKey++; }
        }
        Changed?.Invoke();
    }

    public void Clear()
    {
        lock (items) { items.Clear(); Voiced = 0; InKey = 0; }
        Changed?.Invoke();
    }

    /// % of sung frames in key, once there is enough singing to say.
    public int? Score => Voiced > 20 ? (int)Math.Round(100.0 * InKey / Voiced) : null;
}

/// Live pitch lane: coral bars are the sung pitch, lilac lines the notes of the key (RecordView.swift PitchLane).
public sealed class PitchLane : Control
{
    public static readonly StyledProperty<PitchBuffer?> BufferProperty = AvaloniaProperty.Register<PitchLane, PitchBuffer?>(nameof(Buffer));
    public PitchBuffer? Buffer { get => GetValue(BufferProperty); set => SetValue(BufferProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BufferProperty)
        {
            if (change.OldValue is PitchBuffer o) o.Changed -= Redraw;
            if (change.NewValue is PitchBuffer n) n.Changed += Redraw;
            InvalidateVisual();
        }
    }

    void Redraw() => Avalonia.Threading.Dispatcher.UIThread.Post(InvalidateVisual);

    public override void Render(DrawingContext ctx)
    {
        var b = Buffer;
        var key = b?.Key ?? new MusicalKey(9, true);
        double lo = 45, hi = 81, w = Bounds.Width, h = Bounds.Height;
        int[] scale = key.Minor ? [0, 2, 3, 5, 7, 8, 10] : [0, 2, 4, 5, 7, 9, 11];
        for (var n = (int)lo; n <= (int)hi; n++)
        {
            var pc = ((n - key.Root) % 12 + 12) % 12;
            if (!scale.Contains(pc)) continue;
            var y = Math.Round(h * (1 - (n - lo) / (hi - lo))) + 0.5;
            ctx.DrawLine(new Pen(Ink.Brush(0xB9A8FF, pc == 0 ? 0.35 : 0.12), 1), new Point(0, y), new Point(w, y));
        }
        if (b is null) return;
        var items = b.Items;
        var cw = w / PitchBuffer.Capacity;
        for (var i = 0; i < items.Count; i++)
        {
            var m = items[i];
            if (double.IsNaN(m) || m <= lo || m >= hi) continue;
            var y = h * (1 - (m - lo) / (hi - lo));
            var x = (PitchBuffer.Capacity - items.Count + i) * cw;
            ctx.DrawRectangle(Ink.Coral, null, new RoundedRect(new Rect(x, y - 3, Math.Max(2, cw - 1.5), 6), 3));
        }
    }
}

/// Song sections as labelled blocks with a playhead (RecordView.swift sectionStrip).
public sealed class SectionStrip : Control
{
    public static readonly StyledProperty<IReadOnlyList<Section>?> SectionsProperty = AvaloniaProperty.Register<SectionStrip, IReadOnlyList<Section>?>(nameof(Sections));
    public static readonly StyledProperty<double> FractionProperty = AvaloniaProperty.Register<SectionStrip, double>(nameof(Fraction));
    public static readonly StyledProperty<bool> RecordingProperty = AvaloniaProperty.Register<SectionStrip, bool>(nameof(Recording));
    static SectionStrip() => AffectsRender<SectionStrip>(SectionsProperty, FractionProperty, RecordingProperty);
    public IReadOnlyList<Section>? Sections { get => GetValue(SectionsProperty); set => SetValue(SectionsProperty, value); }
    public double Fraction { get => GetValue(FractionProperty); set => SetValue(FractionProperty, value); }
    public bool Recording { get => GetValue(RecordingProperty); set => SetValue(RecordingProperty, value); }

    public override void Render(DrawingContext ctx)
    {
        var secs = Sections ?? [];
        var total = Math.Max(1, secs.Sum(s => s.Bars));
        double x = 0, w = Bounds.Width;
        foreach (var s in secs)
        {
            var sw = Math.Max(0, w * s.Bars / total - 3);
            ctx.DrawRectangle(s.Kind == SectionKind.Chorus ? Ink.LilacDeep : Ink.Raised, null, new RoundedRect(new Rect(x, 4, sw, 26), 6));
            var t = Ink.Text(s.Name, Ink.Body(FontWeight.Medium), 11, Ink.Mist);
            t.MaxTextWidth = Math.Max(1, sw - 4);
            t.MaxLineCount = 1;
            t.Trimming = TextTrimming.CharacterEllipsis;
            ctx.DrawText(t, new Point(x + Math.Max(2, (sw - t.Width) / 2), 4 + (26 - t.Height) / 2));
            x += sw + 3;
        }
        var px = w * Math.Clamp(Fraction, 0, 1);
        ctx.DrawRectangle(Recording ? Ink.Coral : Ink.Paper, null, new Rect(px, 0, 2, 34));
    }
}

/// The player's song map: every part of the song as a labelled block, what's played so far, the looped part,
/// and the playhead. Click or drag anywhere to move the playhead there.
public sealed class SongMap : Control
{
    public static readonly StyledProperty<IReadOnlyList<Section>?> SectionsProperty = AvaloniaProperty.Register<SongMap, IReadOnlyList<Section>?>(nameof(Sections));
    public static readonly StyledProperty<double> BarSecondsProperty = AvaloniaProperty.Register<SongMap, double>(nameof(BarSeconds), 2);
    public static readonly StyledProperty<double> LengthProperty = AvaloniaProperty.Register<SongMap, double>(nameof(Length), 60);
    public static readonly StyledProperty<double> FractionProperty = AvaloniaProperty.Register<SongMap, double>(nameof(Fraction));
    public static readonly StyledProperty<Section?> LoopProperty = AvaloniaProperty.Register<SongMap, Section?>(nameof(Loop));
    public static readonly StyledProperty<Section?> CurrentProperty = AvaloniaProperty.Register<SongMap, Section?>(nameof(Current));
    public static readonly StyledProperty<System.Windows.Input.ICommand?> SeekCommandProperty =
        AvaloniaProperty.Register<SongMap, System.Windows.Input.ICommand?>(nameof(SeekCommand));
    static SongMap() => AffectsRender<SongMap>(SectionsProperty, BarSecondsProperty, LengthProperty, FractionProperty, LoopProperty, CurrentProperty);
    public IReadOnlyList<Section>? Sections { get => GetValue(SectionsProperty); set => SetValue(SectionsProperty, value); }
    public double BarSeconds { get => GetValue(BarSecondsProperty); set => SetValue(BarSecondsProperty, value); }
    public double Length { get => GetValue(LengthProperty); set => SetValue(LengthProperty, value); }
    public double Fraction { get => GetValue(FractionProperty); set => SetValue(FractionProperty, value); }
    public Section? Loop { get => GetValue(LoopProperty); set => SetValue(LoopProperty, value); }
    public Section? Current { get => GetValue(CurrentProperty); set => SetValue(CurrentProperty, value); }
    public System.Windows.Input.ICommand? SeekCommand { get => GetValue(SeekCommandProperty); set => SetValue(SeekCommandProperty, value); }

    double? hover;
    bool dragging;

    public SongMap()
    {
        Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand);
        ClipToBounds = false;
    }

    double At(Point p) => Math.Clamp(p.X / Math.Max(1, Bounds.Width), 0, 1);

    void Seek(double f)
    {
        if (SeekCommand?.CanExecute(f) == true) SeekCommand.Execute(f);
    }

    protected override void OnPointerPressed(Avalonia.Input.PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        dragging = true;
        e.Pointer.Capture(this);
        Seek(At(e.GetPosition(this)));
    }

    protected override void OnPointerMoved(Avalonia.Input.PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        hover = At(e.GetPosition(this));
        if (dragging) Seek(hover.Value);
        InvalidateVisual();
    }

    protected override void OnPointerReleased(Avalonia.Input.PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        dragging = false;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerExited(Avalonia.Input.PointerEventArgs e)
    {
        base.OnPointerExited(e);
        hover = null;
        InvalidateVisual();
    }

    public override void Render(DrawingContext ctx)
    {
        double w = Bounds.Width, h = Bounds.Height, top = 0, blockH = h - 14;
        var len = Math.Max(1, Length);
        var secs = Sections ?? [];
        var playX = w * Math.Clamp(Fraction, 0, 1);
        ctx.DrawRectangle(Ink.Brush(0x1E1B22), null, new RoundedRect(new Rect(0, top, w, blockH), 8));
        foreach (var s in secs)
        {
            var x0 = w * Math.Clamp((s.StartBar - 1) * BarSeconds / len, 0, 1);
            var x1 = w * Math.Clamp((s.EndBar - 1) * BarSeconds / len, 0, 1);
            var sw = Math.Max(0, x1 - x0 - 2);
            if (sw <= 0) continue;
            var big = s.Kind == SectionKind.Chorus;
            var now = Current is { } c && c.StartBar == s.StartBar;
            var rect = new RoundedRect(new Rect(x0, top, sw, blockH), 7);
            ctx.DrawRectangle(big ? Ink.LilacDeep : Ink.Raised, now ? new Pen(Ink.Lilac, 1.5) : null, rect);
            // what's been played of this part
            if (playX > x0)
                using (ctx.PushClip(rect))
                    ctx.DrawRectangle(Ink.Brush(0xB9A8FF, big ? 0.28 : 0.16), null, new Rect(x0, top, Math.Min(sw, playX - x0), blockH));
            var t = Ink.Text(s.Name, Ink.Body(now ? FontWeight.SemiBold : FontWeight.Medium), 12, now ? Ink.Paper : Ink.Mist);
            t.MaxTextWidth = Math.Max(1, sw - 8);
            t.MaxLineCount = 1;
            t.Trimming = TextTrimming.CharacterEllipsis;
            if (sw > 18) ctx.DrawText(t, new Point(x0 + 7, top + (blockH - t.Height) / 2));
        }
        if (Loop is { } l)
        {
            var x0 = w * Math.Clamp((l.StartBar - 1) * BarSeconds / len, 0, 1);
            var x1 = w * Math.Clamp((l.EndBar - 1) * BarSeconds / len, 0, 1);
            ctx.DrawRectangle(null, new Pen(Ink.Coral, 2, new DashStyle([3, 2], 0)), new RoundedRect(new Rect(x0, top - 1, Math.Max(2, x1 - x0 - 2), blockH + 2), 8));
        }
        // time ticks under the map every 30 s
        for (var tsec = 30; tsec < len; tsec += 30)
        {
            var x = w * tsec / len;
            ctx.DrawRectangle(Ink.Line2, null, new Rect(x, blockH + 3, 1, 4));
        }
        if (hover is { } hv)
        {
            var hx = w * hv;
            ctx.DrawRectangle(Ink.Brush(0xF4F1EC, 0.35), null, new Rect(hx, top, 1, blockH));
            var tt = Ink.Text(BoothColors.Time(hv * len), Ink.Mono, 11, Ink.Mist);
            ctx.DrawText(tt, new Point(Math.Clamp(hx - tt.Width / 2, 0, Math.Max(0, w - tt.Width)), blockH + 1));
        }
        ctx.DrawRectangle(Ink.Paper, null, new RoundedRect(new Rect(playX - 1.5, top - 4, 3, blockH + 8), 1.5));
    }
}

/// Bars where a lane plays, drawn as coloured blocks on a dark track (StudioView.swift LaneRow).
public sealed class LaneTimeline : Control
{
    public static readonly StyledProperty<IReadOnlyList<(int Start, int Bars)>?> SpansProperty = AvaloniaProperty.Register<LaneTimeline, IReadOnlyList<(int, int)>?>(nameof(Spans));
    public static readonly StyledProperty<int> TotalBarsProperty = AvaloniaProperty.Register<LaneTimeline, int>(nameof(TotalBars), 40);
    public static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<LaneTimeline, IBrush?>(nameof(Fill));
    public static readonly StyledProperty<bool> MutedProperty = AvaloniaProperty.Register<LaneTimeline, bool>(nameof(Muted));
    static LaneTimeline() => AffectsRender<LaneTimeline>(SpansProperty, TotalBarsProperty, FillProperty, MutedProperty);
    public IReadOnlyList<(int Start, int Bars)>? Spans { get => GetValue(SpansProperty); set => SetValue(SpansProperty, value); }
    public int TotalBars { get => GetValue(TotalBarsProperty); set => SetValue(TotalBarsProperty, value); }
    public IBrush? Fill { get => GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public bool Muted { get => GetValue(MutedProperty); set => SetValue(MutedProperty, value); }

    public override void Render(DrawingContext ctx)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        ctx.DrawRectangle(Ink.Raised, null, new RoundedRect(new Rect(0, 0, w, h), 8));
        var total = Math.Max(1, TotalBars);
        var color = (Fill as ISolidColorBrush)?.Color ?? Colors.White;
        var fill = new SolidColorBrush(color, Muted ? 0.25 : 0.85);
        foreach (var (start, bars) in Spans ?? [])
        {
            var x = w * (start - 1) / total;
            var sw = w * bars / total;
            ctx.DrawRectangle(fill, null, new RoundedRect(new Rect(x, 0, Math.Max(2, sw - 1), h), 8));
        }
    }
}

/// Section names over chord boxes, bar by bar (StudioView.swift lanesCard header).
public sealed class ChordStrip : Control
{
    public static readonly StyledProperty<Arrangement?> ArrangementProperty = AvaloniaProperty.Register<ChordStrip, Arrangement?>(nameof(Arrangement));
    static ChordStrip() => AffectsRender<ChordStrip>(ArrangementProperty);
    public Arrangement? Arrangement { get => GetValue(ArrangementProperty); set => SetValue(ArrangementProperty, value); }

    public override void Render(DrawingContext ctx)
    {
        if (Arrangement is not { } a) return;
        var total = Math.Max(1, a.TotalBars);
        var w = Bounds.Width;
        double x = 0;
        foreach (var s in a.Sections)
        {
            var sw = Math.Max(0, w * s.Bars / total - 4);
            var chorus = s.Kind == SectionKind.Chorus;
            var name = Ink.Text(chorus && a.ChorusLift ? $"{s.Name} · lifted" : s.Name, Ink.Body(), 11, chorus ? Ink.Lilac : Ink.Haze);
            name.MaxTextWidth = Math.Max(1, sw);
            name.MaxLineCount = 1;
            name.Trimming = TextTrimming.CharacterEllipsis;
            ctx.DrawText(name, new Point(x, 0));
            var chords = a.ChordsFor(s);
            var n = Math.Min(s.Bars, chords.Length);
            if (n > 0)
            {
                var cw = (sw - 3 * (n - 1)) / n;
                for (var i = 0; i < n; i++)
                {
                    var cx = x + i * (cw + 3);
                    ctx.DrawRectangle(chorus ? Ink.LilacDeep : Ink.Raised, null, new RoundedRect(new Rect(cx, 18, Math.Max(1, cw), 26), 6));
                    var label = chords[i].NameIn(a.Key);
                    var size = 11.0;
                    var t = Ink.Text(label, Ink.Mono, size, Ink.Paper);
                    while (t.Width > cw - 2 && size > 6.5) { size -= 0.5; t = Ink.Text(label, Ink.Mono, size, Ink.Paper); }
                    if (t.Width <= cw) ctx.DrawText(t, new Point(cx + (cw - t.Width) / 2, 18 + (26 - t.Height) / 2));
                }
            }
            x += sw + 4;
        }
    }
}

/// The Booth mark: a coral tally dot inside a rounded booth window, with a lilac sound wave (Theme.swift BoothMark).
public sealed class BoothMark : Control
{
    public override void Render(DrawingContext ctx)
    {
        var s = Math.Min(Bounds.Width, Bounds.Height);
        ctx.DrawRectangle(Ink.Brush(0x1E1B22), new Pen(Ink.Line2, Math.Max(1, s * 0.04)), new RoundedRect(new Rect(0, 0, s, s).Deflate(s * 0.02), s * 0.28));
        double[] hs = [0.32, 0.6, 0.42];
        var bw = s * 0.08;
        var gap = s * 0.07;
        var total = 3 * bw + 2 * gap;
        var x0 = (s - total) / 2 - s * 0.1;
        for (var i = 0; i < 3; i++)
        {
            var bh = s * hs[i];
            ctx.DrawRectangle(Ink.Lilac, null, new RoundedRect(new Rect(x0 + i * (bw + gap), (s - bh) / 2, bw, bh), bw / 2));
        }
        var d = s * 0.22;
        ctx.DrawEllipse(Ink.Coral, null, new Point(s / 2 + s * 0.23, s / 2 - s * 0.23), d / 2, d / 2);
    }
}

/// A playhead tick under the lanes.
public sealed class Playhead : Control
{
    public static readonly StyledProperty<double> FractionProperty = AvaloniaProperty.Register<Playhead, double>(nameof(Fraction));
    static Playhead() => AffectsRender<Playhead>(FractionProperty);
    public double Fraction { get => GetValue(FractionProperty); set => SetValue(FractionProperty, value); }
    public override void Render(DrawingContext ctx) =>
        ctx.DrawRectangle(Ink.Paper, null, new RoundedRect(new Rect(Bounds.Width * Math.Clamp(Fraction, 0, 1), 0, 2, 10), 1));
}

/// Six small bars showing how much a band part plays in the current bar (Jam screen).
public sealed class ActivityMeter : Control
{
    public static readonly StyledProperty<int> LevelProperty = AvaloniaProperty.Register<ActivityMeter, int>(nameof(Level));
    public static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<ActivityMeter, IBrush?>(nameof(Fill));
    public int Level { get => GetValue(LevelProperty); set => SetValue(LevelProperty, value); }
    public IBrush? Fill { get => GetValue(FillProperty); set => SetValue(FillProperty, value); }

    static ActivityMeter() => AffectsRender<ActivityMeter>(LevelProperty, FillProperty);

    public override void Render(DrawingContext ctx)
    {
        var w = Bounds.Width / 6;
        for (var i = 0; i < 6; i++)
            ctx.DrawRectangle(i < Level ? Fill ?? Ink.Lilac : Ink.Brush(0x3A3440), null,
                new RoundedRect(new Rect(i * w, 0, Math.Max(2, w - 3), Bounds.Height), 2));
    }
}
