using System.Collections.ObjectModel;
using Booth.Core.Music;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Booth.App;

/// One group of styles under "More styles".
public sealed record StyleGroup(string Title, IReadOnlyList<GenreChoice> Styles);

/// The style buttons on the start screen and in the jam: a short row, or every style in groups.
public partial class StylePickerViewModel(Action<Genre> pick) : ObservableObject
{
    Genre picked = Genre.Lofi;

    public ObservableCollection<GenreChoice> Short { get; } = [];
    public IReadOnlyList<StyleGroup> Groups { get; } =
        Styles.Families.Select(f => new StyleGroup(f.Family.Title(), f.Genres.Select(g => new GenreChoice(g, g.Title())).ToList())).ToList();

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Closed), nameof(MoreLabel))] bool open;
    public bool Closed => !Open;
    public string MoreLabel => Open ? "Fewer styles" : "More styles";

    /// Marks the picked style. The short row only changes when it has to, so buttons don't move under the pointer.
    public void Show(Genre genre, Genre? usual = null)
    {
        picked = genre;
        var row = Styles.Short(genre, usual);
        if (Short.Count == 0 || Short.All(c => c.Value != genre) || (usual is { } u && Short[0].Value != u))
        {
            Short.Clear();
            foreach (var g in row) Short.Add(new GenreChoice(g, g.Title()));
        }
        foreach (var c in Short.Concat(Groups.SelectMany(g => g.Styles))) c.IsSelected = c.Value == picked;
    }

    [RelayCommand] void Pick(GenreChoice c) => pick(c.Value);
    [RelayCommand] void ToggleMore() => Open = !Open;
}
