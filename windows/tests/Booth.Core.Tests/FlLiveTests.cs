using Booth.Core.Engine;
using Booth.Core.FLStudio;
using Booth.Core.Model;

namespace Booth.Core.Tests;

public class FlLiveTests
{
    // The same bytes are checked from FL's side in scripts/fl-studio/test_booth_transport.py.
    [Fact]
    public void MessagesMatchTheFlScript()
    {
        Assert.Equal("F07D4254010500006154F7", Convert.ToHexString(FlLiveProtocol.Request(FlLiveProtocol.Play, 5, 12.5)));
        Assert.Equal("F07D42540206F7", Convert.ToHexString(FlLiveProtocol.Request(FlLiveProtocol.Stop, 6)));
        var s = FlLiveProtocol.ParseStatus(Convert.FromHexString("F07D42544105030000615400047100040C0C030A09F7"));
        Assert.Equal(new FlLiveStatus(5, true, true, 12.5, 80, "Lé"), s);
        Assert.Null(FlLiveProtocol.ParseStatus([]));
        Assert.Null(FlLiveProtocol.ParseStatus(Convert.FromHexString("F07E7F0601F7")));
        Assert.Null(FlLiveProtocol.ParseStatus(FlLiveProtocol.Request(FlLiveProtocol.Status, 1)));
    }

    [Theory]
    [InlineData("Love.flp - FL Studio 2024", true)]
    [InlineData("FL Studio 2024 - Love.flp", true)]
    [InlineData(@"C:\Music\Booth\Love\FL Studio\love.flp *", true)]
    [InlineData("Love - FL Studio 2024", true)]
    [InlineData("Love Song.flp - FL Studio 2024", false)]
    [InlineData("untitled - FL Studio 2024", false)]
    [InlineData("FL Studio 2024", null)]
    [InlineData("", null)]
    public void KnowsWhichProjectFlHasOpen(string title, bool? open) => Assert.Equal(open, FlLiveProtocol.IsOpen(title, "Love"));

    /// An FL Studio with Booth's script in it.
    sealed class FakeFl : IFlLiveLink
    {
        public event Action<byte[]>? Received;
        public TimeSpan Now;
        public bool Answers = true, Starts = true, Playing;
        public double Pos, Length = 80;
        public List<byte> Commands { get; } = [];
        public byte[]? LastReply;

        public void Send(byte[] m)
        {
            Commands.Add(m[4]);
            if (!Answers) return;
            double At() => ((m[6] << 21) | (m[7] << 14) | (m[8] << 7) | m[9]) / 1000.0;
            if (m[4] == FlLiveProtocol.Play) { Pos = At(); Playing = Starts; }
            if (m[4] == FlLiveProtocol.Seek) Pos = At();
            if (m[4] == FlLiveProtocol.Stop) Playing = false;
            LastReply = Reply(m[5]);
            Received?.Invoke(LastReply);
        }

        public void Deliver(byte[] m) => Received?.Invoke(m);

        byte[] Reply(byte seq)
        {
            var p = FlLiveProtocol.Request(0, 0, Pos)[6..10];
            var l = FlLiveProtocol.Request(0, 0, Length)[6..10];
            return [0xF0, 0x7D, 0x42, 0x54, FlLiveProtocol.Reply, seq, (byte)(Playing ? 3 : 2), .. p, .. l, 0xF7];
        }

        /// Time passes; FL goes round to the top at the end of the song.
        public void Advance(double seconds)
        {
            Now += TimeSpan.FromSeconds(seconds);
            if (Playing) Pos = (Pos + seconds) % Length;
        }
    }

    static (FakeFl, FlLiveTransport) Make()
    {
        var fl = new FakeFl();
        return (fl, new FlLiveTransport(fl, () => fl.Now));
    }

    static FlLiveEnd Run(FakeFl fl, FlLiveTransport t, double seconds)
    {
        for (var i = 0; i < seconds / 0.06; i++)
        {
            fl.Advance(0.06);
            if (t.Poll() is var end and not FlLiveEnd.None) return end;
        }
        return FlLiveEnd.None;
    }

    [Fact]
    public async Task AskSaysWhatIsOpenOrNothing()
    {
        var (fl, t) = Make();
        Assert.Equal(80, (await t.AskAsync(TimeSpan.FromSeconds(5)))!.Length);
        fl.Answers = false;
        Assert.Null(await t.AskAsync(TimeSpan.FromMilliseconds(20)));
    }

    [Fact]
    public void PlayheadFollowsFl()
    {
        var (fl, t) = Make();
        t.Play(10);
        Assert.Equal(FlLiveEnd.None, Run(fl, t, 3));
        Assert.Equal(fl.Pos, t.Position, 1);
        fl.Pos = 40;   // the singer clicked somewhere else in FL
        Run(fl, t, 0.3);
        Assert.Equal(fl.Pos, t.Position, 1);
    }

    [Fact]
    public void AnAnswerFromBeforeASeekIsIgnored()
    {
        var (fl, t) = Make();
        t.Play(10);
        Run(fl, t, 1);
        var old = fl.LastReply!;
        t.Seek(50);
        fl.Deliver(old);
        Assert.Equal(50, t.Position, 1);
    }

    [Fact]
    public void StopsAtTheEndOfTheSong()
    {
        var (fl, t) = Make();
        t.Play(78);
        Assert.Equal(FlLiveEnd.SongEnded, Run(fl, t, 5));
    }

    [Fact]
    public void NoticesStopInFl()
    {
        var (fl, t) = Make();
        t.Play(0);
        Run(fl, t, 1);
        fl.Playing = false;
        Assert.Equal(FlLiveEnd.StoppedInFl, Run(fl, t, 1));
    }

    [Fact]
    public void NoticesFlClosingAndFlNotStarting()
    {
        var (fl, t) = Make();
        t.Play(0);
        Run(fl, t, 1);
        fl.Answers = false;
        Assert.Equal(FlLiveEnd.Lost, Run(fl, t, 4));

        (fl, t) = Make();
        fl.Starts = false;
        t.Play(0);
        Assert.Equal(FlLiveEnd.NeverStarted, Run(fl, t, 4));
    }

    [Fact]
    public void StopIsSentOnce()
    {
        var (fl, t) = Make();
        t.Play(0);
        t.Stop();
        t.Stop();
        Assert.False(fl.Playing);
        Assert.Single(fl.Commands, FlLiveProtocol.Stop);
    }
}
