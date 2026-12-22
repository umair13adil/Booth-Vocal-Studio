using Booth.Core.Audio;
using Booth.Core.Ideas;
using Booth.Core.Model;
using Booth.Core.Music;

namespace Booth.Core.Memory;

/// The things Booth can remember, each with its own switch.
[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter))]
public enum TasteField { Start, Genre, Tempo, Key, Strings, Mood, Production, Drums, Vocal, Tuning, Steps, Master, Voice }

/// Something the singer usually does, and how many of their songs say so.
public sealed record Learned<T>(T Value, double Share, int Songs, int Of)
{
    public string Why => Songs == Of ? $"your last {Of} songs" : $"{Songs} of your last {Of} songs";
}

/// One line on the "What Booth remembers" page.
public sealed record TasteLine(TasteField Field, string Title, string Value, string Why);

/// The singer's leanings for the three ideas: how often each answer comes back, 0..1, held back while there are few songs.
public sealed record IdeaTaste(IReadOnlyDictionary<Genre, double> Genres, IReadOnlyDictionary<Feel, double> Feels, IReadOnlyDictionary<Production, double> Types,
    IReadOnlyDictionary<string, double> Chords, IReadOnlyDictionary<string, double> Keys)
{
    /// The answers Booth filled in on the ideas screen, so a card can say "like your past songs" instead of "what you asked for".
    public IdeaChoices? Usual { get; init; }
    public bool Empty => Genres.Count + Feels.Count + Types.Count + Chords.Count + Keys.Count == 0;
}

/// How this singer usually works, worked out from their songs. Plain counting: no AI, and nothing leaves the computer.
/// Recent songs count more, finished songs count more, and Booth says nothing until at least two songs agree.
public sealed class Taste
{
    const double Fade = 0.88;        // each older song counts a little less
    const int Window = 30;           // songs looked at
    const double Untouched = 0.5;    // a sound nobody changed says half as much
    public static readonly Taste None = new([], []);

    readonly List<(SongFacts F, double W)> songs;
    readonly HashSet<TasteField> off;

    /// `facts` newest first.
    public Taste(IEnumerable<SongFacts> facts, IEnumerable<TasteField> off)
    {
        songs = facts.Take(Window).Select((f, i) => (f, f.Weight * Math.Pow(Fade, i))).ToList();
        this.off = [.. off];
    }

    public int Songs => songs.Count;
    bool Uses(TasteField f) => songs.Count > 0 && !off.Contains(f);

    // ---------- counting ----------

    /// The most common answer, when at least `least` songs gave it and they are at least `share` of what counts.
    static Learned<T>? Vote<T>(IEnumerable<(T Value, double W)> votes, int least = 2, double share = 0.5) where T : notnull
    {
        var all = votes.ToList();
        if (all.Count < least) return null;
        var total = all.Sum(v => v.W);
        // Groups keep their first (newest) song first, so a tie goes to what the singer did last.
        var top = all.GroupBy(v => v.Value).Select(g => (g.Key, W: g.Sum(v => v.W), N: g.Count())).MaxBy(g => g.W);
        return top.N >= least && top.W / total >= share - 1e-9 ? new(top.Key, top.W / total, top.N, all.Count) : null;
    }

    IEnumerable<(T, double)> All<T>(Func<SongFacts, T?> of) where T : struct => songs.Where(s => of(s.F) is not null).Select(s => (of(s.F)!.Value, s.W));
    IEnumerable<(T, double)> Each<T>(Func<SongFacts, T?> of) where T : class => songs.Where(s => of(s.F) is not null).Select(s => (of(s.F)!, s.W));
    IEnumerable<(SongFacts F, double W)> In(Genre? g) => songs.Where(s => g is null || s.F.Genre == g);

    static Dictionary<T, double> Shares<T>(IEnumerable<(T Value, double W)> votes) where T : notnull
    {
        var all = votes.ToList();
        var total = all.Sum(v => v.W);
        var sure = all.Count / (all.Count + 2.0);
        return all.Count < 2 ? [] : all.GroupBy(v => v.Value).ToDictionary(g => g.Key, g => sure * g.Sum(v => v.W) / total);
    }

    // ---------- a new song ----------

    public Learned<string>? Mode => Uses(TasteField.Start) ? Vote(Each(f => f.Mode), 3, 0.6) : null;
    public Learned<Genre>? Genre => Uses(TasteField.Genre) ? Vote(All(f => f.Genre)) : null;

    /// The middle tempo of the singer's songs in a genre, when most of them sit close to it.
    public Learned<int>? Bpm(Genre genre) => Uses(TasteField.Tempo) ? Middle(In(genre)) : null;

    static Learned<int>? Middle(IEnumerable<(SongFacts F, double W)> from, int least = 2)
    {
        var v = from.Where(s => s.F.Bpm is not null).Select(s => (Bpm: s.F.Bpm!.Value, s.W)).OrderBy(s => s.Bpm).ToList();
        if (v.Count < least) return null;
        var total = v.Sum(x => x.W);
        double sum = 0;
        var mid = v[^1].Bpm;
        foreach (var x in v) if ((sum += x.W) >= total / 2) { mid = x.Bpm; break; }
        var near = v.Where(x => Math.Abs(x.Bpm - mid) / mid <= 0.12).ToList();
        var share = near.Sum(x => x.W) / total;
        return near.Count >= least && share >= 0.5 ? new((int)Math.Round(mid), share, near.Count, v.Count) : null;
    }

    /// The key most songs are in or next to: a voice sits in an area, not on one note.
    public Learned<MusicalKey>? Key
    {
        get
        {
            if (!Uses(TasteField.Key)) return null;
            var v = Each(f => f.Key).ToList();
            if (v.Count < 2) return null;
            static int Apart(MusicalKey a, MusicalKey b) => a.Minor == b.Minor ? Math.Abs(KeyFitter.Between(a, b)) : 12;
            var best = v.Select(x => x.Item1).Distinct()
                .MaxBy(k => v.Sum(x => x.Item2 * Apart(k, x.Item1) switch { 0 => 1.0, 1 => 0.5, 2 => 0.2, _ => 0 }))!;
            var near = v.Where(x => Apart(best, x.Item1) <= 2).ToList();
            var share = near.Sum(x => x.Item2) / v.Sum(x => x.Item2);
            return near.Count >= 2 && share >= 0.5 ? new(best, share, near.Count, v.Count) : null;
        }
    }

    public Learned<bool>? Strings(Genre genre) => Uses(TasteField.Strings) ? Vote(In(genre).Where(s => s.F.Strings is not null).Select(s => (s.F.Strings!.Value, s.W))) : null;

    /// The kit and playing style kept in this genre, with the newest song's swing, feel and fills.
    public Learned<DrumChoice>? Drums(Genre genre)
    {
        if (!Uses(TasteField.Drums)) return null;
        var v = In(genre).Where(s => s.F.Drums is not null).ToList();
        return Vote(v.Select(s => ((s.F.Drums!.Kit, s.F.Drums.Style), s.W))) is { } top
            ? new(v.First(s => (s.F.Drums!.Kit, s.F.Drums.Style) == top.Value).F.Drums!, top.Share, top.Songs, top.Of) : null;
    }

    /// The vocal sound the singer comes back to: a sound they really used, the one with the most others close to it.
    /// Songs in the same genre decide, when there are enough of them.
    public Learned<VocalSound>? Vocal(Genre? genre = null)
    {
        if (!Uses(TasteField.Vocal)) return null;
        List<(VocalSound V, double W)> Of(Genre? g) => In(g).Where(s => s.F.Vocal is not null).Select(s => (s.F.Vocal!, s.W * (s.F.VocalUntouched ? Untouched : 1))).ToList();
        return (genre is null ? null : Closest(Of(genre))) ?? Closest(Of(null));

        static Learned<VocalSound>? Closest(List<(VocalSound V, double W)> v)
        {
            if (v.Count < 2) return null;
            const double near = 0.25;
            var best = v.MaxBy(x => v.Sum(y => y.W * Math.Max(0, 1 - Apart(x.V, y.V) / near))).V;
            var group = v.Where(x => Apart(best, x.V) <= near).ToList();
            var share = group.Sum(x => x.W) / v.Sum(x => x.W);
            var named = best == SongFacts.Dry || VocalSound.Presets.Contains(best) ? best : best with { Name = UsualVocal };
            return group.Count >= 2 && share >= 0.5 ? new(named, share, group.Count, v.Count) : null;
        }
    }

    public const string UsualVocal = "Your usual";

    static double Apart(VocalSound a, VocalSound b) => (a == SongFacts.Dry) != (b == SongFacts.Dry) ? 9
        : Math.Sqrt(Math.Pow(a.Tone - b.Tone, 2) + Math.Pow(a.Smooth - b.Smooth, 2) + Math.Pow(a.Echo - b.Echo, 2) + Math.Pow(a.Space - b.Space, 2));

    public Learned<VocalTuning>? Tuning
    {
        get
        {
            if (!Uses(TasteField.Tuning)) return null;
            static (string, HarmonyStyle, HarmonyWhere?) Kind(VocalTuning t) => (t.Tune.TuneName(), t.Harmony, t.Harmonizes ? t.Where : null);
            var v = songs.Where(s => s.F.Tuning is not null).ToList();
            return Vote(v.Select(s => (Kind(s.F.Tuning!), s.W))) is { } top
                ? new(v.First(s => Kind(s.F.Tuning!) == top.Value).F.Tuning!, top.Share, top.Songs, top.Of) : null;
        }
    }

    public Learned<string>? Master => Uses(TasteField.Master) ? Vote(Each(f => f.Master)) : null;

    // ---------- recommendations ----------

    /// What the singer usually keeps on a guided step. Singing over a song is its own way of working (there is no band to build),
    /// so it only learns from songs made the same way.
    public Learned<string>? Answer(GuideStep step, GuideSource source) => !Uses(TasteField.Steps) ? null
        : Vote(songs.Where(s => (s.F.Mode == "overSong") == (source == GuideSource.OverSong) && s.F.Answers.ContainsKey(step)).Select(s => (s.F.Answers[step], s.W)));

    /// The tempo to suggest first, when what Booth heard could as well be felt at half or double speed and the singer's songs settle it.
    /// Null leaves Booth's first choice.
    public double? SettleTempo(IReadOnlyList<double> candidates)
    {
        if (!Uses(TasteField.Tempo) || candidates.Count < 2 || Middle(songs, 3) is not { } usual) return null;
        double Off(double bpm) => Math.Abs(Math.Log2(bpm / usual.Value));
        var best = candidates.MinBy(Off);
        var octave = Math.Abs(Math.Abs(Math.Log2(best / candidates[0])) - 1) < 0.06;
        return octave && Off(best) < 0.25 && Off(candidates[0]) > 0.5 ? best : null;
    }

    /// The ideas screen's answers when the singer clearly has a usual one. Never locked, so two of the three ideas can still leave them.
    public IdeaChoices UsualChoices() => new()
    {
        Mood = Uses(TasteField.Mood) ? Vote(All(f => f.Mood), 3, 0.6)?.Value : null,
        Type = Uses(TasteField.Production) ? Vote(All(f => f.Type), 3, 0.6)?.Value : null,
        Ambience = Uses(TasteField.Production) ? Vote(All(f => f.Ambience), 3, 0.6)?.Value : null,
        Style = Uses(TasteField.Production) ? Vote(All(f => f.Feel), 3, 0.6)?.Value : null,
        Genre = Uses(TasteField.Genre) ? Vote(All(f => f.Genre), 3, 0.6)?.Value : null,
    };

    public IdeaTaste? ForIdeas(IdeaChoices? usual = null)
    {
        var t = new IdeaTaste(
            Uses(TasteField.Genre) ? Shares(All(f => f.Genre)) : [],
            Uses(TasteField.Production) ? Shares(All(f => f.Feel)) : [],
            Uses(TasteField.Production) ? Shares(All(f => f.Type)) : [],
            Uses(TasteField.Steps) ? Shares(songs.Where(s => s.F.Answers.GetValueOrDefault(GuideStep.Chords) is { } c && c != SongFacts.Skip).Select(s => (s.F.Answers[GuideStep.Chords], s.W))) : [],
            Uses(TasteField.Production) ? Shares(Each(f => f.KeysSound)) : []) { Usual = usual };
        return t.Empty && usual is null ? null : t;
    }

    /// The notes heard across the singer's songs. What someone has sung is not all they can sing, so this is offered, never assumed.
    public Learned<VoiceRange>? Range
    {
        get
        {
            if (!Uses(TasteField.Voice)) return null;
            var v = songs.Where(s => s.F.Voice is not null).Select(s => s.F.Voice!).ToList();
            if (v.Count < 3) return null;
            var r = new VoiceRange((int)Math.Round(v.Min(x => x.Low)), (int)Math.Round(v.Max(x => x.High)));
            // More than two and a half octaves is more than one singer, or a mistake.
            return r.High - r.Low is >= VoiceRange.Narrowest and <= 30 ? new(r, 1, v.Count, v.Count) : null;
        }
    }

    /// "a warm tone, long held notes": how the singer sounds, over at least two songs.
    public Learned<string>? Singing
    {
        get
        {
            if (!Uses(TasteField.Voice)) return null;
            var v = songs.Where(s => s.F.Voice is not null).ToList();
            if (v.Count < 2) return null;
            double Mean(Func<VoiceFacts, double> f) => v.Sum(s => s.W * f(s.F.Voice!)) / v.Sum(s => s.W);
            var parts = new List<string>();
            var toned = v.Where(s => s.F.Voice!.Brightness is not null).ToList();
            if (toned.Count > 0)
            {
                var b = toned.Sum(s => s.W * s.F.Voice!.Brightness!.Value) / toned.Sum(s => s.W);
                parts.Add(b > 0.6 ? "a bright tone" : b < 0.3 ? "a dark tone" : "a warm tone");
            }
            parts.Add(Mean(x => x.NotesPerSecond) > 3.5 ? "lots of notes" : Mean(x => x.LongNotes) > 0.5 ? "long, held notes" : "an even pace");
            if (Mean(x => x.DynamicsDb) > 14) parts.Add("big swells");
            return new(string.Join(", ", parts), 1, v.Count, v.Count);
        }
    }

    // ---------- in words ----------

    public static string ModeTitle(string mode) => mode switch
    {
        "band" => "Record my voice", "raw" => "Sing it raw", "overSong" => "Sing over a song", "file" => "Use a vocal I have",
        "ideas" => "Three ideas for my vocal", "sheet" => "From a song sheet", _ => "Jam live",
    };

    static string Lower(string s) => s.ToLowerInvariant();

    static string? AnswerText(GuideStep step, string id) => (step, id) switch
    {
        (GuideStep.Cleanup, "raw") => "keep the take raw", (GuideStep.Cleanup, "level") => "even out the level", (GuideStep.Cleanup, "rumble") => "level and cut the rumble",
        (GuideStep.Chords, "follow") => "chords that follow your melody", (GuideStep.Chords, "simple") => "simple chords", (GuideStep.Chords, "rich") => "rich 7th chords",
        (GuideStep.Band, "keys") => "just keys", (GuideStep.Band, "full") => "full band with strings",
        (GuideStep.Mix, "forward") => "vocal up front", (GuideStep.Mix, "balanced") => "a balanced mix", (GuideStep.Mix, "tucked") => "vocal tucked in",
        (_, SongFacts.Skip) => $"skip “{Lower(step.Title())}”",
        _ => null,
    };

    /// Everything Booth has learned, for the page that shows it.
    public List<TasteLine> Lines()
    {
        var o = new List<TasteLine>();
        void Add<T>(TasteField f, string title, Learned<T>? l, Func<T, string> text) { if (l is not null) o.Add(new(f, title, text(l.Value), l.Why)); }
        Add(TasteField.Start, "How you start", Mode, ModeTitle);
        Add(TasteField.Genre, "Genre", Genre, g => g.Title());
        var g = Genre?.Value;
        if (g is { } genre)
        {
            Add(TasteField.Tempo, "Tempo", Bpm(genre), b => $"About {b} BPM in {genre.Title()}");
            Add(TasteField.Strings, "Strings", Strings(genre), s => s ? $"With strings in {genre.Title()}" : $"No strings in {genre.Title()}");
            Add(TasteField.Drums, "Drums", Drums(genre), d => $"{d.Name} in {genre.Title()}");
        }
        Add(TasteField.Key, "Key", Key, k => $"In or near {k.LongName}");
        var c = UsualChoices();
        if (c.Mood is { } mood) Add(TasteField.Mood, "Mood", Vote(All(f => f.Mood), 3, 0.6), m => m.ToString());
        if (Uses(TasteField.Production))
        {
            var parts = new[] { c.Type?.Title(), c.Ambience?.Title(), c.Style is { } st ? $"{st.Title()} band" : null }.OfType<string>().ToList();
            var from = songs.Count(s => s.F.Type is not null || s.F.Ambience is not null || s.F.Feel is not null);
            if (parts.Count > 0) o.Add(new(TasteField.Production, "Style of production", string.Join(" · ", parts), $"most of your last {from} songs"));
        }
        Add(TasteField.Vocal, "Vocal sound", Vocal(g), v => v.Name == UsualVocal ? Describe(v) : v.Name);
        Add(TasteField.Tuning, "Tuning and harmonies", Tuning, t => t.IsOff ? "None" : Capital(t.Summary));
        var steps = new[] { GuideStep.Cleanup, GuideStep.Tempo, GuideStep.Chords, GuideStep.Band, GuideStep.Mix }
            .Select(st => (Step: st, Usual: Answer(st, GuideSource.Raw))).Where(x => x.Usual is not null)
            .Select(x => (Text: AnswerText(x.Step, x.Usual!.Value) ?? "", x.Usual.Of)).Where(x => x.Text.Length > 0).ToList();
        if (steps.Count > 0) o.Add(new(TasteField.Steps, "Guided steps", Capital(string.Join(", ", steps.Select(s => s.Text))), $"most of your last {steps.Max(s => s.Of)} guided songs"));
        Add(TasteField.Master, "Mastering", Master, m => Mastering.Title(m));
        var voice = new[] { Range is { } r ? $"Heard from {r.Value.Name}" : null, Singing?.Value }.OfType<string>().ToList();
        if (voice.Count > 0) o.Add(new(TasteField.Voice, "Your voice", Capital(string.Join(", ", voice)), Singing!.Why));
        return o;
    }

    static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    /// "dark, even, small room": a vocal sound that has no name of its own.
    public static string Describe(VocalSound v)
    {
        var parts = new List<string> { v.Tone < 0.4 ? "Dark" : v.Tone > 0.65 ? "Bright" : "Natural" };
        if (v.Smooth > 0.65) parts.Add("even");
        if (v.Echo > 0.08) parts.Add(v.Echo > 0.3 ? "dreamy echo" : "a little echo");
        parts.Add(v.Space < 0.12 ? "close and dry" : v.Space < 0.4 ? "small room" : v.Space < 0.65 ? "roomy" : "big hall");
        return string.Join(", ", parts);
    }

    /// A few lines for Ask Booth. `voice` adds how the singer sounds, which only ever goes to a model on this computer.
    public string? Notes(Genre genre, bool voice)
    {
        var o = new List<string>();
        if (Genre is { } g) o.Add($"usual genre: {g.Value.Title()}");
        if (UsualChoices().Mood is { } m) o.Add($"usual mood: {Lower(m.ToString())}");
        if (Drums(genre) is { } d) o.Add($"drums they keep in {genre.Title()}: {Lower(d.Value.Name)}");
        if (Vocal(genre) is { Value: var v }) o.Add(v == SongFacts.Dry ? "vocal: no effects" : FormattableString.Invariant($"vocal they keep: tone {v.Tone:0.##}, smooth {v.Smooth:0.##}, echo {v.Echo:0.##}, space {v.Space:0.##}"));
        if (Tuning is { Value.IsOff: false } t) o.Add($"vocal extras: {t.Value.Summary}");
        if (Answer(GuideStep.Mix, GuideSource.Raw) is { } mix && AnswerText(GuideStep.Mix, mix.Value) is { } text) o.Add($"mix: {text}");
        if (voice && Singing is { } s) o.Add($"voice: {s.Value}");
        return o.Count == 0 ? null : string.Join("; ", o);
    }
}
