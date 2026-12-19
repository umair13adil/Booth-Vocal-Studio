using Booth.Core.Audio;
using Booth.Core.Model;

namespace Booth.Core.Tests;

public class AudioTests
{
    static AudioBuffer Sine(double hz, double seconds, int rate = 48000, float amp = 0.3f)
    {
        var n = (int)(seconds * rate);
        var s = new float[n];
        for (var i = 0; i < n; i++) s[i] = amp * MathF.Sin((float)(2 * Math.PI * hz * i / rate));
        return new AudioBuffer(rate, [s]);
    }

    [Theory]
    [InlineData(16)]
    [InlineData(24)]
    [InlineData(32)]
    public void WavRoundTrip(int bits)
    {
        var path = Path.Combine(Path.GetTempPath(), $"booth-{Guid.NewGuid():N}.wav");
        try
        {
            var a = Sine(440, 0.5);
            WavFile.Write(path, a, bits);
            var b = WavFile.Read(path);
            Assert.Equal(48000, b.SampleRate);
            Assert.Equal(a.Length, b.Length);
            Assert.Equal(0.5, WavFile.DurationSeconds(path), 3);
            for (var i = 0; i < a.Length; i += 97) Assert.Equal(a.Channels[0][i], b.Channels[0][i], bits == 16 ? 1e-4 : 1e-6);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void EveryVocalPresetGivesCleanStereo()
    {
        var take = Sine(220, 1.0);
        foreach (var preset in VocalSound.Presets)
        {
            var output = VocalChain.Process(take, preset, new VocalChain.Options(90));
            Assert.Equal(2, output.Channels.Length);
            Assert.True(output.Length > take.Length, "room for the echo and reverb tail");
            Assert.All(output.Channels, ch => Assert.All(ch, v => Assert.True(float.IsFinite(v))));
            Assert.InRange(output.Peak(), 0.05f, 0.95f);
        }
    }

    [Fact]
    public void EchoAddsRepeatsAQuarterNoteLater()
    {
        var rate = 48000;
        var click = new float[rate * 2];
        for (var i = 0; i < 200; i++) click[i] = 0.8f;
        var dry = VocalChain.Process(new AudioBuffer(rate, [click]), new VocalSound("d", 0.5, 0, 0, 0), new VocalChain.Options(120, RumbleFilter: false));
        var wet = VocalChain.Process(new AudioBuffer(rate, [click]), new VocalSound("w", 0.5, 0, 1, 0), new VocalChain.Options(120, RumbleFilter: false));
        float Energy(AudioBuffer b, int from, int to) => b.Channels.Sum(c => c.Skip(from).Take(to - from).Sum(v => v * v));
        var q = rate / 2;   // a quarter note at 120 BPM
        Assert.True(Energy(wet, q - 2000, q + 4000) > 10 * Energy(dry, q - 2000, q + 4000) + 1e-6);
    }

    [Theory]
    [InlineData("gentle")]
    [InlineData("loud")]
    [InlineData("warm")]
    public void MasteringPeaksAtMinusOneDb(string style)
    {
        var mix = Sine(110, 1.0, amp: 0.1f);
        var m = Mastering.Process(new AudioBuffer(mix.SampleRate, [mix.Channels[0], (float[])mix.Channels[0].Clone()]), style);
        Assert.Equal(Math.Pow(10, -1 / 20.0), m.Peak(), 3);
    }
}
