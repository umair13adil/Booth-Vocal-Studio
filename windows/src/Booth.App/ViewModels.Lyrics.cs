using System.Collections.ObjectModel;
using Avalonia.Media;
using Booth.Core;
using Booth.Core.Agent;
using Booth.Core.Audio;
using Booth.Core.Model;
using Booth.Core.Music;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Booth.App;

/// A part of the song to write for. `Section` is null when the song has no parts yet (it starts from a raw take).
public sealed class LyricPart(string name, Section? section) : Choice<string>(name, name)
{
    public Section? Section { get; } = section;
}
public sealed class LanguageChoice(LyricLanguage v) : Choice<LyricLanguage>(v, v.Title());
public sealed class IdeaChoice(int v) : Choice<int>(v, $"Idea {v + 1}");

/// One line of the tune and the words on it. Counts as the singer types.
public sealed partial class LyricRow(MainViewModel owner, int number, LyricSlot slot, HumLine? hum) : ObservableObject
{
    public int Number { get; } = number;
    public HumLine? Hum { get; } = hum;
    public LyricSlot Slot { get; private set; } = slot;
    [ObservableProperty] string text = "";
    /// Wordings the AI already sent for this line, so the next "Another" is free.
    public Queue<string> Spare { get; } = new();

    int Sung => Syllables.Count(Text, owner.WriteLanguage);
    int Off => Sung - Slot.Syllables;
    public bool Empty => string.IsNullOrWhiteSpace(Text);
    public string Rhythm => string.Join(" ", Enumerable.Range(1, Slot.Syllables).Select(i => Slot.Held.Contains(i) ? "—" : "•"));
    public string CountText => Empty ? $"{Slot.Syllables}" : $"{Sung} of {Slot.Syllables}";
    public string FitText => Empty ? "syllables" : Off switch { 0 => "fits", 1 => "squeeze one", -1 => "stretch one", > 1 => "too long", _ => "too short" };
    public IBrush FitBrush => new SolidColorBrush(Empty ? BoothColors.Haze : Math.Abs(Off) <= LyricSlot.Give ? BoothColors.Mint : BoothColors.Coral);

    partial void OnTextChanged(string value) => Refresh();
    public void Refresh()
    {
        foreach (var n in new[] { nameof(Empty), nameof(Rhythm), nameof(CountText), nameof(FitText), nameof(FitBrush) }) OnPropertyChanged(n);
        owner.LyricRowChanged();
    }

    void Resize(int by)
    {
        var n = Math.Clamp(Slot.Syllables + by, 1, 24);
        Slot = new LyricSlot(n, Slot.Held.Where(h => h <= n).ToList());
        Spare.Clear();
        Refresh();
    }
    [RelayCommand] void Fewer() => Resize(-1);
    [RelayCommand] void More() => Resize(1);
    [RelayCommand] Task Another() => owner.AnotherLine(this);
}

// "Help me write": 1. hum a tune, 2. say what it's about, 3. pick words that fit it. Opened from the lyrics on Record
// and in the first guided step. The recording is only measured on this PC; the AI gets the rhythm.
public sealed partial class MainViewModel
{
    const int MostLines = 8;

    Guid lyricSong;
    bool humOverBand;
    /// Where in the song the hum recording starts, in seconds.
    double humFrom;
    readonly List<string[]> ideas = [];

    [ObservableProperty] bool lyricsOpen;
    [ObservableProperty] bool humming;
    [ObservableProperty] string lyricAbout = "";
    [ObservableProperty] string? lyricNote;
    public ObservableCollection<LyricPart> LyricParts { get; } = [];
    public ObservableCollection<LanguageChoice> LyricLanguages { get; } = [];
    public ObservableCollection<IdeaChoice> LyricIdeaChips { get; } = [];
    public ObservableCollection<LyricRow> LyricRows { get; } = [];

    /// The song's lyrics as typed on Record and in the guide.
    public string LyricsText
    {
        get => Song?.Lyrics ?? "";
        set { if (Song is { } s && s.Lyrics != value) { s.Lyrics = value ?? ""; OnPropertyChanged(); SongLyricsTyped(); } }
    }

    public LyricLanguage WriteLanguage => Settings.LyricLanguage;
    LyricPart? PartToWrite => LyricParts.FirstOrDefault(p => p.IsSelected);
    string HumFile(Song s) => Path.Combine(s.Folder, "Booth", "hum.wav");

    public bool HasTune => LyricRows.Count > 0;
    public bool HasLyricIdeas => LyricIdeaChips.Count > 0;
    public bool CanHum => !IsBusy;
    public string HumButton => Humming ? "Done" : HasTune ? "Hum it again" : "Hum it";
    public string TuneHeard => Humming ? "Listening…" : HasTune
        ? $"{LyricRows.Count} line{(LyricRows.Count == 1 ? "" : "s")} · {LyricRows.Sum(r => r.Slot.Syllables)} syllables" : "Not heard yet";
    public string HumHint => Humming ? "Sing “da da da”: one “da” for each syllable. Take a breath between lines."
        : HasTune ? "Is the count of a line off? Fix it below with − and +."
        : "Sing the tune on “da da da”, one “da” for each syllable, and take a breath between lines. If the band is ready, it plays along: wear headphones.";
    public bool CanUseTakeTune => HasTakes && !Humming && !IsBusy;
    public string TakeTuneLabel => $"Use take {Song?.CurrentTake?.Number}";
    public bool CanPlayHum => HasTune && !Humming && !IsBusy && Song is { } s && humPlay is not null && File.Exists(humPlay);
    string? humPlay;

    public bool CanWrite => HasTune && !Humming && !IsBusy;
    public string WriteLabel => HasLyricIdeas ? "Write new ideas" : "Write words";
    public string WriteCost
    {
        get
        {
            if (Settings.Local) return "Free: runs on this computer";
            if (!HasTune || AskForWords() is not { } ask) return "";
            var (lo, hi) = LyricWriter.Estimate(ask);
            var cost = Pricing.Money(Pricing.Cost(new TokenUse(hi / 5, hi * 4 / 5), AgentPrice));
            return $"About {TokenUse.Short(lo)}–{TokenUse.Short(hi)} tokens{(cost.Length > 0 ? $" (up to {cost})" : "")}";
        }
    }
    public string LyricPrivacy => Settings.Local
        ? "🔒 Private: your humming and your words stay on this PC."
        : $"☁ Your humming stays on this PC. {Settings.Agent().Provider.Name} gets the syllables per line, what you type here, the song's mood and its lyrics.";
    public bool CanKeepWords => !IsBusy && !Humming && LyricRows.Any(r => !r.Empty);
    public string KeepWordsLabel => $"Put in my lyrics{(PartToWrite is { } p ? $" as {p.Title}" : "")}";

    void RaiseLyrics()
    {
        foreach (var n in new[]
                 {
                     nameof(HasTune), nameof(HasLyricIdeas), nameof(CanHum), nameof(HumButton), nameof(TuneHeard), nameof(HumHint), nameof(CanUseTakeTune),
                     nameof(TakeTuneLabel), nameof(CanPlayHum), nameof(CanWrite), nameof(WriteLabel), nameof(WriteCost), nameof(LyricPrivacy),
                     nameof(CanKeepWords), nameof(KeepWordsLabel),
                 })
            OnPropertyChanged(n);
    }
    public void LyricRowChanged() => RaiseLyrics();
    partial void OnHummingChanged(bool value) => RaiseLyrics();
    partial void OnLyricAboutChanged(string value) => OnPropertyChanged(nameof(WriteCost));

    [RelayCommand]
    void OpenLyrics()
    {
        if (Song is not { } s || Recording || IsBusy) return;
        StopAll();
        LyricNote = null;
        if (lyricSong != s.Id)
        {
            lyricSong = s.Id;
            LyricAbout = "";
            humPlay = null;
            ideas.Clear();
            LyricIdeaChips.Clear();
            LyricRows.Clear();
        }
        var picked = PartToWrite?.Title;
        LyricParts.Clear();
        var sections = s.Arrangement.Sections.Where(x => x.Kind is not (SectionKind.Intro or SectionKind.Outro)).ToList();
        // A raw take is one long part until the singer names them.
        if (sections.Count < 2)
            foreach (var name in new[] { "Verse", "Chorus", "Verse 2", "Bridge" }) LyricParts.Add(new LyricPart(name, null));
        else
            foreach (var sec in sections.DistinctBy(x => x.Name)) LyricParts.Add(new LyricPart(sec.Name, sec));
        (LyricParts.FirstOrDefault(p => p.Title == picked) ?? LyricParts[0]).IsSelected = true;
        if (LyricLanguages.Count == 0)
            foreach (var l in Enum.GetValues<LyricLanguage>()) LyricLanguages.Add(new LanguageChoice(l) { IsSelected = l == WriteLanguage });
        LyricsOpen = true;
        RaiseLyrics();
    }

    [RelayCommand]
    void CloseLyrics()
    {
        if (IsBusy) return;
        StopHum();
        StopAll();
        LyricsOpen = false;
        PositionSeconds = 0;
    }

    [RelayCommand]
    void PickLyricPart(LyricPart p)
    {
        if (Humming) return;
        foreach (var x in LyricParts) x.IsSelected = x == p;
        RaiseLyrics();
    }

    [RelayCommand]
    void PickLyricLanguage(LanguageChoice l)
    {
        foreach (var x in LyricLanguages) x.IsSelected = x == l;
        Settings.LyricLanguage = l.Value;
        Settings.Save();
        foreach (var r in LyricRows) { r.Spare.Clear(); r.Refresh(); }
        RaiseLyrics();
    }

    // ---------- the tune ----------

    [RelayCommand]
    async Task HumTune()
    {
        if (Song is not { } s || IsBusy) return;
        if (Humming)
        {
            StopHum();
            await ReadTune(s, HumFile(s), null);
            return;
        }
        StopAll();
        if (!await GuideReady(s)) return;
        LoopPart = null;
        LyricNote = null;
        try { Audio.StartRecording(HumFile(s)); }
        catch (Exception e) { LyricNote = e.Message; return; }
        Humming = true;
        // Over the band, the words land on its beat. It comes in a bar early, as a count-in.
        var guide = Booth.Core.Producer.GuideFile(s);
        humOverBand = s.Guide is null && PartToWrite?.Section is not null && File.Exists(guide);
        humFrom = humOverBand ? Math.Max(0, (PartToWrite!.Section!.StartBar - 2) * s.Arrangement.BarSeconds) : 0;
        if (!humOverBand) return;
        playOffset = 0;
        Audio.Play(guide, TimeSpan.FromSeconds(humFrom));
    }

    void StopHum()
    {
        if (!Humming) return;
        Audio.StopRecording();
        Audio.StopPlayback();
        Humming = false;
    }

    /// The tune of the take in the song: the picked part of it, when Booth knows where that is.
    [RelayCommand]
    async Task UseTakeTune()
    {
        if (Song is not { } s || !CanUseTakeTune || s.CurrentTake?.File is not { } file) return;
        StopAll();
        LyricNote = null;
        humOverBand = s.Guide is null;
        humFrom = 0;
        var sec = s.Guide is null ? PartToWrite?.Section : null;
        var bar = s.Arrangement.BarSeconds;
        await ReadTune(s, file, sec is null ? null : ((sec.StartBar - 1.5) * bar, (sec.EndBar - 1) * bar));
    }

    /// Reads the lines of a recording, only those that start between `within` when it's given.
    public async Task ReadTune(Song s, string file, (double From, double To)? within)
    {
        List<HumLine>? lines = null;
        await Run("Booth is listening to your tune", _ => { lines = HumReader.Read(file); return Task.CompletedTask; });
        if (lines is null) { RaiseLyrics(); return; }
        if (within is { } w) lines = lines.Where(l => l.Start >= w.From && l.Start < w.To).ToList();
        if (lines.Sum(l => l.Notes.Count) < 2)
        {
            LyricNote = within is null ? "Booth didn't hear a tune. Come closer to the mic and sing it on “da da da”."
                : $"Take {s.CurrentTake?.Number} has no singing in {PartToWrite?.Title}. Pick another part, or hum it.";
            RaiseLyrics();
            return;
        }
        LyricNote = lines.Count > MostLines ? $"That's {lines.Count} lines. Booth took the first {MostLines}; write the rest as another part." : null;
        // Words already there stay on their lines.
        var kept = LyricRows.Select(r => r.Text).ToList();
        ideas.Clear();
        LyricIdeaChips.Clear();
        LyricRows.Clear();
        foreach (var l in lines.Take(MostLines))
        {
            var i = LyricRows.Count;
            LyricRows.Add(new LyricRow(this, i + 1, new LyricSlot(l.Notes.Count, l.HeldAt), l) { Text = i < kept.Count ? kept[i] : "" });
        }
        humPlay = file;
        RaiseLyrics();
    }

    [RelayCommand]
    void PlayHum()
    {
        if (!CanPlayHum || humPlay is not { } file) return;
        if (Rolling) { StopAll(); return; }
        PlayFile(file, "Your tune", LyricRows[0].Hum is { } h ? Math.Max(0, h.Start - 0.3) : 0);
    }

    // ---------- the words ----------

    LyricAsk? AskForWords()
    {
        if (Song is not { } s || PartToWrite is not { } part) return null;
        var a = s.Arrangement;
        // A raw take has no real key yet.
        var mood = string.Join(". ", new[] { s.Vibe.Trim().TrimEnd('.'), a.Genre.Title(), s.Guide is { Finished: false } ? "" : a.Key.LongName }.Where(x => x.Length > 0));
        return new LyricAsk(LyricRows.Select(r => r.Slot).ToList(), part.Title, WriteLanguage, LyricAbout, mood, LyricText.Without(s.Lyrics, part.Title));
    }

    /// Runs one writing job with the AI from Settings: budget first for a cloud model, no tokens for one on this PC.
    async Task WithWriter(Song s, string what, (long Low, long High) estimate, Func<JsonCall, bool, CancellationToken, Task<(TokenUse Use, int Calls)>> job, int room = 1500, double temperature = 0.8)
    {
        LyricNote = null;
        if (Settings.Local)
        {
            await Run($"Booth is writing on this computer ({LocalModelName})", async ct =>
            {
                var m = await FindLocalModelAsync(ct);
                var (endpoint, model) = await LocalRuntime.EnsureAsync(m, null, ct);
                await job(JsonAsk.Local(endpoint, model, Settings.AskEffort == "high", room, temperature), true, ct);
            });
            RaiseLyrics();
            return;
        }
        var agent = Settings.Agent();
        if (!agent.Ready)
        {
            LyricNote = $"To get ideas, add your {agent.Provider.Name} key in Settings, or pick a free model on this computer there. You can also type your own words: Booth counts them for you.";
            return;
        }
        var check = AskGuard.CheckBudget(what, Usage, Budget, estimate, DateTime.Now);
        if (check.Verdict == AskVerdict.Block) { LyricNote = $"{check.Title}. {check.Message}"; return; }
        if (check.Verdict == AskVerdict.Confirm) { Confirm(check.Title, check.Message, check.ConfirmLabel, Send, "Don't send"); return; }
        await Send();

        async Task Send()
        {
            TokenUse use = TokenUse.Zero;
            var calls = 0;
            await Run("Booth is writing", async ct =>
            {
                try { (use, calls) = await job(JsonAsk.Cloud(agent, Settings.AskEffort), false, ct); }
                catch (LyricException e) { (use, calls) = (e.Usage, e.Calls); throw; }   // paid for, so it counts
            });
            if (calls > 0) LogUsage(s, agent, what, use, calls, s.CurrentVersion);
            RaiseTokens();
            RaiseLyrics();
        }
    }

    [RelayCommand]
    async Task WriteWords()
    {
        if (Song is not { } s || !CanWrite || AskForWords() is not { } ask) return;
        StopAll();
        LyricIdeas? got = null;
        await WithWriter(s, $"writing the {ask.Part.ToLowerInvariant()}", LyricWriter.Estimate(ask), async (call, local, ct) =>
        {
            got = await LyricWriter.WriteAsync(call, ask, local ? 2 : 1, ct);
            var result = got;
            Avalonia.Threading.Dispatcher.UIThread.Post(() => ShowIdeas(result.Ideas));
            return (got.Usage, got.Calls);
        });
    }

    public void ShowIdeas(List<List<string>> written)
    {
        ideas.Clear();
        LyricIdeaChips.Clear();
        foreach (var idea in written)
        {
            LyricIdeaChips.Add(new IdeaChoice(ideas.Count));
            ideas.Add(idea.ToArray());
        }
        ShowIdea(0);
        RaiseLyrics();
    }

    /// Edits stay with the idea they were made in.
    [RelayCommand]
    void PickIdea(IdeaChoice c)
    {
        if (LyricIdeaChips.FirstOrDefault(x => x.IsSelected) is { } old) ideas[old.Value] = LyricRows.Select(r => r.Text).ToArray();
        ShowIdea(c.Value);
    }

    void ShowIdea(int n)
    {
        foreach (var x in LyricIdeaChips) x.IsSelected = x.Value == n;
        for (var i = 0; i < LyricRows.Count && i < ideas[n].Length; i++) { LyricRows[i].Spare.Clear(); LyricRows[i].Text = ideas[n][i]; }
    }

    public async Task AnotherLine(LyricRow row)
    {
        if (row.Spare.TryDequeue(out var ready)) { row.Text = ready; return; }
        if (Song is not { } s || !CanWrite || AskForWords() is not { } ask) return;
        var words = LyricRows.Select(r => r.Text).ToList();
        await WithWriter(s, $"a new line {row.Number} for the {ask.Part.ToLowerInvariant()}", LyricWriter.EstimateLine(ask), async (call, _, ct) =>
        {
            var got = await LyricWriter.OtherLinesAsync(call, ask, words, row.Number - 1, ct);
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                row.Text = got.Lines[0];
                // Only wordings that fit are worth offering next.
                foreach (var l in got.Lines.Skip(1).Where(l => row.Slot.Off(l, ask.Language) <= LyricSlot.Give)) row.Spare.Enqueue(l);
            });
            return (got.Usage, got.Calls);
        });
    }

    [RelayCommand]
    void KeepWords()
    {
        if (Song is not { } s || PartToWrite is not { } part || !CanKeepWords) return;
        var old = LyricText.Get(s.Lyrics, part.Title);
        var words = LyricRows.Where(r => !r.Empty).ToList();
        if (old.Length > 0 && old != string.Join("\n", words.Select(r => r.Text.Trim())))
        {
            Confirm($"Replace the words of {part.Title}?", $"{part.Title} already has words:\n\n{(old.Length > 400 ? old[..400] + "…" : old)}", "Replace them",
                () => { Put(s, part, words); return Task.CompletedTask; }, "Keep the old ones");
            return;
        }
        Put(s, part, words);
    }

    void Put(Song s, LyricPart part, List<LyricRow> words)
    {
        s.Lyrics = LyricText.Put(s.Lyrics, part.Title, words.Select(r => r.Text.Trim()));
        // A song sheet's lines also show bar by bar while recording: those have to change with them.
        if (part.Section is { Cues.Lines.Count: > 0 } sec)
        {
            var bar = s.Arrangement.BarSeconds;
            var cues = words.Select((r, i) => (Text: r.Text.Trim(), Bar: humOverBand && r.Hum is { } h
                    ? Math.Clamp((int)Math.Floor((humFrom + h.Start) / bar + 0.25) + 2 - sec.StartBar, 1, sec.Bars)
                    : 1 + i * sec.Bars / words.Count))
                // One cue shows at a time, so short lines that start in the same bar share it.
                .GroupBy(l => l.Bar).Select(g => new LyricCue(g.Key, string.Join(" / ", g.Select(l => l.Text)))).ToList();
            s.Arrangement = s.Arrangement with
            {
                Sections = s.Arrangement.Sections.Select(x => x.StartBar == sec.StartBar ? x with { Cues = x.Cues! with { Lines = cues } } : x).ToList(),
            };
        }
        Library.Save(s);
        StopAll();
        LyricsOpen = false;
        PositionSeconds = 0;
        LastSummary = $"{part.Title} has its words. Sing them when you're ready.";
        RefreshSong();
        RefreshCue();
    }
}
