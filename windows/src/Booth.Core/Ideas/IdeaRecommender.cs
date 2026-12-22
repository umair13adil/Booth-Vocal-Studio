using Booth.Core.Audio;
using Booth.Core.Model;
using Booth.Core.Music;

namespace Booth.Core.Ideas;

/// Everything about the vocal the recommender needs. `Song` holds the key, tempo and parts every idea shares.
public sealed record IdeaInput(VocalTraits Traits, Arrangement Song, IReadOnlyDictionary<ChordFinder.Style, List<Chord>> Chords,
    IReadOnlyDictionary<ChordFinder.Style, double> ChordFit, IReadOnlyList<IdeaSound> Sounds, bool FreeTime,
    Memory.IdeaTaste? Taste = null);

/// Chooses three productions for a vocal. Plain rules: no AI, no tokens, nothing leaves the computer, and the same
/// vocal with the same choices always gives the same ideas.
public static class IdeaRecommender
{
    const double ChordClash = 0.2;   // how much worse than the best chords a set may fit the melody

    /// Three ideas that suit the vocal and differ from each other. `shown` are ideas the singer has already heard.
    public static List<Idea> Three(IdeaInput input, IdeaChoices choices, IReadOnlyCollection<string>? shown = null)
    {
        var heard = IdeaBrief.Heard(input.Traits, input.Song.Key, input.Song.ExactBpm);
        var brief = IdeaBrief.From(choices, heard);
        var all = Candidates(input, brief, choices).Select(s => (Spec: s, Score: Score(s, input, brief, choices))).ToList();
        var fresh = shown is { Count: > 0 } ? all.Where(x => !shown.Contains(x.Spec.Signature)).ToList() : all;
        if (fresh.Count < 3) fresh = all;
        fresh = Sorted(fresh);

        var picked = new List<(IdeaSpec Spec, IdeaRole Role)>();
        // The closest match keeps every choice that was made, locked or not.
        var closest = fresh.Where(x => Keeps(x.Spec, choices, input.FreeTime)).Concat(fresh).First().Spec;
        picked.Add((closest, IdeaRole.Closest));

        // Same genre, but the band has to play differently (unless the style is locked, or there is no beat to change).
        var sameGenre = fresh.Where(x => x.Spec.Genre == closest.Genre).ToList();
        var different = Pick(sameGenre.Where(x => IdeaRules.FeelOf(x.Spec.Groove) != IdeaRules.FeelOf(closest.Groove)), picked, input)
            ?? Pick(sameGenre, picked, input) ?? Pick(fresh, picked, input);
        if (different is not null) picked.Add((different, IdeaRole.DifferentFeel));

        // Another genre if it may, and a third way of playing.
        // Habits don't get a say in the surprise, or it would never be one.
        if (input.Taste is not null) fresh = Sorted(fresh.Select(x => (x.Spec, Score(x.Spec, input, brief, choices) - Habit(x.Spec, input.Taste, choices))));
        var elsewhere = choices.IsLocked(IdeaField.Genre) ? [] : fresh.Where(x => x.Spec.Genre != closest.Genre).ToList();
        bool NewFeel(IdeaSpec x) => picked.All(p => IdeaRules.FeelOf(p.Spec.Groove) != IdeaRules.FeelOf(x.Groove));
        var surprise = Pick(elsewhere.Where(x => NewFeel(x.Spec)), picked, input) ?? Pick(elsewhere, picked, input)
            ?? Pick(fresh.Where(x => NewFeel(x.Spec)), picked, input) ?? Pick(fresh, picked, input);
        if (surprise is not null) picked.Add((surprise, IdeaRole.Surprise));
        return Finish(picked, input, choices);
    }

    /// "More like this": three close variations. Same genre and mood, one or two things changed.
    public static List<Idea> MoreLike(IdeaInput input, IdeaChoices choices, IdeaSpec like, IReadOnlyCollection<string>? shown = null)
    {
        var brief = new IdeaBrief(like.Mood, like.Type, like.Ambience, IdeaRules.FeelOf(like.Groove) ?? Feel.LaidBack, like.Genre);
        var near = Candidates(input, brief, choices)
            .Where(s => s.Genre == like.Genre && s.Signature != like.Signature && Changes(s, like) is 1 or 2)
            .Select(s => (Spec: s, Score: Score(s, input, brief, choices) - 0.1 * Changes(s, like))).ToList();
        var fresh = near.Where(x => shown?.Contains(x.Spec.Signature) != true).ToList();
        if (fresh.Count >= 3) near = fresh;
        near = Sorted(near);
        var picked = new List<(IdeaSpec, IdeaRole)>();
        while (picked.Count < 3 && Pick(near, picked, input, atLeast: 1) is { } s) picked.Add((s, IdeaRole.Variation));
        return Finish(picked, input, choices);
    }

    static List<(IdeaSpec Spec, double Score)> Sorted(IEnumerable<(IdeaSpec Spec, double Score)> x) =>
        x.Order(Comparer<(IdeaSpec Spec, double Score)>.Create((a, b) => BestFirst(a.Spec, a.Score, b.Spec, b.Score))).ToList();

    /// Highest score first. The name only settles ties, so it isn't built for every candidate.
    static int BestFirst(IdeaSpec a, double scoreA, IdeaSpec b, double scoreB) =>
        scoreB.CompareTo(scoreA) is var c and not 0 ? c : string.CompareOrdinal(a.Signature, b.Signature);

    /// The best candidate that differs enough from the ones picked so far, preferring bigger differences. Asks for two
    /// kinds of difference; settles for less only when the singer's locks leave nothing else.
    static IdeaSpec? Pick(IEnumerable<(IdeaSpec Spec, double Score)> from, List<(IdeaSpec Spec, IdeaRole)> picked, IdeaInput input, int atLeast = 2)
    {
        var pool = from.Where(x => picked.All(p => p.Spec != x.Spec))
            .Select(x => (x.Spec, x.Score, Apart: picked.Count == 0 ? 4 : picked.Min(p => Differences(x.Spec, p.Spec, input).Count))).ToList();
        for (var need = atLeast; need >= 1; need--)
        {
            var ok = pool.Where(x => x.Apart >= need).ToList();
            if (ok.Count > 0)
                return ok.Aggregate((a, b) => BestFirst(a.Spec, a.Score + 0.15 * a.Apart, b.Spec, b.Score + 0.15 * b.Apart) <= 0 ? a : b).Spec;
        }
        return null;
    }

    /// What a listener would notice between two ideas: groove, instruments, chords, energy.
    public static List<string> Differences(IdeaSpec a, IdeaSpec b, IdeaInput input)
    {
        var o = new List<string>();
        if (a.Groove != b.Groove) o.Add("groove");
        if (a.Keys != b.Keys || a.Type != b.Type) o.Add("instruments");
        var ca = input.Chords[a.Chords];
        var cb = input.Chords[b.Chords];
        if (a.Chords != b.Chords && ca.Count > 0 && ca.Zip(cb).Count(x => x.First != x.Second) >= ca.Count * 0.25) o.Add("chords");
        if (Math.Abs(a.Energy - b.Energy) >= 0.2) o.Add("energy");
        return o;
    }

    static int Changes(IdeaSpec a, IdeaSpec b) =>
        (a.Groove != b.Groove ? 1 : 0) + (a.Kit != b.Kit ? 1 : 0) + (a.Chords != b.Chords ? 1 : 0) + (a.Type != b.Type ? 1 : 0) + (a.Keys != b.Keys ? 1 : 0);

    static bool Keeps(IdeaSpec s, IdeaChoices c, bool freeTime) =>
        (c.Type is not { } t || s.Type == t) && (c.Genre is not { } g || s.Genre == g) && (c.Style is not { } f || KeepsFeel(s, f, freeTime));

    /// With no drums there is no groove to break; that only counts when the vocal has no beat.
    static bool KeepsFeel(IdeaSpec s, Feel f, bool freeTime) => IdeaRules.FeelOf(s.Groove) is { } x ? x == f : freeTime;

    public static IEnumerable<IdeaSpec> Candidates(IdeaInput input, IdeaBrief brief, IdeaChoices c)
    {
        var bestFit = input.ChordFit.Values.DefaultIfEmpty(0).Max();
        var chordStyles = Enum.GetValues<ChordFinder.Style>().Where(s => input.Chords.ContainsKey(s) && input.ChordFit[s] >= bestFit - ChordClash).ToList();
        var keys = input.Sounds.Where(s => s.Role == LaneRole.Keys).Select(s => (string?)s.Id).DefaultIfEmpty(null).ToList();
        foreach (var genre in GenreInfo.All)
        {
            if (c.IsLocked(IdeaField.Genre) && genre != c.Genre) continue;
            DrumStyle?[] grooves = input.FreeTime ? [null] : [null, .. IdeaRules.Grooves(genre).Select(d => (DrumStyle?)d)];
            foreach (var type in Enum.GetValues<Production>())
            {
                if (c.IsLocked(IdeaField.Type) && type != c.Type) continue;
                if (input.FreeTime && type == Production.BeatLed && !c.IsLocked(IdeaField.Type)) continue;
                foreach (var groove in grooves)
                {
                    // Only stripped-back and cinematic ideas work without drums.
                    if (groove is null && !input.FreeTime && type is (Production.FullBand or Production.BeatLed)) continue;
                    if (c.IsLocked(IdeaField.Style) && !KeepsFeel(new IdeaSpec(genre, groove, default, default, type, null, default, default), c.Style!.Value, input.FreeTime)) continue;
                    DrumKit[] kits = groove is null ? [genre.DefaultKit()] : [genre.DefaultKit(), IdeaRules.OtherKit(genre)];
                    foreach (var kit in kits)
                        foreach (var ch in chordStyles)
                            foreach (var k in keys)
                                yield return new IdeaSpec(genre, groove, kit, ch, type, k, brief.Mood, brief.Ambience);
                }
            }
        }
    }

    public static double Score(IdeaSpec s, IdeaInput input, IdeaBrief brief, IdeaChoices c)
    {
        var t = input.Traits;
        var bpm = input.Song.ExactBpm;
        var energyOf = IdeaRules.GrooveEnergy(s.Groove);
        double score = 0;

        // What the singer asked for counts more than what Booth guessed.
        double Weight(object? asked) => asked is null ? 0.5 : 1;
        score += Weight(c.Genre) * (s.Genre == brief.Genre ? 1 : GenreFit.Neighbours(brief.Genre).Contains(s.Genre) ? 0.5 : 0.15);
        score += Weight(c.Type) * (s.Type == brief.Type ? 0.7 : 0);
        score += Weight(c.Style) * (IdeaRules.FeelOf(s.Groove) == brief.Style ? 0.6 : 0);

        var target = 0.65 * IdeaRules.Energy(s.Mood) + 0.35 * IdeaBrief.Energy(t, bpm);
        score -= 0.9 * Math.Abs(s.Energy - target);

        // Half-time drums make a fast vocal feel slow.
        var felt = s.Groove == DrumStyle.Halftime && bpm > 110 ? bpm / 2 : bpm;
        score -= 1.2 * GenreFit.TempoGap(s.Genre, felt);
        // Someone who asks for house and says nothing about the style expects house drums, whatever the voice suggests.
        if (s.Groove == s.Genre.DefaultDrums()) score += c.Genre == s.Genre && c.Style is null ? 0.8 : 0.2;
        if (s.Kit != s.Genre.DefaultKit()) score -= 0.12;

        score += 0.8 * (input.ChordFit[s.Chords] - input.ChordFit.Values.Max());
        if (s.Chords == IdeaRules.Chords(s.Mood)) score += 0.2;

        if (input.Sounds.FirstOrDefault(x => x.Role == LaneRole.Keys && x.Id == s.Keys) is { } keys)
            score += (keys.Suits.Contains(s.Genre) ? 0.35 : 0) - 0.3 * Math.Abs(keys.Brightness - IdeaRules.Brightness(s.Mood));

        // Leave room for the words, and fill the space under held notes.
        if (t.NotesPerSecond > 3.5 && energyOf > 0.7) score -= 0.35;
        if (t.LongNotes > 0.5 && s.Groove is not null) score += 0.1;
        return score + Habit(s, input.Taste, c);
    }

    /// How much an idea is like the songs this singer keeps. Below what they ask for and about level with what the voice suggests,
    /// and silent about anything they answered themselves.
    static double Habit(IdeaSpec s, Memory.IdeaTaste? taste, IdeaChoices c)
    {
        if (taste is null) return 0;
        double score = 0;
        if (c.Genre is null) score += 0.6 * taste.Genres.GetValueOrDefault(s.Genre);
        if (c.Type is null) score += 0.4 * taste.Types.GetValueOrDefault(s.Type);
        if (c.Style is null && IdeaRules.FeelOf(s.Groove) is { } feel) score += 0.4 * taste.Feels.GetValueOrDefault(feel);
        score += 0.2 * taste.Chords.GetValueOrDefault(s.Chords.ToString().ToLowerInvariant());
        if (s.Keys is not null) score += 0.2 * taste.Keys.GetValueOrDefault(s.Keys);
        return score;
    }

    // ---------- from decisions to a production ----------

    static List<Idea> Finish(List<(IdeaSpec Spec, IdeaRole Role)> picked, IdeaInput input, IdeaChoices choices)
    {
        var ideas = picked.Select(p => Make(p.Spec, p.Role, input, choices)).ToList();
        // Two cards never share a name: say what sets the second one apart.
        for (var i = 0; i < ideas.Count; i++)
        {
            if (!ideas.Take(i).Any(x => x.Title == ideas[i].Title)) continue;
            var s = ideas[i].Spec;
            var extras = new[]
            {
                ideas[i].Lanes.First(l => l.Role == LaneRole.Keys).Sound.ToLowerInvariant(),
                s.Chords switch { ChordFinder.Style.Rich => "7th chords", ChordFinder.Style.Simple => "simple chords", _ => "chords that follow you" },
                s.Kit.Name().ToLowerInvariant(),
            };
            var title = extras.Select(e => $"{ideas[i].Title}, {e}").FirstOrDefault(n => ideas.Take(i).All(x => x.Title != n));
            ideas[i].Title = title ?? $"{ideas[i].Title} {i + 1}";
        }
        return ideas;
    }

    public static Idea Make(IdeaSpec s, IdeaRole role, IdeaInput input, IdeaChoices choices)
    {
        var (swing, human) = IdeaRules.Timing(s.Groove);
        var chords = input.Chords[s.Chords];
        var cinematic = s.Type == Production.Cinematic;
        var a = input.Song with
        {
            Genre = s.Genre, DrumStyle = s.Groove ?? s.Genre.DefaultDrums(), Kit = s.Kit, Swing = swing, Feel = human,
            Fills = s.Type == Production.Stripped ? 0.1 : Math.Round(Math.Clamp(s.Energy, 0.1, 0.8), 2),
            Strings = cinematic, PadThroughout = cinematic, HeldKeys = cinematic || input.FreeTime,
            Stripped = s.Type == Production.Stripped, KeysLow = IdeaRules.KeysLow(input.Traits.MidNote), Groove = null,
            ChorusLift = false, CustomChords = chords.Count > 0 ? chords : null,
        };

        // Voice clearly on top, band a step back; then each sound's own correction.
        var keys = Best(LaneRole.Keys, s, input, s.Keys);
        var bass = Best(LaneRole.Bass, s, input);
        var pad = Best(LaneRole.Pad, s, input);
        var kitTrim = input.Sounds.FirstOrDefault(x => x.Role == LaneRole.Drums && x.Id == IdeaSound.KitId(s.Kit))?.TrimDb ?? 0;
        var beatLed = s.Type == Production.BeatLed;
        var noBand = s.Groove is null;
        Lane L(LaneRole r, IdeaSound? sound, string name, double db, bool muted = false) =>
            new() { Role = r, Sound = sound?.Name ?? name, PluginId = sound?.Id, LevelDb = db + (sound?.TrimDb ?? 0), Muted = muted };
        var lanes = new List<Lane>
        {
            L(LaneRole.Click, null, "Click", -8, muted: true),
            L(LaneRole.Keys, keys, s.Genre.KeysSound(), beatLed ? -12 : noBand ? -6 : -8),
            L(LaneRole.Bass, bass, "Warm sub", beatLed ? -7 : -9, muted: noBand && !cinematic),
            L(LaneRole.Drums, null, s.Kit.Name(), (beatLed ? -5 : cinematic ? -9 : -7) + kitTrim, muted: noBand),
        };
        if (cinematic) lanes.Add(L(LaneRole.Pad, pad, "Soft strings", -11));

        return new Idea
        {
            Id = MixId(s, input.Song), Role = role, Spec = s, Arrangement = a, Lanes = lanes, VocalDb = 1,
            Vocal = IdeaRules.Vocal(s.Ambience, s.Mood, input.Traits),
            Title = TitleOf(s), Why = WhyOf(s, role, input, choices), ChordNames = Producer.CompactNames(chords, input.Song.Key),
        };
    }

    static string MixId(IdeaSpec s, Arrangement song) =>
        Engine.MixWindow.Hash($"{s.Signature}|{song.Key}|{song.ExactBpm:0.00}")[..10];

    static IdeaSound? Best(LaneRole role, IdeaSpec s, IdeaInput input, string? id = null) =>
        input.Sounds.Where(x => x.Role == role)
            .OrderByDescending(x => id is not null && x.Id == id)
            .ThenByDescending(x => x.Suits.Contains(s.Genre))
            .ThenBy(x => Math.Abs(x.Brightness - IdeaRules.Brightness(s.Mood)))
            .ThenBy(x => x.Id, StringComparer.Ordinal).FirstOrDefault();

    static string InSentence(Genre g) => g is Genre.Rnb or Genre.Afrobeats ? g.Title() : g.Title().ToLowerInvariant();

    static string TitleOf(IdeaSpec s) => s.Type switch
    {
        Production.Stripped => $"Stripped-back {InSentence(s.Genre)}",
        Production.BeatLed => $"Beat-led {InSentence(s.Genre)}",
        Production.Cinematic => $"Cinematic {InSentence(s.Genre)}",
        _ => $"{IdeaRules.FeelOf(s.Groove)?.Title() ?? "Open"} {InSentence(s.Genre)}",
    };

    static string WhyOf(IdeaSpec s, IdeaRole role, IdeaInput input, IdeaChoices c)
    {
        var t = input.Traits;
        var parts = new List<string>();
        if (role == IdeaRole.Closest)
        {
            List<string> asked = [], usual = [];
            var past = input.Taste?.Usual;
            if (c.Mood is { } m) (past?.Mood == m ? usual : asked).Add(m.ToString().ToLowerInvariant());
            if (c.Type is { } ty) (past?.Type == ty ? usual : asked).Add(ty.Title().ToLowerInvariant());
            if (c.Style is { } f && KeepsFeel(s, f, false)) (past?.Style == f ? usual : asked).Add(f.Title().ToLowerInvariant());
            if (c.Genre is { } g) (past?.Genre == g ? usual : asked).Add(InSentence(g));
            if (asked.Count > 0) parts.Add($"What you asked for: {string.Join(", ", asked)}.");
            // Not filled in, but the reason it won: a genre the singer keeps coming back to.
            if (c.Genre is null && input.Taste?.Genres.GetValueOrDefault(s.Genre) >= 0.3) usual.Add(InSentence(s.Genre));
            if (usual.Count > 0) parts.Add($"Like your past songs: {string.Join(", ", usual)}.");
        }
        else if (role == IdeaRole.Surprise && c.Genre is { } g && g != s.Genre)
            parts.Add($"A step away from {InSentence(g)}.");

        parts.Add(
            input.FreeTime ? "You sing in free time, so held chords follow you with no drums."
            : s.Groove is null ? "No drums at all, so your words carry it."
            : s.Groove == DrumStyle.Halftime && t.LongNotes > 0.5 ? "Your notes are long, so the drums play half-time and leave them room."
            : t.NotesPerSecond > 3.5 && IdeaRules.GrooveEnergy(s.Groove) < 0.5 ? "You sing a lot of notes, so the band stays simple underneath."
            : t.LongNotes > 0.5 && IdeaRules.GrooveEnergy(s.Groove) > 0.7 ? "Your held notes leave space, and the drums fill it."
            : s.Type == Production.Stripped ? "The verses stay bare and the band comes in with the chorus."
            : s.Type == Production.Cinematic ? "Strings and long chords swell under your voice."
            : s.Groove == DrumStyle.Halftime ? "Half-time drums give your voice a slower, wider feel."
            : IdeaRules.GrooveEnergy(s.Groove) > 0.7 ? "A busier beat pushes your melody forward."
            : $"An easy groove at {Math.Round(input.Song.ExactBpm)} BPM that sits behind your voice.");
        return string.Join(" ", parts);
    }
}
