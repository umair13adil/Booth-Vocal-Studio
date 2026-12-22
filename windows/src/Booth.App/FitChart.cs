using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Booth.Core.Audio;

namespace Booth.App;

/// The tune's notes from low to high, as tall as they were sung long, over the singer's range (the lilac band).
/// Notes outside the band are coral.
public sealed class FitChart : Control
{
    public static readonly StyledProperty<IReadOnlyList<RangeNote>?> NotesProperty = AvaloniaProperty.Register<FitChart, IReadOnlyList<RangeNote>?>(nameof(Notes));
    public static readonly StyledProperty<VoiceRange?> RangeProperty = AvaloniaProperty.Register<FitChart, VoiceRange?>(nameof(Range));
    static FitChart() => AffectsRender<FitChart>(NotesProperty, RangeProperty);
    public IReadOnlyList<RangeNote>? Notes { get => GetValue(NotesProperty); set => SetValue(NotesProperty, value); }
    public VoiceRange? Range { get => GetValue(RangeProperty); set => SetValue(RangeProperty, value); }

    public override void Render(DrawingContext ctx)
    {
        if (Range is not { } r || Notes is not { Count: > 0 } notes) return;
        double w = Bounds.Width, h = Bounds.Height, floor = h - 22;
        // Always room for the tune in every key, so the bars slide over a scale that stays put.
        int span = notes[^1].Note - notes[0].Note;
        int lo = r.Low - Math.Max(7, span / 2), hi = r.High + Math.Max(7, span / 2);
        lo = Math.Min(lo, notes[0].Note - 1);
        hi = Math.Max(hi, notes[^1].Note + 1);
        var cw = w / (hi - lo + 1);
        double X(int n) => (n - lo) * cw;

        ctx.DrawRectangle(Ink.LilacDeep, null, new RoundedRect(new Rect(X(r.Low), 0, X(r.High + 1) - X(r.Low), floor), 8));
        var cap = Ink.Text("Your range", Ink.Body(FontWeight.Medium), 12, Ink.Lilac);
        ctx.DrawText(cap, new Point(X(r.Low) + 10, 6));

        var longest = notes.Max(n => n.Seconds);
        foreach (var n in notes)
        {
            var bh = Math.Max(5, (floor - 34) * Math.Sqrt(n.Seconds / longest));
            var out_ = n.Note > r.High || n.Note < r.Low;
            ctx.DrawRectangle(out_ ? Ink.Coral : Ink.Lilac, null, new RoundedRect(new Rect(X(n.Note) + 1.5, floor - bh, Math.Max(2, cw - 3), bh), 4));
        }

        // Label the ends of the range and of the tune; skip one that would run into another.
        var taken = new List<(double From, double To)>();
        foreach (var (note, ink) in new[] { (r.Low, Ink.Lilac), (r.High, Ink.Lilac), (notes[^1].Note, Ink.Paper), (notes[0].Note, Ink.Paper) })
        {
            var t = Ink.Text(SungNotes.NoteName(note), Ink.Mono, 12, ink);
            var x = Math.Clamp(X(note) + (cw - t.Width) / 2, 0, Math.Max(0, w - t.Width));
            if (taken.Any(k => x < k.To + 5 && x + t.Width > k.From - 5)) continue;
            taken.Add((x, x + t.Width));
            ctx.DrawText(t, new Point(x, floor + 5));
        }
    }
}
