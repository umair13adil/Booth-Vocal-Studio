using Booth.Core.Music;

namespace Booth.Core.Tests;

// Same checks as Tests/BoothTests/ArrangerTests.swift, so both apps write the same music.
public class ArrangerTests
{
    static readonly MusicalKey AMinor = new(9, true);

    static Arrangement Make(Genre g = Genre.Lofi) => Arrangement.For(g, AMinor, 85);

    [Fact]
    public void DesignChordsInAMinor()
    {
        var a = Make();
        Assert.Equal(["Am7", "Fmaj7", "Am7", "Em7"], a.ChordsFor(a.Sections[1]).Select(c => c.NameIn(AMinor)));
        a = a with { ChorusLift = true };
        Assert.Equal(["C", "G", "Fmaj7", "Am7"], a.ChordsFor(a.Sections[2]).Select(c => c.NameIn(AMinor)));
    }

    [Fact]
    public void SongFormIsContiguous()
    {
        var a = Make();
        var bar = 1;
        foreach (var s in a.Sections) { Assert.Equal(bar, s.StartBar); bar = s.EndBar; }
        Assert.Equal(40, a.TotalBars);
        Assert.Equal(40, a.ChordPerBar.Length);
    }

    [Fact]
    public void PartsStayInsideTheSong()
    {
        foreach (var g in GenreInfo.All)
        {
            var a = Make(g) with { Strings = true };
            foreach (var part in new[] { Arranger.Keys(a), Arranger.Bass(a), Arranger.Drums(a), Arranger.Pad(a), Arranger.Click(a) })
            {
                Assert.NotEmpty(part);
                foreach (var e in part)
                {
                    Assert.InRange(e.Bar, 1, a.TotalBars);
                    Assert.True(e.Beat >= 1 && e.Beat < 5, $"{g} beat {e.Beat}");
                    Assert.InRange(e.Note, 0, 127);
                    Assert.InRange(e.Velocity, 1, 127);
                }
            }
        }
    }

    [Fact]
    public void EveryGenreAndDrumStylePlaysItsOwnPattern()
    {
        static string Bar(List<NoteEvent> ev) => string.Join(" ", ev.Where(e => e.Bar == 14).Select(e => $"{Math.Round(e.Beat, 1)}:{e.Note}").Order());
        var straight = GenreInfo.All.Select(g => Make(g) with { Feel = 0 }).ToList();
        Assert.Equal(GenreInfo.All.Length, straight.Select(a => Bar(Arranger.Bass(a)) + "|" + Bar(Arranger.Keys(a))).Distinct().Count());
        var styles = Enum.GetValues<DrumStyle>();
        Assert.Equal(styles.Length, styles.Select(d => Bar(Arranger.Drums(Make() with { DrumStyle = d, Feel = 0 }))).Distinct().Count());
        // No drum is struck twice at once.
        foreach (var d in new[] { DrumStyle.Swing, DrumStyle.Funky, DrumStyle.FourFloor })
            Assert.All(Arranger.Drums(Make() with { DrumStyle = d, Fills = 0 }).GroupBy(e => (e.Bar, e.Beat, e.Note)), g => Assert.Single(g));
    }

    [Fact]
    public void JazzBassWalksIntoTheNextChord()
    {
        var a = Make(Genre.Jazz);
        var bass = Arranger.Bass(a).ToLookup(e => e.Bar);
        for (var bar = 5; bar < a.TotalBars; bar++)
        {
            Assert.Equal(4, bass[bar].Count());
            Assert.Equal(bass[bar + 1].First().Note - 1, bass[bar].Last().Note);
        }
    }

    [Fact]
    public void HouseKicksOnEveryBeat()
    {
        var a = Make(Genre.House);
        foreach (var bar in Enumerable.Range(5, 32))
            Assert.Equal([1, 2, 3, 4], Arranger.Drums(a).Where(e => e.Bar == bar && e.Note == Arranger.Kick).Select(e => e.Beat));
    }

    [Fact]
    public void BassFollowsChordRoots()
    {
        var a = Make();
        foreach (var e in Arranger.Bass(a).Where(e => e.Beat == 1))
            Assert.Equal(a.ChordPerBar[e.Bar - 1].RootIn(AMinor), e.Note % 12);
    }

    [Fact]
    public void IntroHasNoBass() => Assert.DoesNotContain(Arranger.Bass(Make()), e => e.Bar <= 4);

    [Fact]
    public void JitterIsDeterministicAndBounded()
    {
        Assert.Equal(Arranger.Jitter(42, 1), Arranger.Jitter(42, 1));
        for (var i = 0; i < 1000; i++) Assert.InRange(Arranger.Jitter(i, 0.5), -0.5, 0.5);
    }

    [Fact]
    public void ArrangementEqualityIsByValue()
    {
        Assert.Equal(Make(), Make());
        Assert.NotEqual(Make(), Make() with { Strings = true });
    }
}
