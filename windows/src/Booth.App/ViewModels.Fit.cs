using System.Collections.ObjectModel;
using Booth.Core.Audio;
using Booth.Core.Model;
using Booth.Core.Music;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Booth.App;

public sealed class PartChoice(Section v) : Choice<Section>(v, v.Name);

// "Fit to my voice": 1. the singer's range, 2. the tune (a try-out over the band, or the take they have),
// 3. the notes out of reach and a better key. Opened from Record and the sound check.
public sealed partial class MainViewModel
{
    enum Hearing { None, Range, Tune }

    Hearing hearing;
    string? fitFile;
    double fitFrom;
    bool fitHooked;
    /// The tune heard last, and for which song and take (0 = a try-out).
    (Guid Song, int Take, SungTune Tune)? fitTune;
    KeyAdvice? advice;

    [ObservableProperty] bool fitOpen;
    [ObservableProperty] string? fitNote;
    /// Semitones from the key the tune was sung in, as shown on the chart.
    [ObservableProperty] int fitShift;
    public ObservableCollection<PartChoice> FitParts { get; } = [];

    /// Songs made from a vocal (guided) already are in the key the singer chose by singing.
    public bool CanFit => Song is { Guide: null } && Screen is Screen.Record or Screen.SoundCheck;
    public bool CanOpenFit => CanFit && !Recording && !IsBusy;
    public VoiceRange? MyRange => Settings.VoiceRange;
    public bool HasMyRange => MyRange is not null;
    public bool HearingRange => hearing == Hearing.Range;
    public bool HearingTune => hearing == Hearing.Tune;
    public bool CanHearRange => !IsBusy && !HearingTune;
    public bool CanHearTune => !IsBusy && !HearingRange && HasMyRange;
    public bool FitListening => hearing != Hearing.None;
    SungTune? Tune => fitTune is { } t && t.Song == Song?.Id ? t.Tune : null;
    public bool FitChecked => HasMyRange && advice is not null && Song is { } s && advice.Now.Key == s.Arrangement.Key && Tune is not null;

    public string FitTeaser => FitChecked && advice is { } a ? KeyFitter.Title(a) + "."
        : $"Is {Song?.Arrangement.Key.LongName} right for you? Booth finds the notes that sit too high or low and suggests a better key.";
    public string RangeText => MyRange?.Name ?? "Not checked yet";
    public string RangeHint => HearingRange ? "Slide slowly from your lowest easy note up to your highest easy note, then press Done."
        : HasMyRange ? "Booth remembers this for every song. Fix an end with − and +, or check again if someone else is singing."
        : "One slow slide on “ah”, from your lowest easy note to your highest. Don't push: only notes you'd be happy to hold.";
    public string RangeButton => HearingRange ? "Done" : HasMyRange ? "Check again" : "Check my range";
    public string TuneText => HearingTune ? "Listening…" : Tune is { } t ? $"{t.Source} · {SungNotes.NoteName(t.Notes[0].Note)} to {SungNotes.NoteName(t.Notes[^1].Note)}" : "Not heard yet";
    public string TuneHint => HearingTune ? "Sing the tune along with the band, then press Done. If a note is out of reach, touch it lightly instead of skipping it."
        : "Headphones on. Pick the part with the highest or lowest notes and sing it over the band. Booth doesn't keep the recording.";
    public string TuneButton => HearingTune ? "Done" : Tune is null ? "Sing it" : "Sing it again";
    public string FitHeard => Pitch.Items.LastOrDefault(double.NaN) is var m && !double.IsNaN(m) ? SungNotes.NoteName((int)Math.Round(m)) : "–";

    public bool HasAdvice => advice is not null;
    public string AdviceTitle => advice is { } a ? KeyFitter.Title(a) : "";
    public string AdviceDetail => advice is { } a && MyRange is { } r ? KeyFitter.Detail(a, r) : "";
    KeyFit? Shown => advice is not null && Tune is { } t && MyRange is { } r ? KeyFitter.At(t, r, FitShift) : null;
    public IReadOnlyList<RangeNote> FitNotes => Tune?.Notes.Select(n => n with { Note = n.Note + FitShift }).ToList() ?? [];
    public string ShownKey => Shown?.Key.LongName ?? "";
    public string ShownLine => Shown is { } f && MyRange is { } r ? KeyFitter.Line(f, r) : "";
    public bool CanUseKey => Shown is { } f && Song is { } s && f.Key != s.Arrangement.Key && !IsBusy && !FitListening;
    public string UseKeyLabel => CanUseKey ? $"Use {ShownKey}" : $"The song is in {Song?.Arrangement.Key.LongName}";
    public string UseKeyHint => HasTakes ? "The band keeps its parts and moves to the new key. Your takes are kept, but you'll need to sing it again."
        : "The band keeps its parts, chords and sounds, and moves to the new key.";

    void RaiseFit()
    {
        foreach (var n in new[]
                 {
                     nameof(CanFit), nameof(CanOpenFit), nameof(MyRange), nameof(HasMyRange), nameof(HearingRange), nameof(HearingTune), nameof(CanHearRange),
                     nameof(CanHearTune), nameof(FitListening), nameof(FitChecked), nameof(FitTeaser), nameof(RangeText), nameof(RangeHint), nameof(RangeButton),
                     nameof(TuneText), nameof(TuneHint), nameof(TuneButton), nameof(FitHeard), nameof(HasAdvice), nameof(AdviceTitle), nameof(AdviceDetail),
                     nameof(FitNotes), nameof(ShownKey), nameof(ShownLine), nameof(CanUseKey), nameof(UseKeyLabel), nameof(UseKeyHint),
                 })
            OnPropertyChanged(n);
    }
    partial void OnFitShiftChanged(int value) => RaiseFit();

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName == nameof(Song)) Weigh();
        else if (e.PropertyName is nameof(Screen) or nameof(Busy) or nameof(Recording) or nameof(Arrangement)) RaiseFit();
    }

    /// Weighs the tune against the range again and shows the best key on the chart.
    void Weigh()
    {
        advice = Tune is { } t && MyRange is { } r && Song is { } s ? KeyFitter.Advise(t, r, s.Arrangement.Key) : null;
        FitShift = advice?.Best.Shift ?? 0;
        RaiseFit();
    }

    [RelayCommand]
    async Task OpenFit()
    {
        if (Song is not { } s || !CanOpenFit) return;
        StopAll();
        if (!fitHooked)
        {
            fitHooked = true;
            Pitch.Changed += () => Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (FitOpen) OnPropertyChanged(nameof(FitHeard)); });
        }
        FitNote = null;
        FitParts.Clear();
        foreach (var sec in s.Arrangement.Sections.Where(x => x.Kind is not (SectionKind.Intro or SectionKind.Outro))) FitParts.Add(new PartChoice(sec));
        if ((FitParts.FirstOrDefault(p => p.Value.Kind == SectionKind.Chorus) ?? FitParts.FirstOrDefault()) is { } first) first.IsSelected = true;
        Weigh();
        FitOpen = true;
        // A take is the whole tune: no need to try it out.
        if (s.CurrentTake is { } take && !(fitTune is { } f && f.Song == s.Id && f.Take == take.Number))
        {
            SungTune? heard = null;
            await Run("Booth is listening to your take", _ => { heard = Producer.TuneOfTake(s, take); return Task.CompletedTask; });
            TakeTune(s, take.Number, heard, "Booth couldn't make out the tune in your take. Sing a part of it here instead.");
        }
    }

    [RelayCommand]
    void CloseFit()
    {
        if (IsBusy) return;
        StopHearing();
        DeleteFitFile();
        FitOpen = false;
        PositionSeconds = 0;
        RaiseFit();
    }

    [RelayCommand] void PickFitPart(PartChoice p) { if (FitListening) return; foreach (var x in FitParts) x.IsSelected = x == p; }
    [RelayCommand] void FitDown() { if (advice is { } a) FitShift = Math.Max(a.Now.Shift - KeyFitter.Furthest, FitShift - 1); }
    [RelayCommand] void FitUp() { if (advice is { } a) FitShift = Math.Min(a.Now.Shift + KeyFitter.Furthest, FitShift + 1); }

    /// Nudges one end of the range by a semitone: "low-", "low+", "high-" or "high+".
    [RelayCommand]
    void NudgeRange(string end)
    {
        if (MyRange is not { } r || FitListening) return;
        var by = end.EndsWith('+') ? 1 : -1;
        var next = end.StartsWith("low") ? r with { Low = r.Low + by } : r with { High = r.High + by };
        if (next.High - next.Low < VoiceRange.Narrowest || next.Low < 24 || next.High > 96) return;
        SaveRange(next);
    }

    void SaveRange(VoiceRange r)
    {
        Settings.VoiceRange = r;
        Settings.Save();
        Weigh();
    }

    // ---------- listening ----------

    bool StartHearing(Hearing what, Song s)
    {
        FitNote = null;
        fitFile = Path.Combine(s.Folder, "Booth", what == Hearing.Range ? "range check.wav" : "tryout.wav");
        try { Audio.StartRecording(fitFile); }
        catch (Exception e) { FitNote = e.Message; fitFile = null; return false; }
        hearing = what;
        RaiseFit();
        return true;
    }

    void StopHearing()
    {
        if (!FitListening) return;
        Audio.StopRecording();
        Audio.StopPlayback();
        hearing = Hearing.None;
        RaiseFit();
    }

    /// These recordings are only measured, never kept.
    void DeleteFitFile()
    {
        try { if (fitFile is { } f) File.Delete(f); }
        catch (IOException) { }
        fitFile = null;
    }

    [RelayCommand]
    async Task CheckRange()
    {
        if (Song is not { } s || IsBusy) return;
        if (!HearingRange) { if (!FitListening) StartHearing(Hearing.Range, s); return; }
        StopHearing();
        if (fitFile is not { } file) return;
        VoiceRange? r = null;
        await Run("Finding your range", _ => { r = SungNotes.Range(VocalAnalyzer.Analyze(file)); return Task.CompletedTask; });
        DeleteFitFile();
        if (r is not null) { FitNote = null; SaveRange(r); return; }
        FitNote = "Booth didn't hear a full slide. Start low, go up slowly for about ten seconds, and keep the sound going.";
        RaiseFit();
    }

    [RelayCommand]
    async Task TryTune()
    {
        if (Song is not { } s || IsBusy) return;
        if (!HearingTune)
        {
            if (FitListening || !CanHearTune) return;
            if (!await GuideReady(s)) return;
            LoopPart = null;
            var part = FitParts.FirstOrDefault(p => p.IsSelected)?.Value;
            fitFrom = part is null ? 0 : (part.StartBar - 1) * s.Arrangement.BarSeconds;
            if (!StartHearing(Hearing.Tune, s)) return;
            playOffset = 0;
            var guide = Booth.Core.Producer.GuideFile(s);
            if (File.Exists(guide)) Audio.Play(guide, TimeSpan.FromSeconds(fitFrom));
            return;
        }
        StopHearing();
        if (fitFile is not { } file) return;
        SungTune? heard = null;
        await Run("Booth is listening to the tune", _ => { heard = Producer.TuneOfTryout(s, file, fitFrom); return Task.CompletedTask; });
        DeleteFitFile();
        TakeTune(s, 0, heard, "Booth didn't hear enough of the tune. Sing for at least five seconds.");
    }

    void TakeTune(Song s, int take, SungTune? heard, string nothing)
    {
        if (heard is null) FitNote = nothing;
        else if (heard.InKey < KeyFitter.SureInKey)
            FitNote = $"Only {heard.InKey}% of {(take == 0 ? "that" : $"take {take}")} was in {heard.Key.LongName}, so Booth can't judge the key from it. Turn the band up in your headphones and sing a part here.";
        else
        {
            FitNote = null;
            fitTune = (s.Id, take, heard);
        }
        Weigh();
    }

    // ---------- the new key ----------

    [RelayCommand]
    async Task UseKey()
    {
        if (Song is not { } s || Shown is not { } f || !CanUseKey) return;
        var key = f.Key;
        var moved = false;
        await Run($"Moving the band to {key.LongName}", async ct => { await Producer.SetKeyAsync(s, key, ct); moved = true; });
        if (!moved) { RaiseFit(); return; }   // the reason is in the error bar; the song is as it was
        RefreshSongs();
        Weigh();
        FitOpen = false;
        PositionSeconds = 0;
        if (IsSoundCheck) ResetSoundCheck();
        RaiseFit();
    }

    /// After a take: if some of it was out of the singer's range, say so while it's cheap to change the key.
    async Task SpotStrainAsync(Song s, Take take)
    {
        if (MyRange is not { } r || s.Guide is not null) return;
        try
        {
            var heard = await Task.Run(() => Producer.TuneOfTake(s, take));
            if (heard is null || heard.InKey < KeyFitter.SureInKey || Song?.Id != s.Id || Recording || FitOpen || s.CurrentTake?.Number != take.Number) return;
            fitTune = (s.Id, take.Number, heard);
            Weigh();
            if (Screen == Screen.Record && advice is { Move: true } a)
                LastSummary = $"Take {take.Number} saved. {KeyFitter.Detail(a, r)} Fit to my voice can move the song.";
        }
        catch (Exception e) when (e is IOException or InvalidDataException) { /* only a hint: the take itself is safe */ }
    }

    /// A take and a song in different keys can't play together: says what to do, and returns true.
    bool TakeKeyClash(Song s)
    {
        if (!Booth.Core.Producer.TakeOutOfKey(s) || s.CurrentTake is not { Key: { } was } t) return false;
        LastSummary = $"Take {t.Number} was sung in {was.LongName} and the song is in {s.Arrangement.Key.LongName} now. Record it again, or go back to {was.LongName} in Fit to my voice.";
        return true;
    }
}
