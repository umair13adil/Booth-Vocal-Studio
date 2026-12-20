using System.Security.Cryptography;
using System.Text;
using Booth.Core.Audio;
using Booth.Core.Model;
using Booth.Core.Music;

namespace Booth.Core.Engine;

/// Cuts a song's mix down to a short window, so an engine can render just that part while the singer
/// tries options. The whole song is rendered only when they finish.
public static class MixWindow
{
    /// The part of `b` from `start` for `length` seconds (shorter if the audio ends first).
    public static AudioBuffer Slice(AudioBuffer b, double start, double length)
    {
        var s0 = Math.Clamp((int)(start * b.SampleRate), 0, b.Length);
        var n = Math.Clamp((int)(length * b.SampleRate), 0, b.Length - s0);
        return new AudioBuffer(b.SampleRate, b.Channels.Select(c => c.AsSpan(s0, n).ToArray()).ToArray());
    }

    /// The mix from the bar line at or before `startSeconds` up to `startSeconds + lengthSeconds`: notes that
    /// play in that time, moved to the start, and the vocal and backing cut to match (written to `folder`).
    /// Returns the new mix and where it starts in the song, in seconds.
    public static (SongMix Mix, double StartSeconds) Cut(SongMix mix, double startSeconds, double lengthSeconds, string folder)
    {
        var beat = 60.0 / mix.Arrangement.ExactBpm;
        var bar = 4 * beat;
        var start = Math.Max(0, Math.Floor(Math.Max(0, startSeconds) / bar) * bar);
        var end = Math.Max(start + beat, startSeconds + lengthSeconds);
        double ws = start / beat, we = end / beat;
        var lanes = mix.Lanes.Select(l => l with { Notes = Notes(l.Notes, ws, we, l.Role.IsDrum()) }).ToList();
        Directory.CreateDirectory(folder);
        var vocal = CutAudio(mix.VocalFile, mix.VocalOffsetSeconds, start, end, folder, "vocal");
        var backing = CutAudio(mix.BackingFile, mix.VocalOffsetSeconds, start, end, folder, "backing");
        var cut = mix with
        {
            Lanes = lanes,
            VocalFile = vocal,
            BackingFile = backing,
            VocalOffsetSeconds = Math.Max(0, mix.VocalOffsetSeconds - start),
            LengthBeats = we - ws,
        };
        return (cut, start);
    }

    /// Notes that sound between beats `ws` and `we`, moved so `ws` is the first beat. Held notes that started
    /// earlier are trimmed to start at `ws`; drum hits only count if they start inside the window.
    public static List<NoteEvent> Notes(IReadOnlyList<NoteEvent> notes, double ws, double we, bool drums)
    {
        var o = new List<NoteEvent>();
        foreach (var n in notes)
        {
            var s = n.StartBeats;
            var e = s + n.Length;
            if (drums ? s < ws || s >= we : e <= ws || s >= we) continue;
            var ns = Math.Max(s, ws);
            var ne = drums ? e : Math.Min(e, we);
            var x = ns - ws;
            var b = (int)Math.Floor(x / 4);
            o.Add(new NoteEvent(b + 1, x - b * 4 + 1, n.Note, n.Velocity, Math.Max(0.01, ne - ns)));
        }
        return o;
    }

    /// The part of an audio file placed at `offset` in the song that plays between `start` and `end`.
    /// Cut files are named for what they hold, so the same cut is made once.
    static string? CutAudio(string? file, double offset, double start, double end, string folder, string name)
    {
        if (file is null || !File.Exists(file)) return null;
        var from = Math.Max(0, start - offset);
        var to = end - offset;
        if (to <= from) return null;
        var id = Hash($"{Path.GetFullPath(file)}|{File.GetLastWriteTimeUtc(file).Ticks}|{from:0.000}|{to:0.000}");
        var output = Path.Combine(folder, $"{name}-{id}.wav");
        if (File.Exists(output)) return output;
        var cut = Slice(WavFile.Read(file), from, to - from);
        if (cut.Length == 0) return null;
        WavFile.Write(output, cut, 24);
        return output;
    }

    public static string Hash(string text) => Hash(Encoding.UTF8.GetBytes(text));
    public static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data))[..16].ToLowerInvariant();
}
