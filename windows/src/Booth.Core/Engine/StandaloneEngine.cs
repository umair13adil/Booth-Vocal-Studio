using Booth.Core.Audio;
using Booth.Core.Model;

namespace Booth.Core.Engine;

/// Booth's own engine, for Quick Vocal: mixes a beat and the singer's vocal into a WAV with no music program installed.
/// It has no instruments, so it can't play a band Booth wrote; those songs need FL Studio or Ardour.
public sealed class StandaloneEngine : IStudioEngine
{
    readonly Dictionary<Guid, SongMix> mixes = [];

    public string Id => "standalone";
    public string DisplayName => "Booth";
    public EngineFeatures Features { get; } = new(LiveTransport: false, LoadsPlugins: false, HeadlessRender: true, "Mixes a beat and a vocal. No instruments.");

    public Task<EngineCheck> CheckAsync(CancellationToken ct = default) => Task.FromResult(new EngineCheck(true, "Ready", []));

    /// There is no project file: the song's folder is all there is. Returns the session's name.
    public Task<string> SyncAsync(Song song, SongMix mix, IStepLog log, CancellationToken ct = default)
    {
        if (mix.Lanes.Any(l => !l.Muted && l.Notes.Count > 0))
            throw new InvalidOperationException("Quick Vocal mixes your voice with a beat. This song has a band Booth wrote, so open it with FL Studio or Ardour.");
        mixes[song.Id] = mix;
        return Task.FromResult(song.SessionName);
    }

    public Task<string> RenderAsync(Song song, string outputWav, IStepLog log, CancellationToken ct = default) => Task.Run(() =>
    {
        if (!mixes.TryGetValue(song.Id, out var mix)) throw new InvalidOperationException("Nothing to mix yet.");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputWav))!);
        // Float, because beat and vocal together can go over full scale. Mastering brings them back down.
        WavFile.Write(outputWav, Mixdown(mix, ct), 32);
        log.Step("mixdown", Path.GetFileName(outputWav));
        return outputWav;
    }, ct);

    /// Beat and vocal together, from the start of the song to the end of the beat, or of the voice when that rings on longer.
    static AudioBuffer Mixdown(SongMix mix, CancellationToken ct)
    {
        var (beat, vocal) = Parts(mix, ct);
        if (beat is null) return vocal!;
        if (vocal is not null)
            for (var c = 0; c < 2; c++)
                for (var i = 0; i < beat.Length; i++) beat.Channels[c][i] += vocal.Channels[c][i];
        return beat;
    }

    /// The two parts of the mix, equally long and at the level they have in it: added up, they are the mix.
    public static (AudioBuffer? Beat, AudioBuffer? Vocal) Parts(SongMix mix, CancellationToken ct = default)
    {
        var backing = Load(mix.BackingFile, mix.BackingMuted);
        var vocal = Load(mix.VocalFile, mix.VocalMuted);
        if (backing is null && vocal is null) throw new InvalidOperationException("There is nothing to mix: add a beat or record a take.");
        // The beat stays as it came, as long as it has a full-quality rate.
        var rate = backing is { SampleRate: >= 44100 } ? backing.SampleRate : 48000;
        if (backing is not null) backing = Resampler.To(backing, rate);
        ct.ThrowIfCancellationRequested();
        if (vocal is not null) vocal = Resampler.To(vocal, rate);

        var at = Math.Max(0, (int)Math.Round(mix.VocalOffsetSeconds * rate));
        var length = at + Math.Max(backing?.Length ?? 0, vocal is null ? 0 : LastSound(vocal));
        // The vocal's level is already in its file (see Producer.ProcessedVocal).
        return (Place(backing, rate, at, length, (float)Math.Pow(10, mix.BackingLevelDb / 20)), Place(vocal, rate, at, length, 1));
    }

    static AudioBuffer? Place(AudioBuffer? sound, int rate, int at, int length, float gain)
    {
        if (sound is null) return null;
        var output = AudioBuffer.Silence(rate, 2, length);
        for (var c = 0; c < 2; c++)
        {
            var from = sound.Channels[Math.Min(c, sound.Channels.Length - 1)];
            var to = output.Channels[c];
            for (var i = 0; i < from.Length && at + i < to.Length; i++) to[at + i] = from[i] * gain;
        }
        return output;
    }

    static AudioBuffer? Load(string? file, bool muted) => muted || file is null || !File.Exists(file) ? null : WavFile.Read(file);

    /// Where the sound stops being audible (-60 dB): takes end with the mic still open.
    static int LastSound(AudioBuffer b) => b.Channels.Max(c => Array.FindLastIndex(c, v => MathF.Abs(v) > 0.001f)) + 1;

    public Task OpenInDawAsync(Song song, CancellationToken ct = default) =>
        throw new InvalidOperationException("Quick Vocal has no music program to open.");

    public Task<IReadOnlyList<InstrumentChoice>> InstrumentsAsync(LaneRole role, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<InstrumentChoice>>([]);
}
