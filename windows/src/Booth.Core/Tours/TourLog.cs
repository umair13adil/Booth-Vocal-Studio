using System.Text.Json;

namespace Booth.Core.Tours;

/// Which walkthroughs this singer has seen, in %APPDATA%\Booth\tours.json.
public sealed class TourLog(string file)
{
    sealed class Saved
    {
        public bool Off { get; set; }
        public List<string> Seen { get; set; } = [];
    }

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    readonly HashSet<string> seen = [];

    public bool Off { get; private set; }

    public static TourLog Load(string file)
    {
        var log = new TourLog(file);
        try
        {
            if (File.Exists(file) && JsonSerializer.Deserialize<Saved>(File.ReadAllText(file)) is { } s)
            {
                log.Off = s.Off;
                log.seen.UnionWith(s.Seen ?? []);
            }
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { }   // start over: the worst case is seeing one again
        return log;
    }

    public bool ShouldPlay(string id) => !Off && !seen.Contains(id);
    public void MarkSeen(string id) { if (seen.Add(id)) Save(); }
    public void SetOff(bool off) { Off = off; Save(); }
    /// Every walkthrough plays again on the next first use.
    public void Forget() { seen.Clear(); Off = false; Save(); }

    void Save()
    {
        try
        {
            if (Path.GetDirectoryName(file) is { Length: > 0 } dir) Directory.CreateDirectory(dir);
            File.WriteAllText(file, JsonSerializer.Serialize(new Saved { Off = Off, Seen = [.. seen.Order()] }, Json));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // never stop the singer over this
    }
}
