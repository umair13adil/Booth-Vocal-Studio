using Booth.Core.Audio;
using Booth.Core.Model;
using Booth.Core.Music;

namespace Booth.Core;

/// "Fit to my voice": which notes of a song are out of the singer's reach, and moving the song to a better key.
public sealed partial class Producer
{
    /// The notes of the take that's in the song, in the key it was sung in. Null when there's too little singing.
    public SungTune? TuneOfTake(Song song, Take take)
    {
        if (take.File is not { } f || !File.Exists(f)) return null;
        return Tune(song, VocalAnalyzer.Analyze(f), take.Key ?? song.Arrangement.Key, $"Take {take.Number}", song.VocalOffsetSeconds);
    }

    /// The notes of a try-out sung over the band from `startSeconds` of the song.
    public SungTune? TuneOfTryout(Song song, string file, double startSeconds) =>
        Tune(song, VocalAnalyzer.Analyze(file), song.Arrangement.Key, "Your try-out", startSeconds);

    static SungTune? Tune(Song song, VocalAnalysis heard, MusicalKey key, string source, double startSeconds)
    {
        var a = song.Arrangement;
        return SungNotes.Tune(heard, key, source, t =>
        {
            var bar = (int)Math.Floor((startSeconds + t) / a.BarSeconds) + 1;
            return a.Sections.FirstOrDefault(s => bar >= s.StartBar && bar < s.EndBar)?.Name;
        });
    }

    /// True when the take in the song was sung in another key than the song is in now, so the two can't play together.
    public static bool TakeOutOfKey(Song song) =>
        song.Guide is null && song.CurrentTake is { Key: { } k } t && k != song.Arrangement.Key &&
        // A version already made with this take in this key was the singer's choice.
        !(song.Current is { } v && v.Take == t.Number && v.Arrangement.Key == song.Arrangement.Key);

    /// Moves the song to another key and renders what the singer records to. The band stays as built: same chords, parts,
    /// sounds and levels, only higher or lower. Takes are kept, and remember the key they were sung in.
    public async Task SetKeyAsync(Song song, MusicalKey key, CancellationToken ct = default)
    {
        var before = song.Arrangement;
        if (before.Key == key) return;
        song.Arrangement = before with { Key = key };
        try { await RenderGuideAsync(song, ct); }
        catch
        {
            song.Arrangement = before;   // the guide on disk is still the old key's
            // The DAW project may already hold the new key: write the song back.
            try { await SyncSongAsync(song, CancellationToken.None); } catch (Exception e) when (e is IOException or InvalidOperationException) { }
            throw;
        }
        MarkTakes(song, before.Key);
        // "Lo-fi in A minor" would now be wrong. A name the singer chose is never touched.
        if (song.AutoNamed && song.Title.Contains(before.Key.LongName)) ImproveName(song, song.Title.Replace(before.Key.LongName, key.LongName));
        Log.Step("song_key", $"{before.Key.LongName} → {key.LongName}");
        Library.Save(song);
        if (song.Versions.Count > 0) await SyncSongAsync(song, ct);
        LastSummary = $"Your song is in {key.LongName} now. Same band, same chord changes.";
    }

    /// Rendering the guide leaves the guide in the DAW project: the click, and no vocal. This puts back what Open in FL Studio
    /// and live play should have: the song once it has a version (without a take that's in another key), or else the guide.
    Task SyncSongAsync(Song song, CancellationToken ct) =>
        Engine.SyncAsync(song, song.Versions.Count > 0 ? Mix(song, vocal: !TakeOutOfKey(song)) : Mix(song, vocal: false, forGuide: true), Log, ct);

    static void MarkTakes(Song song, MusicalKey key)
    {
        foreach (var t in song.Takes) t.Key ??= key;
    }

    /// Going back to a version in another key: the take it was made with comes back too, because the current one won't fit.
    static void FollowKey(Song song, SongVersion v)
    {
        if (v.Arrangement.Key == song.Arrangement.Key || !song.Takes.Any(t => t.Key is not null)) return;
        MarkTakes(song, song.Arrangement.Key);
        if (song.CurrentTake?.Key != v.Arrangement.Key && v.Take is { } n && song.Takes.Any(t => t.Number == n)) song.ChosenTake = n;
    }
}
