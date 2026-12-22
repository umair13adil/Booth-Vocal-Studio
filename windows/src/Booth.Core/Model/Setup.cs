using Booth.Core.Audio;

namespace Booth.Core.Model;

/// The pages of the setup assistant a new singer sees the first time Booth opens.
public enum SetupStep { Welcome, Studio, Sound, Ask, Ready }

public static class SetupInfo
{
    public static readonly SetupStep[] All = Enum.GetValues<SetupStep>();

    /// Whether to open the assistant by itself. Only a computer that never had Booth gets it: `done` is null in settings
    /// written before the assistant existed, and those singers (or anyone with songs) already work without it.
    /// false means it was started and Booth was closed halfway, so it carries on.
    public static bool ShouldOpen(bool? done, bool hadSettings, bool hasSongs) =>
        done is { } d ? !d : !hadSettings && !hasSongs;

    /// The page to carry on from. Anything unreadable starts at the beginning.
    public static SetupStep Resume(string? saved) =>
        Enum.TryParse<SetupStep>(saved, out var s) && Enum.IsDefined(s) ? s : SetupStep.Welcome;

    /// A short, soft phrase for "can you hear this?": three notes that stay on as a chord.
    public static AudioBuffer TestSound(int rate = 48000)
    {
        var buf = AudioBuffer.Silence(rate, 2, (int)(rate * 2.6));
        double[] notes = [220, 261.63, 329.63];
        for (var n = 0; n < notes.Length; n++)
        {
            var start = (int)(rate * 0.28 * n);
            for (var i = start; i < buf.Length; i++)
            {
                var t = (i - start) / (double)rate;
                var env = Math.Min(1, t / 0.01) * Math.Exp(-t * 1.6) * Math.Min(1, (buf.Length - i) / (rate * 0.1));
                var w = 2 * Math.PI * notes[n] * t;
                var v = (float)(env * (Math.Sin(w) + 0.35 * Math.Sin(2 * w) + 0.12 * Math.Sin(3 * w)));
                buf.Channels[0][i] += v;
                buf.Channels[1][i] += v;
            }
        }
        buf.NormalizePeak(-12);
        return buf;
    }
}

public enum MicState { Listening, NoSignal, Quiet, Good, TooLoud }

/// Judges the microphone from its peaks (0..1, one every 30 ms or so) while the singer tries it.
public sealed class MicCheck
{
    const int GoodFrames = 20, SilentFrames = 70, RecentFrames = 40;
    int good, loud, silent;
    float recent;

    /// Heard clearly for long enough. Stays true: the singer stops singing to press Continue.
    public bool Passed => good >= GoodFrames;

    public MicState State { get; private set; } = MicState.Listening;

    public void Feed(float peak)
    {
        // An open mic always has a little noise. Exact silence means it is muted or Windows is keeping it from Booth.
        silent = peak < 0.0002f ? silent + 1 : 0;
        // Clipping stays on screen for about a second, long enough to read.
        loud = peak >= 0.98f ? RecentFrames : Math.Max(0, loud - 1);
        if (peak is > 0.1f and < 0.98f) good++;
        recent = Math.Max(peak, recent * 0.95f);
        State = loud > 0 ? MicState.TooLoud
            : silent >= SilentFrames ? MicState.NoSignal
            : Passed ? MicState.Good
            : recent is > 0.02f and < 0.1f ? MicState.Quiet
            : MicState.Listening;
    }

    public void Reset()
    {
        good = loud = silent = 0;
        recent = 0;
        State = MicState.Listening;
    }
}
