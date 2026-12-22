using Booth.Core.Jam;
using Booth.Core.Memory;
using Booth.Core.Model;
using Booth.Core.Music;

namespace Booth.Core;

public sealed partial class Producer
{
    /// The kept bars become a normal Booth song: the jam's key, tempo, chords and sections, the band built
    /// around the vocal, synced to the engine and rendered as v1 "live jam".
    public async Task<Song> KeepJamAsync(JamTake take, int start, int length, string title, CancellationToken ct = default)
    {
        var key = take.Key ?? throw new InvalidOperationException("Sing a little longer so Booth can find your key.");
        var setup = take.Setup;
        var kept = take.Range(start, length);
        Directory.CreateDirectory(LibraryRoot);
        var (songTitle, auto) = NameFor(title, () => $"Jam in {key.LongName}");
        var name = Library.Slug(songTitle, LibraryRoot);
        var a = Arrangement.For(setup.Genre, key, setup.Bpm) with
        {
            Sections = JamReview.Sections(kept),
            CustomChords = kept.Select(b => b.Chord ?? new Chord(0, key.Minor ? Quality.Min : Quality.Maj)).ToList(),
            Strings = kept.Any(b => b.Energy >= 3),
        };
        var song = new Song
        {
            Title = songTitle,
            AutoNamed = auto,
            Vibe = $"Live jam in {key.LongName}",
            Folder = Path.Combine(LibraryRoot, name),
            SessionName = name,
            Engine = Engine.Id,
            Arrangement = a,
            StartedAs = "jam",
            Vocal = SongFacts.StockVocal(setup.Genre),
            BandBuilt = true,
        };
        StartVocal(song);
        song.Lanes.Add(new Lane { Role = LaneRole.Vocal, Sound = "Jam take" });
        song.Lanes.Add(new Lane { Role = LaneRole.Keys, Sound = setup.Genre.KeysSound(), LevelDb = -6 });
        song.Lanes.Add(new Lane { Role = LaneRole.Bass, Sound = "Warm sub", LevelDb = -7 });
        song.Lanes.Add(new Lane { Role = LaneRole.Drums, Sound = a.Kit.Name(), LevelDb = -5 });
        if (a.Strings) song.Lanes.Add(new Lane { Role = LaneRole.Pad, Sound = "Soft strings", LevelDb = -12 });
        Directory.CreateDirectory(song.Folder);

        var vocal = Path.Combine(song.Folder, "Takes", "Jam vocal.wav");
        Directory.CreateDirectory(Path.GetDirectoryName(vocal)!);
        take.WriteVocal(start, length, vocal);
        var t = AddTake(song, vocal, "Live jam");
        t.InKey = (int)Math.Round(100 * (kept.Count == 0 ? 0 : kept.Average(b => b.Sung.InKey)));
        Log.Step("live_jam", $"{key.LongName} · {setup.Bpm} BPM · bars {start}–{start + length - 1} · {string.Join(" ", a.CustomChords!.Take(8).Select(c => c.NameIn(key)))}");
        LastSummary = $"Kept {length} bars of your jam in {key.LongName}: your vocal, with the band playing the chords it found for you.";
        await CommitVersionAsync(song, "live jam", ct);
        Library.Save(song);
        return song;
    }
}
