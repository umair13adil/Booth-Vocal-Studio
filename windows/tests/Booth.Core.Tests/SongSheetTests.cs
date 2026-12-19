using Booth.Core.Music;

namespace Booth.Core.Tests;

// Same checks as Tests/BoothTests/SongSheetTests.swift.
public class SongSheetTests
{
    /// The song sheet from the feature request (written by Gemini), kept verbatim.
    public const string GeminiSheet = """
Track Specs

* Key: D Minor (Aeolian) | Alternative Capo: 5th fret using Am shapes
* Tempo: 84 BPM (Chill Lo-Fi / Modern Acoustic) or 92 BPM (Mid-Tempo Indie Groove)
* Time Signature: 4/4 (works cleanly with a laid-back 16th-note swing or Keherwa-inspired percussion)
* Rhythm Feel: Kick on Beat 1 & the "and" of Beat 3; Snare/Rimshot on Beats 2 & 4; subtle tabla/shaker ghost notes on 16ths.

Chord Palette

* Dm (i) — somber, grounded home base
* Bb (VI) — warm emotional lift
* Gm (iv) — reflective tension
* C (VII) — forward motion
* A7 (V7) — dramatic turnaround back to Dm

Song Structure & Lyric Placement
[Intro — 8 Bars]
| Dm | Bb | Gm | A7 | (x2)
Instrumentation: Soft electric piano or plucked acoustic guitar + light vinyl/room texture. Bring in bass on bar 5.
[Hook / Matla (Couplet 1) — 8 Bars]
| Dm | Dm | Bb | Bb |
Line 1 ("Dil-e-nadaan..." — start singing on Beat 1, let "kya hai" ring over bar 2)
| Gm | Gm | C | A7 |
Line 2 ("Aakhir is dard..." — build melody slightly higher on "dard ki", resolve on "kya hai" over A7)
[Verse 1 (Couplet 2) — 8 Bars]
| Dm | C | Bb | A7 |
Line 1 ("Hum hain mushtaq...")
| Dm | C | Bb | A7 |
Line 2 ("Ya ilahi...")
Production cue: Strip back hi-hats/percussion on the first 4 bars, drop full beat back in on bar 5.
[Hook / Matla Reprise (Couplet 1) — 4 or 8 Bars]
| Dm | Bb | Gm | A7 |
Repeat Line 1 + Line 2 of Couplet 1 as your main chorus anchor.
[Verse 2 (Couplet 3) — 8 Bars]
| Gm | Dm | Bb | C |
Line 1 ("Main bhi munh mein...")
| Gm | Dm | Bb | A7 |
Line 2 ("Kaash poochho...")
[Bridge / Emotional Peak (Couplet 8) — 8 Bars]
| Bb | C | Dm | Dm |
Line 1 ("Hum ko un se..." — lift vocal register an octave or add harmonies)
| Bb | C | Gm | A7 |
Line 2 ("Jo nahin jaante..." — hold final note before beat drops out on Beat 4 of bar 8)
[Final Chorus / Maqta (Couplet 11) + Matla — 8 Bars]
| Dm | Bb | Gm | A7 |
Sing Couplet 11 ("Main ne maana ke kuchh nahin Ghalib...")
| Dm | Bb | Gm | Dm |
Return one last time to Couplet 1 ("Dil-e-nadaan..."), ending on a sustained Dm chord.
""";

    static SheetPlan Plan() => SongSheet.Parse(GeminiSheet);

    [Fact]
    public void Specs()
    {
        var p = Plan();
        Assert.Equal(new MusicalKey(2, true), p.Key);
        Assert.False(p.KeyGuessed);
        Assert.Equal([84, 92], p.Tempos.Select(t => t.Bpm));
        Assert.Equal([Genre.Lofi, Genre.Acoustic], p.Tempos.Select(t => t.Genre));
        Assert.Equal("Electric keys", p.KeysSound);
        Assert.Equal("Dil-e-nadaan", p.SuggestedTitle);
        Assert.True(p.Swing);
        Assert.Contains(p.Notes, n => n.Contains("Capo"));
    }

    [Fact]
    public void Groove()
    {
        var g = Plan().Groove!;
        Assert.Equal([1, 3.5], g.Kicks);
        Assert.Equal([2, 4], g.Backbeats);
        Assert.Equal(Backbeat.RimInVerses, g.Backbeat);
        Assert.True(g.Ghost16);
        Assert.Equal("tabla/shaker", g.Percussion);
    }

    [Fact]
    public void SectionsAndChords()
    {
        var p = Plan();
        Assert.Equal(["Intro", "Hook / Matla", "Verse 1", "Hook / Matla Reprise", "Verse 2", "Bridge / Emotional Peak", "Final Chorus / Maqta"],
            p.Sections.Select(s => s.Name));
        Assert.Equal([SectionKind.Intro, SectionKind.Chorus, SectionKind.Verse, SectionKind.Chorus, SectionKind.Verse, SectionKind.Bridge, SectionKind.Chorus],
            p.Sections.Select(s => s.Kind));
        Assert.All(p.Sections, s => Assert.Equal(8, s.Bars));
        Assert.Equal(56, p.TotalBars);
        Assert.Equal(56, p.Chords.Count);
        Assert.Equal("Dm Bb Gm A7 Dm Bb Gm A7", p.ChordLine(p.Sections[0]));
        Assert.Equal("Dm Dm Bb Bb Gm Gm C A7", p.ChordLine(p.Sections[1]));
        Assert.Equal("Dm Bb Gm A7 Dm Bb Gm Dm", p.ChordLine(p.Sections[6]));
    }

    [Fact]
    public void Cues()
    {
        var s = Plan().Sections;
        Assert.Equal(5, s[0].Cues!.BassFromBar);
        Assert.Equal(4, s[2].Cues!.SparseDrumBars);
        Assert.Equal(4, s[5].Cues!.DropOutBeat);
        Assert.True(s[5].Cues!.Lift);
        Assert.True(s[6].Cues!.SustainEnd);
        var hook = s[1].Cues!.Lines;
        Assert.Equal(["Dil-e-nadaan...", "Aakhir is dard..."], hook.Select(l => l.Text));
        Assert.Equal([1, 5], hook.Select(l => l.Bar));
        Assert.Equal("start singing on Beat 1, let \"kya hai\" ring over bar 2", hook[0].Hint);
    }

    [Fact]
    public void BandFollowsTheSheet()
    {
        var p = Plan();
        var a = p.ArrangementFor(p.Tempos[0]);
        Assert.Equal(84, a.Bpm);
        var bass = Arranger.Bass(a);
        var drums = Arranger.Drums(a);
        var keys = Arranger.Keys(a);
        Assert.Equal(5, bass.Min(e => e.Bar));
        Assert.DoesNotContain(drums, e => e.Bar == 17 && e.Note == 42);
        Assert.Contains(drums, e => e.Bar == 21 && e.Note == 42);
        Assert.Equal([1, 3.5], drums.Where(e => e.Bar == 17 && e.Note == 36).Select(e => e.Beat).Order());
        Assert.Equal([2, 4], drums.Where(e => e.Bar == 17 && e.Note == 37).Select(e => e.Beat).Order());
        Assert.Contains(drums, e => e.Bar == 10 && e.Note == 38 && e.Beat == 2);
        Assert.Contains(drums, e => e.Bar == 21 && e.Beat == 1.25 && e.Velocity < 50);
        foreach (var part in new[] { bass, drums, keys })
        {
            Assert.DoesNotContain(part, e => e.Bar == 48 && e.Beat >= 4);
            Assert.DoesNotContain(part, e => e.Bar == 48 && e.Beat + e.Length > 4.01);
            Assert.All(part, e => Assert.InRange(e.Bar, 1, 56));
        }
        var last = keys.Where(e => e.Bar == 56).ToList();
        Assert.Equal([2, 5, 9], last.Select(e => e.Note % 12).Order());
        Assert.All(last, e => Assert.True(e.Length > 3.5));
        Assert.Single(bass, e => e.Bar == 56);
    }

    [Fact]
    public void SameNotesAsTheMacApp()
    {
        // Swift and C# must write the same band for the same sheet.
        var p = Plan();
        var a = p.ArrangementFor(p.Tempos[0]);
        Assert.Equal(103, Arranger.Bass(a).Count);
        Assert.Equal(319, Arranger.Keys(a).Count);
        Assert.Equal(933, Arranger.Drums(a).Count);
    }

    [Fact]
    public void OtherSheetShapes()
    {
        var p = SongSheet.Parse("""
            **Key:** A major
            **Tempo:** 100 bpm, pop ballad
            ### Verse (4 bars)
            A  E  F#m  D
            ### Chorus (8 bars)
            | D | E | C#m7 F#m | % |
            """);
        Assert.Equal(new MusicalKey(9, false), p.Key);
        Assert.Equal(100, p.Tempos[0].Bpm);
        Assert.Equal(Genre.Ballad, p.Tempos[0].Genre);
        Assert.Equal([4, 8], p.Sections.Select(s => s.Bars));
        Assert.Equal("D E C#m7 C#m7 D E C#m7 C#m7", p.ChordLine(p.Sections[1]));
        Assert.Null(p.Groove);
    }

    [Fact]
    public void ChordSymbols()
    {
        Assert.Equal(10, SongSheet.ParseChord("Bb")!.Value.Pc);
        Assert.Equal(Quality.Min7, SongSheet.ParseChord("F#m7")!.Value.Q);
        Assert.Equal(Quality.Maj7, SongSheet.ParseChord("Cmaj7")!.Value.Q);
        Assert.Equal(Quality.Sus4, SongSheet.ParseChord("Gsus4")!.Value.Q);
        Assert.Equal(2, SongSheet.ParseChord("Dm/F")!.Value.Pc);
        Assert.Null(SongSheet.ParseChord("Line"));
        Assert.Null(SongSheet.ParseChord("Beat"));
    }

    [Fact]
    public void NoChordsIsAnError() =>
        Assert.Throws<SheetException>(() => SongSheet.Parse("Key: D minor\nTempo: 84 BPM\nJust some words."));

    [Fact]
    public void KeyFromFirstChordWhenMissing()
    {
        var p = SongSheet.Parse("[Verse - 4 bars]\n| Em | C | G | D |");
        Assert.Equal(new MusicalKey(4, true), p.Key);
        Assert.True(p.KeyGuessed);
    }
}
