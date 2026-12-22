using System.Globalization;
using Booth.Core.Audio;
using Booth.Core.Memory;
using Booth.Core.Model;
using Booth.Core.Music;

namespace Booth.Core;

/// One guided step Booth can take the way the singer usually does.
public sealed record UsualStep(GuideStep Step, string Option, string Title);

/// Where the memory meets the work: how a new song starts, which guided options Booth recommends, and doing those steps in one go.
public sealed partial class Producer
{
    public BoothMemory? Memory { get; set; }

    public Taste TasteFor(Song? song = null) => Memory?.TasteFor(song) ?? Taste.None;

    /// Gives a song Booth has just made the singer's own vocal sound and tuning.
    void StartVocal(Song song)
    {
        var taste = TasteFor(song);
        if (taste.Vocal(song.Arrangement.Genre) is { Value: var v })
        {
            if (v == SongFacts.Dry) song.VocalEffects = false;
            else song.Vocal = v;
        }
        if (taste.Tuning is { Value.IsOff: false } t) song.Tuning = t.Value;
    }

    /// The drums the singer keeps in this genre.
    static Arrangement WithUsualDrums(Arrangement a, Taste taste) => taste.Drums(a.Genre) is { Value: var d }
        ? a with { Kit = d.Kit, DrumStyle = d.Style, Swing = d.Swing, Feel = d.Feel, Fills = d.Fills } : a;

    // ---------- recommending guided options ----------

    static string SoundId(VocalSound v) => string.Create(CultureInfo.InvariantCulture, $"usual:{v.Tone:0.###}:{v.Smooth:0.###}:{v.Echo:0.###}:{v.Space:0.###}");

    static VocalSound? UsualSound(string id)
    {
        var p = id.Split(':');
        if (p.Length != 5 || p[0] != "usual") return null;
        var n = new double[4];
        for (var i = 0; i < 4; i++) if (!double.TryParse(p[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out n[i])) return null;
        return new VocalSound(Taste.UsualVocal, n[0], n[1], n[2], n[3]);
    }

    /// What the singer usually keeps on a step, as an option id, and why Booth thinks so.
    static (string Id, string Why)? UsualAnswer(Taste taste, Song song, GuideStep step)
    {
        if (step == GuideStep.Sound)
            return taste.Vocal(song.Arrangement.Genre) is { } l
                ? (l.Value == SongFacts.Dry ? "dry" : VocalSound.Presets.Contains(l.Value) ? l.Value.Name : SoundId(l.Value), l.Why) : null;
        if (step == GuideStep.Master) return taste.Master is { } m ? (m.Value, m.Why) : null;
        return taste.Answer(step, song.Guide!.Source) is { } a ? (a.Value, a.Why) : null;
    }

    /// Booth's options for a step, with the one this singer usually keeps as the recommendation.
    List<GuideOption> Personal(Song song, GuideStep step, List<GuideOption> options)
    {
        // The singer's own sound stays on the list once it's in the song, whatever Booth remembers later.
        if (step == GuideStep.Sound && song.Guide!.Applied.GetValueOrDefault(step) is { } on && UsualSound(on) is { } kept)
            options.Insert(0, new(on, Taste.UsualVocal, Taste.Describe(kept) + "."));
        var taste = TasteFor(song);
        if (taste.Songs == 0) return options;

        int at;
        string why;
        if (step == GuideStep.Tempo)
        {
            if (taste.SettleTempo(options.Select(o => BpmOf(o.Id)).ToList()) is not { } bpm) return options;
            at = options.FindIndex(o => BpmOf(o.Id) == bpm);
            why = "Closest to the tempo of your other songs.";
        }
        else
        {
            if (UsualAnswer(taste, song, step) is not { } u) return options;
            // Which key a melody is in comes from the take; only the style of the chords is a habit.
            at = step == GuideStep.Chords ? options.FindIndex(o => o.Id.EndsWith(":" + u.Id)) : options.FindIndex(o => o.Id == u.Id);
            if (at < 0 && UsualSound(u.Id) is { } mine)
            {
                options.Insert(0, new(u.Id, Taste.UsualVocal, Taste.Describe(mine) + "."));
                at = 0;
            }
            if (at < 0) return options;
            why = $"You kept this on {u.Why}.";
        }
        return options.Select((o, i) => i == at ? o with { Pick = true, Usual = true, Detail = $"{o.Detail} {why}" } : o with { Pick = false }).ToList();
    }

    // ---------- "do it my usual way" ----------

    /// The steps Booth can take for the singer from here: their own habits for the matters of taste, and what it heard in the take for
    /// tempo and chords. Stops at the first matter of taste it doesn't know, and before mastering, so the singer hears the result first.
    /// Empty when there's no habit to go by.
    public List<UsualStep> UsualSteps(Song song)
    {
        if (song.Guide is not { Finished: false } g || g.Mark(GuideStep.Capture) != GuideMark.Accepted) return [];
        var taste = TasteFor(song);
        var plan = new List<UsualStep>();
        var habits = 0;
        var tempo = g.Mark(GuideStep.Tempo) != GuideMark.Skipped;
        foreach (var step in GuideStepInfo.All)
        {
            if (step is GuideStep.Capture or GuideStep.Master || g.Mark(step) != GuideMark.Todo) continue;
            if (!tempo && step is GuideStep.Chords or GuideStep.Band) continue;
            var usual = UsualAnswer(taste, song, step);
            if (usual is not null) habits++;
            if (usual?.Id == SongFacts.Skip)
            {
                plan.Add(new(step, SongFacts.Skip, $"skip {step.Title().ToLowerInvariant()}"));
                if (step == GuideStep.Tempo) tempo = false;
                continue;
            }
            if (step == GuideStep.Tempo && g.Analysis is not { Tempos.Count: > 0 }) break;   // no beat heard: the singer decides
            if (step == GuideStep.Chords)
            {
                if (g.Analysis is not { Keys.Count: > 0 }) break;
                // Named by style: the chords themselves are worked out once the tempo is in.
                var style = usual?.Id ?? "follow";
                plan.Add(new(step, style, style switch { "simple" => "simple chords", "rich" => "rich 7th chords", _ => "chords that follow your melody" }));
                continue;
            }
            if (usual is null && step is GuideStep.Sound or GuideStep.Band) break;
            var pick = GuideOptions(song, step).FirstOrDefault(o => o.Pick);
            if (pick is null) break;
            plan.Add(new(step, pick.Id, step == GuideStep.Sound ? $"{pick.Title} vocal" : pick.Title));
        }
        return habits == 0 || plan.Count < 2 ? [] : plan;
    }

    /// Takes those steps. Nothing is rendered; each one is marked done and can be opened again and changed.
    public async Task<bool> DoUsualAsync(Song song, CancellationToken ct = default)
    {
        var plan = UsualSteps(song);
        if (plan.Count == 0 || song.Guide is not { } g) return false;
        var done = new List<string>();
        foreach (var s in plan)
        {
            if (!CanVisit(song, s.Step)) continue;
            g.Step = s.Step;
            if (s.Option == SongFacts.Skip) await GuideSkipAsync(song, ct);
            else
            {
                var option = s.Step == GuideStep.Chords ? GuideOptions(song, s.Step).FirstOrDefault(o => o.Id.EndsWith(":" + s.Option))?.Id : s.Option;
                if (option is null) break;
                await GuideAcceptAsync(song, option, ct);
            }
            done.Add(s.Title);
        }
        if (g.Applied.ContainsKey(GuideStep.Sound) && TasteFor(song).Tuning is { Value.IsOff: false } t && song.Tuning.IsOff)
        {
            song.Tuning = t.Value;
            done.Add(t.Value.Summary);
        }
        Log.Step("your_usual", string.Join(" · ", done));
        Library.Save(song);
        return done.Count > 0;
    }

    // ---------- your voice ----------

    /// Measures how a take is sung. Slow (a few seconds), so call it off the UI thread.
    public static VoiceFacts? HearVoice(Song song, string take)
    {
        var name = Path.GetFileName(take);
        if (song.Ideas is { Traits: { } known, Take: { } n } && song.CurrentTake?.Number == n) return VoiceFacts.From(name, known);
        var original = WavFile.Read(take);
        return VoiceFacts.From(name, VocalTraitsAnalyzer.Measure(VocalAnalyzer.Analyze(VocalAnalyzer.ToAnalysisRate(original)), original));
    }

    // ---------- Ask Booth ----------

    /// The singer's habits for an ask, or null. A cloud AI gets them only when the singer allowed it, and never how their voice sounds.
    public string? HabitsFor(Song song, bool cloud) =>
        cloud && Memory?.ShareWithCloud != true ? null : TasteFor(song).Notes(song.Arrangement.Genre, voice: !cloud);
}
