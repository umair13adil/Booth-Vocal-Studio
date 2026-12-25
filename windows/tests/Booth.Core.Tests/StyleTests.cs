using Booth.Core.Ideas;
using Booth.Core.Jam;
using Booth.Core.Model;
using Booth.Core.Music;

namespace Booth.Core.Tests;

public class StyleTests
{
    static readonly MusicalKey AMinor = new(9, true);
    static Arrangement Make(Genre g, int? bpm = null) => Arrangement.For(g, AMinor, bpm ?? g.DefaultBpm()) with { Feel = 0, Fills = 0 };
    static double[] Beats(List<NoteEvent> ev, int bar, int note) => ev.Where(e => e.Bar == bar && e.Note == note).Select(e => Math.Round(e.Beat, 3)).Order().ToArray();

    [Fact]
    public void EveryStyleHasACompleteRecipe()
    {
        Assert.Equal(GenreInfo.All.Order(), Styles.Families.SelectMany(f => f.Genres).Order());
        foreach (var g in GenreInfo.All)
        {
            var r = g.Recipe();
            Assert.InRange(r.Bpm, r.Tempo.Low, r.Tempo.High);
            Assert.InRange(r.Bpm, 50, 180);   // what the tempo buttons reach
            Assert.Contains(VocalSound.Presets, p => p.Name == r.Vocal);
        }
        Assert.Equal(GenreInfo.All.Length, GenreInfo.All.Select(g => g.Title()).Distinct().Count());
    }

    [Theory]
    [InlineData("mellow lo-fi for a rainy night", Genre.Lofi)]
    [InlineData("lofi hip hop", Genre.Lofi)]
    [InlineData("90 bpm boom bap", Genre.HipHop)]
    [InlineData("Dark trap, 140 BPM", Genre.Trap)]
    [InlineData("Latin, reggaeton feel", Genre.Reggaeton)]
    [InlineData("bright pop with a big chorus", Genre.Pop)]
    [InlineData("pop ballad", Genre.Ballad)]
    [InlineData("pop rock", Genre.Rock)]
    [InlineData("deep house", Genre.House)]
    [InlineData("late-night jazz", Genre.Jazz)]
    [InlineData("funky", Genre.Funk)]
    [InlineData("neo-soul", Genre.Rnb)]
    [InlineData("indie folk", Genre.Acoustic)]
    [InlineData("a rainy day at my house", null)]
    [InlineData("caught in the trap, popular rocket, wrapped", null)]
    public void StylesAreHeardInWords(string text, Genre? style) => Assert.Equal(style, Styles.FromWords(text));

    [Fact]
    public void AStyleWordInALyricIsNotTheSheetsStyle()
    {
        var p = SongSheet.Parse("""
            Key: A minor
            ### Verse (4 bars)
            Am F C G
            Line 1 ("Deep house on the hill, jazz on the radio")
            """);
        Assert.Equal(Genre.Lofi, p.Tempos[0].Genre);
    }

    [Fact]
    public void TheShortRowKeepsThePickedAndUsualStyles()
    {
        foreach (var picked in GenreInfo.All)
            foreach (var usual in GenreInfo.All)
            {
                var row = Styles.Short(picked, usual);
                Assert.Equal(6, row.Distinct().Count());
                Assert.Equal(6, row.Count);
                Assert.Contains(picked, row);
                Assert.Equal(usual, row[0]);
            }
    }

    [Fact]
    public void TheFirstFiveStylesKeepTheirChordsAndTiming()
    {
        foreach (var g in new[] { Genre.Lofi, Genre.Acoustic, Genre.Rnb, Genre.Ballad, Genre.Afrobeats })
        {
            var a = Arrangement.For(g, AMinor, 85);
            Assert.Equal((0.6, 0.7), (a.Swing, a.Feel));
            Assert.Equal(["Am7", "Fmaj7", "Am7", "Em7"], a.ChordsFor(a.Sections[1]).Select(c => c.NameIn(AMinor)));
        }
    }

    [Fact]
    public void LaterStylesHaveTheirOwnChords()
    {
        foreach (var minor in new[] { true, false })
        {
            var key = new MusicalKey(0, minor);
            var later = GenreInfo.All.Where(g => g > Genre.Afrobeats).Prepend(Genre.Lofi).ToList();
            string All(Genre g) => string.Join("|", Enumerable.Range(0, Progressions.VariantCount)
                .Select(v => string.Join(" ", Progressions.Verse(key, v, g).Concat(Progressions.Chorus(key, v, false, g)).Select(c => c.NameIn(key)))));
            Assert.Equal(later.Count, later.Select(All).Distinct().Count());
            foreach (var g in later)
                for (var v = 0; v < Progressions.VariantCount; v++)
                {
                    Assert.Equal(4, Progressions.Verse(key, v, g).Length);
                    Assert.Equal(4, Progressions.Chorus(key, v, false, g).Length);
                    Assert.NotEqual(Progressions.Verse(key, v, g), Progressions.Chorus(key, v, false, g));
                }
        }
        Assert.Equal(["Dm7", "G7", "Cmaj7", "Cmaj7"], Progressions.Chorus(new(0, false), 0, false, Genre.Jazz).Select(c => c.NameIn(new(0, false))));
    }

    [Fact]
    public void ReggaetonPlaysTheDembow()
    {
        var d = Arranger.Drums(Make(Genre.Reggaeton));
        foreach (var bar in Enumerable.Range(5, 36))
        {
            Assert.Equal([1, 2, 3, 4], Beats(d, bar, Arranger.Kick));
            Assert.Equal([1.75, 2.5, 3.75, 4.5], Beats(d, bar, Arranger.Snare));   // sixteenths 4, 7, 12 and 15
        }
    }

    [Fact]
    public void HipHopAnswersInTheSecondBar()
    {
        var d = Arranger.Drums(Make(Genre.HipHop));
        Assert.Equal([2, 4], Beats(d, 5, Arranger.Snare));
        Assert.Equal(3, Beats(d, 6, Arranger.Snare).Length);
        Assert.NotEqual(Beats(d, 5, Arranger.Kick), Beats(d, 6, Arranger.Kick));
    }

    /// Trap counted at 140 or at 70 is the same music: the same hits at the same moments.
    [Fact]
    public void TrapSoundsTheSameAtHalfTheCount()
    {
        static List<(double, int)> Seconds(Arrangement a, double from, double to) => Arranger.Drums(a).Where(e => e.Note is not Arranger.Crash)
            .Select(e => (At: Math.Round(e.StartBeats * 60 / a.ExactBpm - from, 3), e.Note)).Where(e => e.At >= 0 && e.At < to).Order().ToList();
        Arrangement One(int bpm) => Make(Genre.Trap, bpm) with { Sections = [new Section("Verse", 1, 8, SectionKind.Verse)] };
        var slow = Seconds(One(70), 0, 13);
        Assert.Equal(Seconds(One(140), 0, 13), slow);
        Assert.Contains(slow, e => e.Item2 == Arranger.Clap);
        Assert.Equal([3], Beats(Arranger.Drums(One(140)), 1, Arranger.Clap));
        Assert.Equal([2, 4], Beats(Arranger.Drums(One(70)), 1, Arranger.Clap));
        Assert.Equal(0, GenreFit.TempoGap(Genre.Trap, 70));
        Assert.True(GenreFit.TempoGap(Genre.Trap, 105) > 0);
    }

    [Fact]
    public void NoDrumIsStruckTwiceAtOnce()
    {
        foreach (var d in new[] { DrumStyle.BoomBap, DrumStyle.Trap, DrumStyle.Dembow })
            foreach (var bpm in new[] { 70, 140 })
                Assert.All(Arranger.Drums(Make(Genre.Pop, bpm) with { DrumStyle = d }).GroupBy(e => (e.Bar, e.Beat, e.Note)), g => Assert.Single(g));
    }

    [Fact]
    public void TheJamReachesTheSecondBarOfAPattern()
    {
        var setup = new JamSetup { Genre = Genre.Trap, Key = AMinor, Bpm = 140 };
        double[] Kicks(int bar) => Beats(JamBrain.Play(new Chord(0, Quality.Min), AMinor, 2, 2, bar, setup)[JamPart.Drums], 1, Arranger.Kick);
        Assert.Equal([1, 4], Kicks(1));
        Assert.Equal([2], Kicks(2));
        Assert.Equal(Kicks(1), Kicks(3));
    }
}
