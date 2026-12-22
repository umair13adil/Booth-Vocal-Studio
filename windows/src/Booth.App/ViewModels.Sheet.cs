using System.Collections.ObjectModel;
using Avalonia.Media;
using Booth.Core.Model;
using Booth.Core.Music;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Booth.App;

public sealed class TempoChoice(TempoOption v, string t) : Choice<TempoOption>(v, t);

/// One row of the sheet preview: "Hook / Matla · 8 · Dm Dm Bb Bb Gm Gm C A7 · 2 lyric cues".
public sealed record SheetRow(string Name, string Bars, string Chords, string Cues, bool Big);

// The song sheet flow: paste a sheet → Booth's reading of it → band → sound check → record.
public sealed partial class MainViewModel
{
    SheetPlan? sheetPlan;
    [ObservableProperty] string sheetText = "";
    [ObservableProperty] string? sheetError;
    public ObservableCollection<TempoChoice> TempoChips { get; } = [];
    public ObservableCollection<SheetRow> SheetRows { get; } = [];
    public ObservableCollection<string> SheetNotes { get; } = [];

    public bool SheetMode => StartMode == "sheet";
    public bool NotSheetMode => !SheetMode;
    public bool HasSheetPlan => sheetPlan is not null;
    public bool HasSheetError => SheetError is not null;
    public string SheetHeadline => sheetPlan is { } p
        ? $"{p.Key.LongName}{(p.KeyGuessed ? " (guessed)" : "")} · {p.TimeSignature} · {p.TotalBars} bars" : "";
    public string SheetGroove => sheetPlan?.Groove is { } g ? $"Drums: {g.Summary}" : "Drums: Booth's groove for the genre";
    public string SheetKeys => sheetPlan is { } p ? $"Keys: {p.KeysSound}" : "";
    public string SheetBandLine => sheetPlan is { } p
        ? $"Booth will add keys ({p.KeysSound.ToLowerInvariant()}), bass and drums for {p.TotalBars} bars" : HasVocalSheet ? "The band comes after your first take" : "Paste a sheet to see the band";
    TempoOption? ChosenTempo => TempoChips.FirstOrDefault(c => c.IsSelected)?.Value ?? sheetPlan?.Tempos.FirstOrDefault();

    partial void OnSheetTextChanged(string value)
    {
        var oldSuggestion = sheetPlan?.SuggestedTitle;
        if (string.IsNullOrWhiteSpace(value)) { sheetPlan = null; SheetError = null; }
        else
        {
            try { sheetPlan = SongSheet.Parse(value); SheetError = null; }
            catch (Exception e) { sheetPlan = null; SheetError = BoothSheet.LooksLike(value) ? null : e.Message; }
        }
        if (sheetPlan is { } p)
        {
            if (string.IsNullOrWhiteSpace(NewTitle) || NewTitle == oldSuggestion || NewTitle == "Midnight in A minor") NewTitle = p.SuggestedTitle;
            var keep = ChosenTempo?.Bpm;
            TempoChips.Clear();
            foreach (var t in p.Tempos) TempoChips.Add(new TempoChoice(t, $"{t.Bpm} BPM · {t.Genre.Title()}"));
            (TempoChips.FirstOrDefault(c => c.Value.Bpm == keep) ?? TempoChips[0]).IsSelected = true;
            SheetRows.Clear();
            foreach (var sec in p.Sections) SheetRows.Add(new SheetRow(sec.Name, $"{sec.Bars}", p.ChordLine(sec), SectionCueText(sec), sec.IsBig));
            SheetNotes.Clear();
            foreach (var n in p.Notes) SheetNotes.Add("• " + n);
        }
        else { TempoChips.Clear(); SheetRows.Clear(); SheetNotes.Clear(); }
        foreach (var n in new[] { nameof(HasSheetPlan), nameof(SheetHeadline), nameof(SheetGroove), nameof(SheetKeys), nameof(SheetBandLine), nameof(CanStart), nameof(HasVocalSheet), nameof(VocalSheetLine), nameof(StartLabel) })
            OnPropertyChanged(n);
    }
    partial void OnSheetErrorChanged(string? value) => OnPropertyChanged(nameof(HasSheetError));

    static string SectionCueText(Section s)
    {
        if (s.Cues is not { } c) return "";
        var parts = new List<string>();
        if (c.BassFromBar is { } b) parts.Add($"bass from bar {b}");
        if (c.SparseDrumBars > 0) parts.Add($"no hats for {c.SparseDrumBars} bars");
        if (c.DropOutBeat is not null) parts.Add("band stops at the end");
        if (c.SustainEnd) parts.Add("held last chord");
        if (c.Lines.Count > 0) parts.Add($"{c.Lines.Count} lyric cue{(c.Lines.Count == 1 ? "" : "s")}");
        return string.Join(" · ", parts);
    }

    [RelayCommand]
    void PickTempo(TempoChoice t)
    {
        foreach (var c in TempoChips) c.IsSelected = c == t;
    }

    async Task StartFromSheet()
    {
        if (sheetPlan is not { } plan || ChosenTempo is not { } tempo) return;
        Song? made = null;
        await Run("Booth is building your band from the sheet", async ct => made = await Producer.StartFromSheetAsync(plan, tempo, NewTitle, SheetText, ct, StartFresh));
        RefreshSongs();
        if (made is null) return;
        Steps.Clear();
        Transcript.Clear();
        LastSummary = $"Your band is ready: {plan.KeysSound.ToLowerInvariant()}, bass and drums in {plan.Key.LongName} at {tempo.Bpm} BPM.";
        Song = made;
        Screen = Screen.SoundCheck;
    }

    // ---------- sound check ----------

    public bool IsSoundCheck => Screen == Screen.SoundCheck;
    public bool SongHasSheet => Song?.Sheet is not null;
    [ObservableProperty] double micLevel;
    int goodMicFrames, loudFrames, noteFrames;
    [ObservableProperty] bool heardBand;
    public bool MicOk => goodMicFrames >= 20;
    public bool NoteOk => noteFrames >= 8;
    int TargetNote => Song is { } s ? 48 + s.Arrangement.Key.Root : 57;
    public string TargetNoteName => MusicalKey.Names[TargetNote % 12];
    public string NoteAsk => Song is { } s
        ? $"Hum or sing {TargetNoteName}, the home note of {s.Arrangement.Key.LongName}. Any octave is fine." : "";
    public IBrush MicBrush => new SolidColorBrush(MicLevel >= 0.98 ? BoothColors.Coral : MicLevel > 0.1 ? BoothColors.Mint : BoothColors.Haze);
    public string MicAdvice
    {
        get
        {
            if (!Audio.Listening) return "Booth can't open the mic. Check Windows sound settings.";
            if (loudFrames > 4 && MicLevel > 0.9) return "Too loud: it may distort. Turn the input gain down or step back a little.";
            if (MicOk) return "Sounds good. Keep this distance from the mic.";
            if (MicLevel < 0.04) return "Booth can't hear you yet. Check the input or move closer.";
            if (MicLevel < 0.1) return "A bit quiet. Turn the input gain up or come a little closer.";
            return "Keep singing…";
        }
    }
    double? LastPitch => Pitch.Items.LastOrDefault() is var m && !double.IsNaN(m) && m > 0 ? m : null;
    double? NoteOffset => LastPitch is { } m ? ((m - TargetNote) % 12 + 18) % 12 - 6 : null;
    public string HeardNote => LastPitch is { } m ? MusicalKey.Names[((int)Math.Round(m) % 12 + 12) % 12] : "–";
    public string NoteAdvice => NoteOk ? "Right on it. That's where the song lives."
        : NoteOffset is not { } off ? "Waiting for your voice…"
        : Math.Abs(off) <= 0.5 ? "Hold it…" : off > 0 ? "A little high. Slide down." : "A little low. Slide up.";
    public string SoundCheckFooter => MicOk && HeardBand && NoteOk
        ? "All set. Booth starts from the top: the intro counts you in."
        : "You can record any time. The checks just help the first take sound good.";
    public string SoundCheckBand => Song is { } s
        ? $"{s.Arrangement.Key.LongName} · {s.Arrangement.Bpm} BPM · {s.Arrangement.Genre.Title()}" : "";
    public string SoundCheckGroove => Song?.Arrangement.Groove?.Summary ?? "";
    public string PlayBandLabel => Rolling && IsSoundCheck ? "Stop" : "Play the band";

    void ResetSoundCheck()
    {
        goodMicFrames = loudFrames = noteFrames = 0;
        HeardBand = false;
        Pitch.Clear();
        RaiseSoundCheck();
    }

    /// Another mic: what the sound check heard from the last one doesn't count.
    internal void MicSwitched()
    {
        goodMicFrames = loudFrames = 0;
        MicLevel = 0;
        RaiseSoundCheck();
    }

    readonly SilentMicWatch takeWatch = new();
    string? silentTake;

    /// A take with no sound at all is lost, so say it while the singer can still stop. It goes away once they are heard.
    void WatchTake(float peak)
    {
        takeWatch.Feed(peak, AudioIO.LevelSeconds);
        if (takeWatch.Silent) { if (silentTake is null) Error = silentTake = Booth.Core.Model.Mics.SilentNote(AudioIO.MicName); }
        else if (silentTake is not null) { if (Error == silentTake) Error = null; silentTake = null; }
    }

    void OnMicLevel(float peak)
    {
        MicLevel = peak;
        MicPicker.Heard(peak, AudioIO.LevelSeconds);
        if (Recording) WatchTake(peak);
        if (!IsSoundCheck) return;
        if (peak > 0.1 && peak < 0.98) goodMicFrames++;
        if (peak >= 0.98) loudFrames++;
        if (NoteOffset is { } off && Math.Abs(off) <= 0.5) noteFrames++;
        RaiseSoundCheck();
    }

    void RaiseSoundCheck()
    {
        foreach (var n in new[] { nameof(MicOk), nameof(NoteOk), nameof(MicAdvice), nameof(MicBrush), nameof(HeardNote), nameof(NoteAdvice),
                     nameof(SoundCheckFooter), nameof(NoteAsk), nameof(TargetNoteName), nameof(SoundCheckBand), nameof(SoundCheckGroove),
                     nameof(PlayBandLabel), nameof(SongHasSheet) })
            OnPropertyChanged(n);
    }

    partial void OnHeardBandChanged(bool value) => RaiseSoundCheck();

    /// Plays the guide (the whole band and the click) from the first chorus so the singer can set headphone volume.
    [RelayCommand]
    async Task PlaySoundCheck()
    {
        if (Rolling) { Audio.StopPlayback(); Rolling = false; RaiseSoundCheck(); return; }
        if (Song is not { } s || !await GuideReady(s) || Screen != Screen.SoundCheck) return;
        var guide = Booth.Core.Producer.GuideFile(s);
        if (!File.Exists(guide)) { Error = "Booth hasn't rendered the band yet. Check the studio engine in Settings."; return; }
        var chorus = s.Arrangement.Sections.FirstOrDefault(x => x.Kind == SectionKind.Chorus);
        var from = chorus is null ? 0 : (chorus.StartBar - 1) * s.Arrangement.BarSeconds;
        playOffset = 0;
        Audio.Play(guide, TimeSpan.FromSeconds(from));
        Rolling = true;
        HeardBand = true;
    }

    [RelayCommand]
    void RecordNow()
    {
        Audio.StopPlayback();
        Rolling = false;
        Screen = Screen.Record;
        ToggleRecord();
    }

    [RelayCommand] void SkipSoundCheck() { Audio.StopPlayback(); Rolling = false; Screen = Screen.Record; }
    [RelayCommand] void OpenSoundCheck() { if (!Recording) { Audio.StopPlayback(); Rolling = false; Screen = Screen.SoundCheck; } }

    // ---------- lyric cues while recording ----------

    [ObservableProperty] string? cueTitle;
    [ObservableProperty] string? cueText;
    [ObservableProperty] string? cueHint;
    [ObservableProperty] string? cueNext;
    public bool HasCue => CueText is not null;
    public bool HasCueHint => CueHint is not null;
    public bool HasCueNext => CueNext is not null;

    void RefreshCue()
    {
        string? title = null, text = null, hint = null, next = null;
        if (Song is { } s)
        {
            var a = s.Arrangement;
            var bar = CurrentBar;
            var all = a.Sections.SelectMany(sec => (sec.Cues?.Lines ?? []).Select(l => (Bar: sec.StartBar + l.Bar - 1, Sec: sec, Line: l))).ToList();
            var now = all.LastOrDefault(x => x.Bar <= bar && bar < x.Sec.EndBar);
            var after = all.FirstOrDefault(x => x.Bar > bar);
            if (now.Line is not null)
            {
                title = $"SING NOW · {now.Sec.Name.ToUpperInvariant()}";
                text = now.Line.Text; hint = now.Line.Hint;
                if (after.Line is not null) next = $"Next in {after.Bar - bar} bar{(after.Bar - bar == 1 ? "" : "s")}: {after.Line.Text}";
            }
            else if (after.Line is not null)
            {
                title = $"COMING UP IN {after.Bar - bar} BAR{(after.Bar - bar == 1 ? "" : "S")} · {after.Sec.Name.ToUpperInvariant()}";
                text = after.Line.Text; hint = after.Line.Hint;
            }
        }
        OnPropertyChanged(nameof(SongHasSheet));
        if (text == CueText && title == CueTitle) return;
        CueTitle = title; CueText = text; CueHint = hint; CueNext = next;
        OnPropertyChanged(nameof(HasCue)); OnPropertyChanged(nameof(HasCueHint)); OnPropertyChanged(nameof(HasCueNext));
    }
}
