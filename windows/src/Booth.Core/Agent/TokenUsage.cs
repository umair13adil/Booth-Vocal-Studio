using System.Text.Json;
using System.Text.Json.Serialization;

namespace Booth.Core.Agent;

/// Tokens one Ask Booth request used, summed over every model call it made.
public sealed record TokenUse(long Input, long Output, long CacheRead = 0, long CacheWrite = 0)
{
    public static readonly TokenUse Zero = new(0, 0);
    [JsonIgnore] public long Total => Input + Output + CacheRead + CacheWrite;
    public static TokenUse operator +(TokenUse a, TokenUse b) =>
        new(a.Input + b.Input, a.Output + b.Output, a.CacheRead + b.CacheRead, a.CacheWrite + b.CacheWrite);

    /// "12.4k", "830", "1.2M".
    public static string Short(long n) => n switch
    {
        >= 1_000_000 => $"{n / 1_000_000.0:0.#}M",
        >= 10_000 => $"{n / 1000.0:0}k",
        >= 1_000 => $"{n / 1000.0:0.#}k",
        _ => $"{n}",
    };
}

/// US dollars per million tokens.
public sealed record Price(double Input, double Output, double CacheRead, double CacheWrite);

/// List prices for the models Booth knows. Other providers and models are counted in tokens only.
public static class Pricing
{
    static readonly (string Prefix, Price Price)[] Claude =
    [
        ("claude-opus-5-5", new(4, 20, 0.20, 5)),
        ("claude-opus-5", new(5, 25, 0.50, 6.25)),
        ("claude-opus-4", new(5, 25, 0.50, 6.25)),
        ("claude-sonnet-5", new(2, 10, 0.10, 2.5)),
        ("claude-sonnet-4", new(3, 15, 0.30, 3.75)),
        ("claude-haiku-5", new(0.10, 0.50, 0.01, 0.125)),
        ("claude-haiku-4", new(1, 5, 0.10, 1.25)),
        ("claude-fable-5-2", new(8, 40, 0.20, 10)),
        ("claude-fable-5", new(10, 50, 1, 12.5)),
    ];

    public static Price? For(string providerId, string model)
    {
        if (providerId != "anthropic") return null;
        var m = string.IsNullOrWhiteSpace(model) ? BoothAgent.Model : model.Trim().ToLowerInvariant();
        foreach (var (prefix, price) in Claude) if (m.StartsWith(prefix)) return price;
        return null;
    }

    public static double? Cost(TokenUse u, Price? p) => p is null ? null
        : (u.Input * p.Input + u.Output * p.Output + u.CacheRead * p.CacheRead + u.CacheWrite * p.CacheWrite) / 1_000_000;

    public static string Money(double? usd) => usd switch
    {
        null => "",
        < 0.01 => "<$0.01",
        _ => $"${usd:0.00}",
    };
}

/// One Ask Booth request, as kept in the usage log.
public sealed class UsageEntry
{
    public DateTime At { get; set; } = DateTime.Now;
    public Guid SongId { get; set; }
    public string Song { get; set; } = "";
    public string Provider { get; set; } = "";
    public string Model { get; set; } = "";
    public string Prompt { get; set; } = "";
    public long Input { get; set; }
    public long Output { get; set; }
    public long CacheRead { get; set; }
    public long CacheWrite { get; set; }
    public int Calls { get; set; }
    public double? Cost { get; set; }
    /// Version the song was at before the ask, to spot a repeated question on an unchanged song.
    public int SongVersion { get; set; }
    [JsonIgnore] public TokenUse Use => new(Input, Output, CacheRead, CacheWrite);
}

/// How much Ask Booth may spend, set in Settings.
public sealed record Budget(long MonthlyTokens = 300_000, long ConfirmAbove = 40_000, bool HardStop = true);

/// Every Ask Booth request with the tokens it used, in a JSON file next to the settings.
public sealed class UsageLedger
{
    public List<UsageEntry> Entries { get; set; } = [];
    [JsonIgnore] public string? Path { get; private set; }

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static UsageLedger Load(string path)
    {
        UsageLedger ledger = new();
        try
        {
            if (File.Exists(path)) ledger = JsonSerializer.Deserialize<UsageLedger>(File.ReadAllText(path), Json) ?? new();
        }
        catch (JsonException) { }
        ledger.Path = path;
        return ledger;
    }

    public void Add(UsageEntry e)
    {
        Entries.Add(e);
        // A year is plenty for the meter; keep the file small.
        Entries.RemoveAll(x => x.At < DateTime.Now.AddYears(-1));
        Save();
    }

    public void Save()
    {
        if (Path is null) return;
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        File.WriteAllText(Path, JsonSerializer.Serialize(this, Json));
    }

    public void Clear() { Entries.Clear(); Save(); }

    static TokenUse Sum(IEnumerable<UsageEntry> es) => es.Aggregate(TokenUse.Zero, (a, e) => a + e.Use);
    static double? Money(IEnumerable<UsageEntry> es)
    {
        var list = es.ToList();
        return list.Any(e => e.Cost is not null) ? list.Sum(e => e.Cost ?? 0) : null;
    }

    IEnumerable<UsageEntry> InMonth(DateTime now) => Entries.Where(e => e.At.Year == now.Year && e.At.Month == now.Month);
    public TokenUse Month(DateTime now) => Sum(InMonth(now));
    public double? MonthCost(DateTime now) => Money(InMonth(now));
    public int MonthAsks(DateTime now) => InMonth(now).Count();
    public TokenUse ForSong(Guid id) => Sum(Entries.Where(e => e.SongId == id));
    public double? SongCost(Guid id) => Money(Entries.Where(e => e.SongId == id));
    public UsageEntry? LastFor(Guid id) => Entries.LastOrDefault(e => e.SongId == id);
    public long Left(Budget b, DateTime now) => Math.Max(0, b.MonthlyTokens - Month(now).Total);
}
