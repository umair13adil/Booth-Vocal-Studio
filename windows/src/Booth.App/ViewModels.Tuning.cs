using System.Collections.ObjectModel;
using Booth.Core;
using Booth.Core.Model;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Booth.App;

/// Tuning and harmonies, on the vocal sound sheet.
public sealed partial class MainViewModel
{
    [ObservableProperty] double tunePercent;
    [ObservableProperty] double harmonyPercent = 50;
    HarmonyStyle harmony;
    HarmonyWhere harmonyWhere;

    public ObservableCollection<TextChoice> HarmonyChoices { get; } =
        new(Enum.GetValues<HarmonyStyle>().Select(h => new TextChoice(h.ToString(), h.Title())));
    public ObservableCollection<TextChoice> HarmonyPlaces { get; } =
        [new(nameof(HarmonyWhere.Choruses), "Choruses"), new(nameof(HarmonyWhere.Whole), "Whole song")];

    VocalTuning CurrentTuning => new(Math.Round(TunePercent / 100, 2), harmony, harmonyWhere, Math.Round(HarmonyPercent / 100, 2));

    public string TuneName => (TunePercent / 100).TuneName();
    public string TuneAbout => (TunePercent / 100).TuneName() switch
    {
        "Off" => "Your pitch exactly as you sang it.",
        "Light" => "Nudges the notes that drifted. Nobody will notice.",
        "Natural" => "Brings your notes onto the key and keeps your vibrato and slides.",
        "Firm" => "Every note sits on pitch. Still sounds like you.",
        _ => "Locks every note. You'll hear it working, like a modern pop vocal.",
    };
    public string HarmonyAbout => harmony switch
    {
        HarmonyStyle.None => "Backing voices made from your own take, following the song's chords.",
        HarmonyStyle.Double => "Two more of you on the same notes, left and right. Wider and thicker.",
        HarmonyStyle.High => "You, singing a harmony above the melody.",
        HarmonyStyle.Low => "You, singing a harmony below the melody.",
        _ => "You above and you below: a full backing stack.",
    };
    public bool HasHarmony => harmony != HarmonyStyle.None;
    public bool CanPickHarmonyPlace => HasHarmony && Song is { } s && Producer.HasChorus(s);

    partial void OnTunePercentChanged(double value) => RefreshTuning();
    partial void OnHarmonyPercentChanged(double value) => RefreshTuning();

    void OpenTuning(Song s)
    {
        harmony = s.Tuning.Harmony;
        harmonyWhere = s.Tuning.Where;
        TunePercent = s.Tuning.Tune * 100;
        HarmonyPercent = s.Tuning.HarmonyLevel * 100;
        RefreshTuning();
    }

    [RelayCommand]
    void PickHarmony(TextChoice c)
    {
        harmony = Enum.Parse<HarmonyStyle>(c.Value);
        RefreshTuning();
    }

    [RelayCommand]
    void PickHarmonyPlace(TextChoice c)
    {
        harmonyWhere = Enum.Parse<HarmonyWhere>(c.Value);
        RefreshTuning();
    }

    void RefreshTuning()
    {
        foreach (var c in HarmonyChoices) c.IsSelected = c.Value == harmony.ToString();
        foreach (var c in HarmonyPlaces) c.IsSelected = c.Value == harmonyWhere.ToString();
        foreach (var n in new[] { nameof(TuneName), nameof(TuneAbout), nameof(HarmonyAbout), nameof(HasHarmony), nameof(CanPickHarmonyPlace) }) OnPropertyChanged(n);
    }
}
