using Booth.Core.Model;

namespace Booth.Core.Tests;

public class SetupTests
{
    [Theory]
    [InlineData(null, false, false, true)]    // a new computer
    [InlineData(null, true, false, false)]    // updated from a Booth without the assistant
    [InlineData(null, false, true, false)]    // songs but settings never saved
    [InlineData(false, true, false, true)]    // closed halfway
    [InlineData(false, true, true, true)]
    [InlineData(true, true, false, false)]    // finished or skipped
    public void OpensByItselfOnlyForNewSingers(bool? done, bool hadSettings, bool hasSongs, bool opens) =>
        Assert.Equal(opens, SetupInfo.ShouldOpen(done, hadSettings, hasSongs));

    [Theory]
    [InlineData("Sound", SetupStep.Sound)]
    [InlineData(null, SetupStep.Welcome)]
    [InlineData("SomethingNewer", SetupStep.Welcome)]
    [InlineData("42", SetupStep.Welcome)]
    public void CarriesOnWhereItStopped(string? saved, SetupStep step) => Assert.Equal(step, SetupInfo.Resume(saved));

    static MicCheck Fed(float peak, int frames)
    {
        var m = new MicCheck();
        for (var i = 0; i < frames; i++) m.Feed(peak);
        return m;
    }

    [Theory]
    [InlineData(0f, 100, MicState.NoSignal)]
    [InlineData(0f, 10, MicState.Listening)]
    [InlineData(0.004f, 200, MicState.Listening)]   // room noise: the mic works, nobody is singing
    [InlineData(0.05f, 100, MicState.Quiet)]
    [InlineData(0.4f, 30, MicState.Good)]
    [InlineData(1f, 5, MicState.TooLoud)]
    public void JudgesTheMic(float peak, int frames, MicState state) => Assert.Equal(state, Fed(peak, frames).State);

    [Fact]
    public void StaysPassedAfterTheSingerStopsAndClearsForAnotherMic()
    {
        var m = Fed(0.4f, 30);
        for (var i = 0; i < 40; i++) m.Feed(0.003f);
        Assert.Equal(MicState.Good, m.State);
        m.Reset();
        Assert.False(m.Passed);
        Assert.Equal(MicState.Listening, m.State);
    }

    [Fact]
    public void ClippingClearsOnceTheSingerBacksOff()
    {
        var m = Fed(1f, 3);
        for (var i = 0; i < 60; i++) m.Feed(0.4f);
        Assert.Equal(MicState.Good, m.State);
    }

    [Fact]
    public void TestSoundIsAudibleAndNotLoud()
    {
        var b = SetupInfo.TestSound();
        Assert.InRange(b.Seconds, 2, 3);
        Assert.InRange(b.Peak(), 0.2f, 0.3f);
        Assert.True(Math.Abs(b.Channels[0][^1]) < 0.001);
    }
}
