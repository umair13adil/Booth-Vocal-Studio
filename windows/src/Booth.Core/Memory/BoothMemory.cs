using System.Text.Json;
using System.Text.Json.Serialization;
using Booth.Core.Model;

namespace Booth.Core.Memory;

/// What Booth remembers about the singer. The songs themselves are the memory: Booth reads them again each time, so changing or
/// deleting a song changes what it remembers. Only the singer's switches and how their voice measured are kept here,
/// in memory.json next to Booth's settings. Never any audio or lyrics.
public sealed class BoothMemory
{
    public bool On { get; set; } = true;
    /// Whether Ask Booth may pass a few of these habits to a cloud AI. Off until the singer turns it on.
    public bool ShareWithCloud { get; set; }
    /// The things the singer doesn't want remembered.
    public HashSet<TasteField> Off { get; set; } = [];
    /// Songs Booth doesn't learn from.
    public HashSet<Guid> Ignored { get; set; } = [];
    /// Song → how the singer sang it.
    public Dictionary<Guid, VoiceFacts> Voices { get; set; } = [];

    [JsonIgnore] public string? File { get; private set; }
    [JsonIgnore] public IReadOnlyList<SongFacts> Facts { get; private set; } = [];

    public static BoothMemory Load(string file)
    {
        BoothMemory? m = null;
        try { if (System.IO.File.Exists(file)) m = JsonSerializer.Deserialize<BoothMemory>(System.IO.File.ReadAllText(file), Library.Json); }
        catch (Exception e) when (e is JsonException or IOException)
        {
            // Unreadable: the singer may have switched it off, so stay off rather than start remembering again.
            m = new BoothMemory { On = false };
        }
        m ??= new BoothMemory();
        (m.Off, m.Ignored, m.Voices) = (m.Off ?? [], m.Ignored ?? [], m.Voices ?? []);
        m.File = file;
        return m;
    }

    public void Save()
    {
        if (File is not { } f) return;
        Directory.CreateDirectory(Path.GetDirectoryName(f)!);
        System.IO.File.WriteAllText(f + ".tmp", JsonSerializer.Serialize(this, Library.Json));
        System.IO.File.Move(f + ".tmp", f, overwrite: true);
    }

    /// Reads the songs again. `songs` in any order.
    public void Learn(IEnumerable<Song> songs) =>
        Facts = songs.Where(s => !Ignored.Contains(s.Id)).OrderByDescending(s => s.Created)
            .Select(s => SongFacts.Of(s, Voices.GetValueOrDefault(s.Id))).OfType<SongFacts>().ToList();

    /// The singer's habits, leaving out one song: a song shouldn't be its own evidence.
    public Taste TasteFor(Song? song = null) =>
        !On || song?.StartedFresh == true ? Taste.None : new Taste(Facts.Where(f => f.Id != song?.Id), Off);

    /// Everything Booth has worked out, switched on or not, for the page that shows it.
    public Taste Everything => new(Facts, []);

    /// Forgets all of it: the songs made so far no longer teach Booth anything. The songs themselves stay.
    public void Forget(IEnumerable<Song> songs)
    {
        foreach (var s in songs) Ignored.Add(s.Id);
        Voices.Clear();
        Facts = [];
        Save();
    }

    public void SetIgnored(Song song, bool ignored)
    {
        if (ignored) { Ignored.Add(song.Id); Voices.Remove(song.Id); }
        else Ignored.Remove(song.Id);
        Save();
    }

    /// A deleted song leaves nothing behind.
    public void Drop(Guid song)
    {
        if (Voices.Remove(song) | Ignored.Remove(song)) Save();
    }

    /// The take whose singing Booth hasn't measured yet, or null when there's nothing to do.
    public string? Unheard(Song s) =>
        On && !Off.Contains(TasteField.Voice) && !Ignored.Contains(s.Id) && !s.IsQuick && s.CurrentTake?.File is { } f && System.IO.File.Exists(f)
        && Voices.GetValueOrDefault(s.Id)?.Take != Path.GetFileName(f) ? f : null;
}
