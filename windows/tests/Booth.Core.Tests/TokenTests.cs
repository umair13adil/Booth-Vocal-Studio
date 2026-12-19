using System.Text.Json.Nodes;
using Booth.Core.Agent;
using Booth.Core.Model;
using Booth.Core.Music;

namespace Booth.Core.Tests;

// Ask Booth's token checks: what Booth does itself, the budget, redo and repeat confirmations, the usage log.
public class TokenTests
{
    static Song NewSong()
    {
        var s = new Song
        {
            Title = "T", Folder = Path.GetTempPath(), Arrangement = Arrangement.For(Genre.Lofi, new MusicalKey(9, true), 85),
            Vocal = VocalSound.Presets[0],
        };
        foreach (var (r, db) in new[] { (LaneRole.Vocal, 0.0), (LaneRole.Keys, -6.0), (LaneRole.Bass, -7.0), (LaneRole.Drums, -5.0) })
            s.Lanes.Add(new Lane { Role = r, Sound = r.ToString(), LevelDb = db });
        return s;
    }

    static UsageLedger Ledger() => UsageLedger.Load(Path.Combine(Path.GetTempPath(), $"booth-usage-{Guid.NewGuid():N}.json"));

    [Theory]
    [InlineData("drums louder", LocalKind.Level)]
    [InlineData("make the bass a bit quieter", LocalKind.Level)]
    [InlineData("Turn my voice up", LocalKind.Level)]
    [InlineData("mute the keys", LocalKind.Mute)]
    [InlineData("play", LocalKind.Play)]
    [InlineData("from the top", LocalKind.FromTop)]
    [InlineData("undo that", LocalKind.Undo)]
    [InlineData("more upbeat", LocalKind.OneTap)]
    [InlineData("new chords please", LocalKind.OneTap)]
    [InlineData("What key is this in?", LocalKind.Answer)]
    [InlineData("what chords does it use", LocalKind.Answer)]
    [InlineData("how long is the song?", LocalKind.Answer)]
    public void SimpleAsksAreHandledWithoutTheAi(string prompt, LocalKind kind)
    {
        var a = AskGuard.Local(prompt, NewSong());
        Assert.NotNull(a);
        Assert.Equal(kind, a!.Kind);
    }

    [Theory]
    [InlineData("drums lighter in verse 2")]
    [InlineData("make the bass louder and the drums quieter")]
    [InlineData("less upbeat")]
    [InlineData("give the chorus a gospel feel with a key change")]
    [InlineData("louder pad")]                    // no pad lane in this song
    public void RealRequestsGoToTheAi(string prompt) => Assert.Null(AskGuard.Local(prompt, NewSong()));

    [Fact]
    public void LevelStepsFromTheCurrentLevel()
    {
        var a = AskGuard.Local("drums a lot louder", NewSong())!;
        Assert.Equal(LaneRole.Drums, a.Lane);
        Assert.Equal(1, a.Db);   // -5 + 6
    }

    [Fact]
    public void LocalAsksCostNothingAndSkipTheBudget()
    {
        var ledger = Ledger();
        ledger.Add(new UsageEntry { Input = 999_000, Output = 1000 });
        var c = AskGuard.Check("drums louder", NewSong(), ledger, new Budget(100_000), (5000, 20000), null, DateTime.Now);
        Assert.Equal(AskVerdict.Local, c.Verdict);
    }

    [Fact]
    public void BudgetUsedUpBlocksUnlessTheSingerTurnedTheStopOff()
    {
        var ledger = Ledger();
        ledger.Add(new UsageEntry { Input = 99_000, Output = 2000 });
        var song = NewSong();
        Assert.Equal(AskVerdict.Block, AskGuard.Check("give the chorus more drama", song, ledger, new Budget(100_000), (5000, 20000), null, DateTime.Now).Verdict);
        Assert.Equal(AskVerdict.Confirm, AskGuard.Check("give the chorus more drama", song, ledger, new Budget(100_000, HardStop: false), (5000, 20000), null, DateTime.Now).Verdict);
    }

    [Fact]
    public void LastMonthDoesNotCount()
    {
        var ledger = Ledger();
        ledger.Add(new UsageEntry { At = DateTime.Now.AddMonths(-1), Input = 500_000 });
        Assert.Equal(AskVerdict.Send, AskGuard.Check("give the chorus more drama", NewSong(), ledger, new Budget(100_000), (5000, 20000), null, DateTime.Now).Verdict);
    }

    [Fact]
    public void RedoNeedsAYes()
    {
        var c = AskGuard.Check("redo the whole song as rock", NewSong(), Ledger(), new Budget(), (5000, 20000), null, DateTime.Now);
        Assert.Equal(AskVerdict.Confirm, c.Verdict);
        Assert.Contains("redoing", c.Message);
    }

    [Fact]
    public void TheSameAskOnAnUnchangedSongNeedsAYes()
    {
        var song = NewSong();
        var ledger = Ledger();
        ledger.Add(new UsageEntry { SongId = song.Id, Prompt = "Give the chorus more drama!", SongVersion = song.CurrentVersion, Input = 6000, Output = 800 });
        var c = AskGuard.Check("give the chorus more drama", song, ledger, new Budget(), (5000, 20000), null, DateTime.Now);
        Assert.Equal(AskVerdict.Confirm, c.Verdict);
        song.CurrentVersion++;
        Assert.Equal(AskVerdict.Send, AskGuard.Check("give the chorus more drama", song, ledger, new Budget(), (5000, 20000), null, DateTime.Now).Verdict);
    }

    [Fact]
    public void BigAsksNeedAYes()
    {
        var c = AskGuard.Check("rework the arrangement of every section", NewSong(), Ledger(), new Budget(ConfirmAbove: 10_000), (8000, 30000), null, DateTime.Now);
        Assert.Equal(AskVerdict.Confirm, c.Verdict);
    }

    [Fact]
    public void EstimateGrowsWithTheSong()
    {
        var p = new Producer(new FakeEngine(), Path.GetTempPath());
        var song = NewSong();
        var (lo, hi) = BoothAgent.Estimate(p, song, "make the verses sparser");
        Assert.InRange(lo, 1000, 20000);
        Assert.True(hi > lo * 2);
    }

    [Fact]
    public void LedgerSumsAndSaves()
    {
        var path = Path.Combine(Path.GetTempPath(), $"booth-usage-{Guid.NewGuid():N}.json");
        var song = Guid.NewGuid();
        var l = UsageLedger.Load(path);
        l.Add(new UsageEntry { SongId = song, Input = 1000, Output = 200, CacheRead = 50, Cost = 0.01 });
        l.Add(new UsageEntry { SongId = song, Input = 2000, Output = 300, Cost = 0.02 });
        var again = UsageLedger.Load(path);
        Assert.Equal(3550, again.ForSong(song).Total);
        Assert.Equal(3550, again.Month(DateTime.Now).Total);
        Assert.Equal(0.03, again.SongCost(song)!.Value, 6);
        Assert.Equal(2, again.MonthAsks(DateTime.Now));
    }

    [Fact]
    public void PricesForClaudeOnly()
    {
        var p = Pricing.For("anthropic", "claude-opus-5-5")!;
        Assert.Equal(4, p.Input);
        Assert.Equal(20, p.Output);
        Assert.Equal(0.024, Pricing.Cost(new TokenUse(1000, 1000), p)!.Value, 6);
        Assert.Null(Pricing.For("openai", "gpt-6.3-astra"));
        Assert.Same(Pricing.For("anthropic", ""), Pricing.For("anthropic", BoothAgent.Model));
    }

    [Fact]
    public void OpenAiUsageSplitsCachedTokens()
    {
        var u = OpenAiCompatible.Usage(JsonNode.Parse("""{"prompt_tokens":1200,"completion_tokens":300,"prompt_tokens_details":{"cached_tokens":1000}}"""));
        Assert.Equal(new TokenUse(200, 300, 1000), u);
    }

    [Fact]
    public void FirstMessageCarriesTheSongState()
    {
        var m = BoothAgent.FirstMessage(NewSong(), "warmer please");
        Assert.StartsWith("warmer please", m);
        Assert.Contains("<song_state>", m);
        Assert.Contains("\"bpm\":85", m);
    }

    [Fact]
    public void SheetSongsKeepTheirBandWhenReopened()
    {
        var song = NewSong();
        song.Lanes.Add(new Lane { Role = LaneRole.Click, Sound = "Click" });
        Assert.True(song.BandReady);
        var p = new Producer(new FakeEngine(), Path.GetTempPath());
        Assert.True(p.UseExistingBand(song));
        Assert.True(song.BandBuilt);
        Assert.True(song.LaneFor(LaneRole.Click)!.Muted);
        var bare = NewSong();
        bare.Lanes.RemoveAll(l => l.Role == LaneRole.Drums);
        Assert.False(bare.BandReady);
        Assert.False(p.UseExistingBand(bare));
    }
}
