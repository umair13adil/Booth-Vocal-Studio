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
