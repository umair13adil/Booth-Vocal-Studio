using System.Collections.ObjectModel;
using Avalonia.Media;
using Booth.Core.Agent;
using Booth.Core.Audio;
using Booth.Core.Model;
using Booth.Core.Music;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Booth.App;

/// One line of the booth sheet in the editor. The words are the lyrics'; only the marks change here.
public sealed partial class SheetLineRow(MainViewModel owner, BoothSection section, int at) : ObservableObject
{
    BoothLine Line => section.Lines[at];
    public string Words => BoothSheet.Write(Line with { Cue = null, Words = Line.With(Breath.None).WithHold(false).Words })
        .Replace("**", "").Replace("*", "");
    public FontStyle Slant => Line.Tone == Tone.Soft ? FontStyle.Italic : FontStyle.Normal;
    public string BreathMark => Line.Breath switch { Breath.Quick => "/", Breath.Full => "//", _ => "·" };
    public bool Breathes => Line.Breath != Breath.None;
    public bool Holds => Line.Hold;
    public string ToneLabel => Line.Tone switch { Tone.Loud => "LOUD", Tone.Soft => "Soft", _ => Line.Words.Any(w => w.Tone != Tone.Normal) ? "Mixed" : "Normal" };
    public bool Toned => ToneLabel != "Normal";
    public string Cue
    {
        get => Line.Cue ?? "";
        set { if (value != Cue) Set(Line with { Cue = string.IsNullOrWhiteSpace(value) ? null : value }, words: false); }
    }

    void Set(BoothLine line, bool words = true)
    {
        section.Lines[at] = line;
        if (words) foreach (var n in new[] { nameof(Words), nameof(Slant), nameof(BreathMark), nameof(Breathes), nameof(Holds), nameof(ToneLabel), nameof(Toned) }) OnPropertyChanged(n);
        owner.SheetEdited();
    }
    [RelayCommand] void NextBreath() => Set(Line.With((Breath)(((int)Line.Breath + 1) % 3)));
    [RelayCommand] void ToggleHold() => Set(Line.WithHold(!Line.Hold));
    [RelayCommand] void NextTone() => Set(Line.With(ToneLabel == "Mixed" ? Tone.Normal : (Tone)(((int)Line.Tone + 1) % 3)));
}

public sealed class SheetPartRow(MainViewModel owner, BoothSheet sheet, int at)
{
    public string Name => sheet.Sections[at].Name;
    public string Cue
    {
        get => sheet.Sections[at].Cue;
        set { if (value is not null && value != Cue) { sheet.Sections[at] = sheet.Sections[at] with { Cue = value.Trim() }; owner.SheetEdited(); } }
    }
    public string Notes => string.Join(" · ", sheet.Sections[at].Notes);
    public bool HasNotes => Notes.Length > 0;
    public List<SheetLineRow> Lines { get; } = Enumerable.Range(0, sheet.Sections[at].Lines.Count).Select(i => new SheetLineRow(owner, sheet.Sections[at], i)).ToList();
}

/// One row of the take log.
public sealed class TakeLogRow(MainViewModel owner, LogRow row, List<string> leads, string pick)
{
    public string Part => row.Part;
    public List<string> Leads { get; } = leads;
    public string Double { get => row.Double; set { if (value is not null && value != row.Double) { row.Double = value; owner.LogEdited(); } } }
    public string Harmonies { get => row.Harmonies; set { if (value is not null && value != row.Harmonies) { row.Harmonies = value; owner.LogEdited(); } } }
    public string Notes { get => row.Notes; set { if (value is not null && value != row.Notes) { row.Notes = value; owner.LogEdited(); } } }
    public string NotesHint { get; } = pick.Length > 0 ? $"Best: {pick}" : "Notes";
}

// The vocal booth sheet: lyrics → marks for the singer → a dark screen that moves with the beat → a log of the takes.
public sealed partial class MainViewModel
{
    BoothSheet? vocalSheet;
    double? backingLength;
    string? backingMeasured;

    [ObservableProperty] bool boothOpen;
    [ObservableProperty] bool inBooth;
    [ObservableProperty] bool logTab;
    [ObservableProperty] SheetTimeline? timeline;
    [ObservableProperty] string? sheetNote;
    public ObservableCollection<SheetPartRow> SheetParts { get; } = [];
    public ObservableCollection<TakeLogRow> LogRows { get; } = [];
    public ObservableCollection<string> LogTakes { get; } = [];

    public bool HasBoothSheet => vocalSheet is not null;
    public bool NoBoothSheet => !HasBoothSheet;
    public bool ShowMarks => HasBoothSheet && !LogTab;
    public bool ShowLog => HasBoothSheet && LogTab;
    public bool HasLyricsText => !string.IsNullOrWhiteSpace(Song?.Lyrics);
    public bool CanMakeSheet => HasLyricsText && !IsBusy;
    public string SheetSummary => vocalSheet?.Summary ?? "";
    public string Vocalist
    {
        get => Song?.Vocalist ?? "";
        set { if (Song is { } s && value is not null && value != Vocalist) { s.Vocalist = value.Trim().Length > 0 ? value.Trim() : null; LogEdited(); } }
    }
    public string SheetHeaderLine => Song is { } s && TakeLog.Header(s, KnowsBeat) is var h
        ? string.Join("  ·  ", new[] { h.BpmKey, $"Vocal chain: {h.Chain}", $"Tuning: {h.Tuning}" }.Where(x => x.Length > 0)) : "";
    bool AiReady => Settings.Local || Settings.Agent().Ready;
    public string MakeSheetLabel => AiReady ? "Make my booth sheet" : "Make it without AI";
    /// The rules-only button, for when there is an AI to choose instead.
    public bool OffersQuickMarks => AiReady;
    SheetAsk? AskForSheet => Song is { } s && HasLyricsText
        ? new SheetAsk(s.Lyrics, s.Title, KnowsBeat ? $"{s.Arrangement.ExactBpm:0.#} BPM / {s.Arrangement.Key.LongName}" : "not known yet", string.Join(". ", new[] { s.Arrangement.Genre.Title(), s.Vibe }.Where(x => x.Length > 0)))
        : null;
    public string MakeSheetCost
    {
        get
        {
            if (!AiReady) return "Booth marks breaths, holds and choruses by its own rules. Add an AI in Settings for marks that follow the meaning.";
            if (Settings.Local) return "🔒 Your lyrics stay on this PC. Free.";
            if (AskForSheet is not { } ask) return "";
            var (lo, hi) = SheetWriter.Estimate(ask);
            var cost = Pricing.Money(Pricing.Cost(new TokenUse(hi / 3, hi * 2 / 3), AgentPrice));
            return $"☁ {Settings.Agent().Provider.Name} gets your lyrics, the song's name, tempo, key and style. About {TokenUse.Short(lo)}–{TokenUse.Short(hi)} tokens{(cost.Length > 0 ? $" (up to {cost})" : "")}.";
        }
    }

    /// Booth knows the bars of a song it made the band for; a guided song finds its tempo later.
    bool KnowsBeat => Song is { Guide: null };
    string? SingTo => Song is not { } s ? null
        : s.Guide is null ? (File.Exists(Booth.Core.Producer.GuideFile(s)) ? Booth.Core.Producer.GuideFile(s) : null)
        : s.BackingFile is { } b && File.Exists(b) ? b : null;
    public bool CanEnterBooth => HasBoothSheet && !IsBusy && SingTo is not null;
    public string EnterBoothTip => SingTo is not null ? "Full screen: the words move and light up with the music"
        : Song?.Guide is null ? "Booth hasn't rendered the band yet. Check the studio engine in Settings." : "The words need music to move with. Start from the band, or sing over a song.";

    partial void OnLogTabChanged(bool value) { if (value) RefreshLog(); RaiseSheet(); }
    partial void OnBoothOpenChanged(bool value) => RaiseSheet();

    void RaiseSheet()
    {
        foreach (var n in new[]
                 {
                     nameof(HasBoothSheet), nameof(NoBoothSheet), nameof(ShowMarks), nameof(ShowLog), nameof(HasLyricsText), nameof(CanMakeSheet), nameof(SheetSummary),
                     nameof(Vocalist), nameof(SheetHeaderLine), nameof(MakeSheetLabel), nameof(OffersQuickMarks), nameof(MakeSheetCost), nameof(CanEnterBooth),
                     nameof(EnterBoothTip), nameof(TimingLine), nameof(LyricsText),
                 })
            OnPropertyChanged(n);
    }

    // ---------- the sheet ----------

    [RelayCommand]
    void OpenBoothSheet()
    {
        if (Song is null || Recording || IsBusy) return;
        StopAll();
        LyricNote = null;
        SheetNote = null;
        LogTab = false;
        LoadSheet();
        BoothOpen = true;
    }

    [RelayCommand]
    void CloseBoothSheet()
    {
        if (!BoothOpen || IsBusy) return;
        KeepSheet();
        BoothOpen = false;
    }

    /// Reads the song's sheet. When the words changed since, lines that are still there keep their marks.
    void LoadSheet()
    {
        vocalSheet = null;
        if (Song is { BoothSheet: { } text } s && HasLyricsText)
        {
            var read = BoothSheet.Read(text, s.Lyrics);
            if (!read.Fits(s.Lyrics))
            {
                read = read.Follow(s.Lyrics);
                s.BoothSheet = read.Body;
                SheetNote = "Your words changed, so Booth fitted the sheet to them. Lines that stayed keep their marks.";
                SongLyricsTyped();
            }
            if (read.Lines.Any()) vocalSheet = read;
        }
        ShowSheet();
    }

    void ShowSheet()
    {
        SheetParts.Clear();
        if (vocalSheet is { } sh)
            for (var i = 0; i < sh.Sections.Count; i++) SheetParts.Add(new SheetPartRow(this, sh, i));
        RefreshTimeline();
        if (LogTab) RefreshLog();
        RaiseSheet();
    }

    void RefreshTimeline() => Timeline = Song is { } s && vocalSheet is { } sh
        ? SheetTimeline.For(sh, s.Arrangement, s.LineTaps, KnowsBeat, KnowsBeat ? 0 : BackingLength(s)) : null;

    double BackingLength(Song s)
    {
        if (s.BackingFile is not { } b || !File.Exists(b)) return s.CurrentTake?.Seconds ?? 180;
        if (backingMeasured == b && backingLength is { } known) return known;
        try { var w = WavFile.DurationSeconds(b); backingLength = w; backingMeasured = b; return w; }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { return s.Guide?.BackingSeconds ?? 180; }
    }

    /// A mark or cue changed by hand: kept with the song after a pause, like typed words.
    public void SheetEdited()
    {
        if (Song is not { } s || vocalSheet is not { } sh) return;
        s.BoothSheet = sh.Body;
        RefreshTimeline();
        OnPropertyChanged(nameof(SheetSummary));
        SongLyricsTyped();
    }
    public void LogEdited() => SongLyricsTyped();

    /// Saves the song, and the sheet with the saved lyrics the words came from.
    void KeepSheet()
    {
        FlushLyrics();
        if (Song is not { BoothSheet: not null } s || LinkedLyrics is not { } l || l.BoothSheet == s.BoothSheet) return;
        try { LyricBook.KeepSheet(Producer.LibraryRoot, s, l); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { Error = $"Booth couldn't save the sheet with your lyrics: {x.Message}"; }
    }

    void UseSheet(BoothSheet made, string? note)
    {
        if (Song is not { } s) return;
        vocalSheet = made;
        s.BoothSheet = made.Body;
        SheetNote = note;
        ShowSheet();
        SongLyricsTyped();
        KeepSheet();
    }

    /// The singer pasted or opened a finished sheet: its words become the lyrics, its marks the sheet.
    bool TookFinishedSheet()
    {
        if (Song is not { } s || !BoothSheet.LooksLike(s.Lyrics)) return false;
        var text = s.Lyrics;
        var read = BoothSheet.Read(text);
        if (!read.Lines.Any()) return false;
        s.Lyrics = read.PlainText;
        s.Vocalist ??= BoothSheet.HeaderOf(text).Vocalist;
        OnPropertyChanged(nameof(LyricsText));
        UseSheet(read, "That was already a booth sheet, so Booth kept its marks.");
        return true;
    }

    [RelayCommand]
    async Task MakeSheet()
    {
        if (Song is not { } s || !CanMakeSheet || TookFinishedSheet()) return;
        if (!AiReady) { QuickMarks(); return; }
        if (AskForSheet is not { } ask) return;
        SheetNote = null;
        await WithWriter(s, "making the booth sheet", SheetWriter.Estimate(ask), async (call, _, ct) =>
        {
            var got = await SheetWriter.WriteAsync(call, ask, ct);
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (Song?.Id != s.Id) return;
                UseSheet(got.Sheet, got.OwnMarks == 0 ? "Every word checked: they are exactly yours."
                    : $"The AI changed words in {LyricItem.Count(got.OwnMarks, "line")}, so Booth marked {(got.OwnMarks == 1 ? "it" : "them")} itself. Your words are unchanged.");
            });
            return (got.Usage, got.Calls);
        }, SheetWriter.Room(ask.Lyrics), 0.2);
        RaiseSheet();
    }

    [RelayCommand]
    void QuickMarks()
    {
        if (Song is not { } s || !CanMakeSheet || TookFinishedSheet()) return;
        var made = BoothSheet.Simple(s.Lyrics);
        if (!made.Lines.Any()) { SheetNote = "Booth found no lines to sing there."; return; }
        UseSheet(made, "Marked by Booth's own rules. Change anything that doesn't fit.");
    }

    [RelayCommand]
    void StartSheetOver() => Confirm("Make the sheet again?", "This drops the marks and cues you have now. Your lyrics and takes stay.", "Start over", () =>
    {
        if (Song is { } s) s.BoothSheet = null;
        vocalSheet = null;
        SheetNote = null;
        LogTab = false;
        ShowSheet();
        SongLyricsTyped();
        return Task.CompletedTask;
    }, cancel: "Keep it");

    /// The window shows a file picker for a text file with lyrics.
    public event Action? PickLyricsFileRequested;
    [RelayCommand] void PickLyricsFile() => PickLyricsFileRequested?.Invoke();

    public void OpenLyricsText(string path)
    {
        try
        {
            if (new FileInfo(path).Length > 200_000) { SheetNote = "That file is too big to be lyrics."; return; }
            LyricsText = File.ReadAllText(path).ReplaceLineEndings("\n").Trim();
            if (!TookFinishedSheet()) SheetNote = $"Opened {Path.GetFileName(path)}.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { SheetNote = $"Booth couldn't open that file: {e.Message}"; }
        RaiseSheet();
    }

    [RelayCommand]
    void SaveSheetFile()
    {
        if (Song is not { } s || vocalSheet is not { } sh || Timeline is not { } time) return;
        FlushLyrics();
        var file = Path.Combine(s.Folder, "Vocal booth sheet.md");
        try { File.WriteAllText(file, TakeLog.Markdown(s, sh, time)); SheetNote = $"Saved as {file}"; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { SheetNote = $"Booth couldn't save the file: {e.Message}"; }
    }

    // ---------- a new song from a pasted vocal sheet ----------

    public bool HasVocalSheet => sheetPlan is null && BoothSheet.LooksLike(SheetText) && BoothSheet.Read(SheetText).Lines.Any();
    (Genre Genre, MusicalKey Key, int Bpm) VocalSheetSong
    {
        get { var h = BoothSheet.HeaderOf(SheetText); return (NewGenre, h.Key ?? NewKey, h.Bpm ?? NewBpm); }
    }
    public string VocalSheetLine
    {
        get
        {
            if (!HasVocalSheet) return "";
            var read = BoothSheet.Read(SheetText);
            var (_, key, bpm) = VocalSheetSong;
            return $"{LyricItem.Count(read.Lines.Count(), "line")} in {LyricItem.Count(read.Sections.Count(x => x.Lines.Count > 0), "part")}, and no chords. Booth sets up a song with the same parts, a click and guide chords in {key.LongName} at {bpm} BPM, and you sing from the sheet.";
        }
    }

    async Task StartFromVocalSheet()
    {
        if (!HasVocalSheet) return;
        var text = SheetText;
        var read = BoothSheet.Read(text);
        var head = BoothSheet.HeaderOf(text);
        var (genre, key, bpm) = VocalSheetSong;
        var title = string.IsNullOrWhiteSpace(NewTitle) || NewTitle == "Midnight in A minor" ? head.Title ?? LyricBook.TitleFrom(read.PlainText) : NewTitle;
        Song? made = null;
        await Run("Setting up the booth", async ct =>
        {
            made = await Producer.StartSongAsync(title, "From a vocal booth sheet", genre, key, bpm, ct, SheetTimeline.FormFor(read, bpm));
            made.Lyrics = read.PlainText;
            made.BoothSheet = read.Body;
            made.Vocalist = head.Vocalist;
            Library.Save(made);
        });
        RefreshSongs();
        if (made is null) return;
        Steps.Clear();
        Transcript.Clear();
        LastSummary = $"Your song has the sheet's parts, with a click and guide chords in {key.LongName}.";
        Song = made;
        Screen = Screen.Record;
        OpenBoothSheet();
    }

    // ---------- the booth screen ----------

    readonly SmoothClock boothClock = new();
    readonly System.Diagnostics.Stopwatch frames = System.Diagnostics.Stopwatch.StartNew();
    [ObservableProperty] bool tapping;
    readonly List<double> taps = [];

    public double BoothTextSize => Settings.BoothTextSize;
    public bool BoothIdle => !Recording && !Tapping;
    public bool BoothMoving => Recording || Rolling;
    /// The line to tap next, or -1 when not tapping.
    public int TapLineAt => Tapping ? taps.Count : -1;
    public Take? MarkedTake => BoothIdle && !Rolling && Song is { CurrentTake: { } t } s && TakeLog.Current(s, t) ? t : null;
    public string BoothPlayLabel => Rolling ? "Stop" : "Play";
    public string BoothRecordLabel => Recording ? "Stop" : "Record";
    public string BoothHint => Recording ? $"Recording take {(Song?.Takes.Count ?? 0) + 1}. Esc stops and keeps it."
        : Tapping ? "Press Space each time a line starts. Backspace takes the last one back."
        : MarkedTake is { } t ? $"How was take {t.Number}? Click the box beside a line: good, or redo. Click a line to jump there."
        : Timeline is { Tapped: true } ? "The lines start where you tapped." : "Line timing is Booth's estimate. Lines come in at the wrong moment? Tap them once.";
    public bool HasTaps => Timeline is { Tapped: true };
    public string TimingLine => Timeline is not { } t ? "" : string.Join(" ", new[]
    {
        t.Tapped ? "Lines start where you tapped." : "Line timing is estimated from the song's bars and your syllables. Tap along in the booth to set it exactly.",
    }.Concat(t.Notes));

    void RaiseBooth()
    {
        foreach (var n in new[]
                 {
                     nameof(BoothTextSize), nameof(BoothIdle), nameof(BoothMoving), nameof(TapLineAt), nameof(MarkedTake), nameof(BoothPlayLabel), nameof(BoothRecordLabel),
                     nameof(BoothHint), nameof(TimingLine), nameof(HasTaps),
                 })
            OnPropertyChanged(n);
    }
    /// Playing or recording started or ended. A song that ends while tapping keeps the taps.
    void BoothMoved()
    {
        if (Tapping && !Rolling) StopTapping(true);
        if (InBooth) RaiseBooth();
    }
    partial void OnTappingChanged(bool value) => RaiseBooth();
    partial void OnTimelineChanged(SheetTimeline? value) => RaiseBooth();
    partial void OnInBoothChanged(bool value) { boothClock.Reset(); RaiseBooth(); }

    /// Where the song is, as heard, for the frame being drawn.
    public double BoothNow()
    {
        if (Audio.Playing) return boothClock.Next(Audio.Heard - playOffset, frames.Elapsed.TotalSeconds);
        boothClock.Reset();
        return Audio.Recording ? recordClock.Elapsed.TotalSeconds : PositionSeconds;
    }

    [RelayCommand]
    void EnterBooth()
    {
        if (!CanEnterBooth) return;
        StopAll();
        KeepSheet();
        LoopPart = null;
        PositionSeconds = 0;
        InBooth = true;
    }

    /// Esc: one step back. It stops a recording and keeps the take, then leaves.
    [RelayCommand]
    void LeaveBooth()
    {
        if (Tapping) { StopTapping(false); return; }
        if (Recording) { _ = BoothRecord(); return; }
        StopAll();
        FlushLyrics();
        InBooth = false;
        if (LogTab) RefreshLog();
    }

    [RelayCommand]
    async Task BoothPlay()
    {
        if (Recording || Tapping || IsBusy) return;
        if (Rolling) StopAll();
        else if (HasTakes) await ListenBack();
        else if (Song is { } s && await GuideReady(s)) PlayBacking(PositionSeconds);
        RaiseBooth();
    }

    void PlayBacking(double from)
    {
        if (SingTo is { } file) PlayFile(file, "The band", from);
    }

    [RelayCommand]
    async Task BoothRecord()
    {
        if (Tapping || IsBusy || Song is not { } s) return;
        if (!Recording)
        {
            StopAll();
            if (!await GuideReady(s)) { RaiseBooth(); return; }
        }
        ToggleRecord();
        if (!Recording) PositionSeconds = 0;
        RaiseBooth();
    }

    [RelayCommand] void BoothBigger() => ResizeBooth(0.1);
    [RelayCommand] void BoothSmaller() => ResizeBooth(-0.1);
    void ResizeBooth(double by)
    {
        Settings.BoothTextSize = Math.Clamp(Math.Round(Settings.BoothTextSize + by, 1), 0.6, 1.6);
        Settings.Save();
        RaiseBooth();
    }

    public void JumpToLine(int line)
    {
        if (BoothIdle && Timeline is { } t && line >= 0 && line < t.Lines.Count) { boothClock.Reset(); SeekSeconds(t.Lines[line].Start); }
    }

    /// Nothing → good → redo → nothing, on the take that's in the song.
    public void MarkLine(int line)
    {
        if (MarkedTake is not { } t) return;
        TakeLog.Mark(t, line, (LineMark)(((int)TakeLog.MarkOf(t, line) + 1) % 3));
        LogEdited();
    }

    // ---------- tapping the lines ----------

    [RelayCommand]
    async Task StartTapping()
    {
        if (!BoothIdle || IsBusy || Timeline is null || SingTo is null || Song is not { } s || !await GuideReady(s)) return;
        StopAll();
        taps.Clear();
        PositionSeconds = 0;
        PlayBacking(0);
        Tapping = true;
    }

    [RelayCommand]
    void TapLine()
    {
        if (!Tapping || Timeline is not { } t || !Audio.Playing) return;
        var at = Audio.Heard - playOffset;
        if (taps.Count > 0 && at < taps[^1] + 0.15) return;   // a key that repeats
        taps.Add(Math.Max(0, at));
        RaiseBooth();
        if (taps.Count == t.Lines.Count) StopTapping(true);
    }

    [RelayCommand] void Untap() { if (Tapping && taps.Count > 0) { taps.RemoveAt(taps.Count - 1); RaiseBooth(); } }
    [RelayCommand] void KeepTaps() => StopTapping(true);

    /// Lines that weren't tapped keep their estimate, after the tapped ones.
    void StopTapping(bool keep)
    {
        if (!Tapping) return;
        Tapping = false;
        StopAll();
        if (keep && taps.Count > 0 && Song is { } s && Timeline is { } t)
        {
            var starts = taps.ToList();
            for (var i = starts.Count; i < t.Lines.Count; i++) starts.Add(Math.Max(t.Lines[i].Start, starts[^1] + 1));
            s.LineTaps = new LineTaps { Starts = starts, Bpm = KnowsBeat ? s.Arrangement.ExactBpm : null, Words = t.Words };
            RefreshTimeline();
            LogEdited();
        }
        taps.Clear();
        PositionSeconds = 0;
        RaiseBooth();
    }

    [RelayCommand]
    void ForgetTaps()
    {
        if (Song is not { LineTaps: not null } s || !BoothIdle) return;
        s.LineTaps = null;
        RefreshTimeline();
        LogEdited();
    }

    // ---------- take log ----------

    [RelayCommand] void ShowMarksTab() => LogTab = false;
    [RelayCommand] void ShowLogTab() => LogTab = true;

    void RefreshLog()
    {
        LogRows.Clear();
        LogTakes.Clear();
        if (Song is not { } s || Timeline is not { } time) return;
        // The latest takes that fit; the saved file has them all.
        var takes = s.Takes.Skip(Math.Max(0, s.Takes.Count - 3)).ToList();
        for (var i = 0; i < 3; i++) LogTakes.Add($"Lead take {(i < takes.Count ? takes[i].Number : takes.Count > 0 ? takes[^1].Number + i - takes.Count + 1 : i + 1)}");
        foreach (var (part, name) in TakeLog.Parts(time))
        {
            var leads = Enumerable.Range(0, 3).Select(i => i < takes.Count ? TakeLog.Cell(s, time, part, takes[i]) : "").ToList();
            LogRows.Add(new TakeLogRow(this, TakeLog.Row(s, name), leads, TakeLog.Pick(s, time, part) is { } best ? $"take {best.Number}" : ""));
        }
    }
}
