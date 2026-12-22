using System.Collections.ObjectModel;
using Avalonia.Threading;
using Booth.Core.Model;
using Booth.Core.Music;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Booth.App;

/// One entry of the saved lyrics list. `Saved` is null for "No lyrics yet" in the new song form.
public sealed partial class LyricItem(SavedLyrics? saved, int songs = 0) : ObservableObject
{
    public SavedLyrics? Saved { get; } = saved;
    public string Title => Saved?.Title ?? "No lyrics yet";
    public string Subtitle => Saved is { } l
        ? $"{Count(l.LineCount, "line")} · {(songs == 0 ? "not in a song yet" : $"in {Count(songs, "song")}")}" : "";
    public string Preview => Saved is { } l ? string.Join(" / ", LyricBook.Words(l.Text).Take(3)) : "";
    [ObservableProperty] bool isSelected;
    /// The words already in the song on screen.
    public bool InSong { get; init; }
    public string UseLabel => InSong ? "In this song" : "Use in this song";

    public static string Count(int n, string what) => $"{n} {what}{(n == 1 ? "" : "s")}";
    public void Refresh() { foreach (var n in new[] { nameof(Title), nameof(Subtitle), nameof(Preview) }) OnPropertyChanged(n); }
}

/// A song that uses the lyrics being edited.
public sealed class LyricUse(Song song, bool same)
{
    public Song Song { get; } = song;
    public string Title => Song.Title;
    public string Status => same ? "Has these words" : "Has other words";
    public bool Differs => !same;
}

// Your lyrics: a list of its own beside your songs. A song gets a copy of the words, so songs and takes keep what was
// sung until the singer asks for the newer words.
public sealed partial class MainViewModel
{
    static readonly TimeSpan TypingPause = TimeSpan.FromMilliseconds(700);
    DispatcherTimer? typing;
    List<SavedLyrics> book = [];
    Song? songTyped;

    [ObservableProperty] bool lyricsTab;
    [ObservableProperty] SavedLyrics? editing;
    [ObservableProperty] string editTitle = "";
    [ObservableProperty] string editText = "";
    [ObservableProperty] LyricItem? newLyrics;
    bool loadingEditor;

    public ObservableCollection<LyricItem> SavedLyricItems { get; } = [];
    /// The new song form's choices: none, then every saved one.
    public ObservableCollection<LyricItem> LyricPicks { get; } = [];
    public ObservableCollection<LyricUse> LyricUses { get; } = [];

    public bool SongsTab => !LyricsTab;
    public bool EditingLyrics => Editing is not null;
    public bool NotEditingLyrics => !EditingLyrics;
    public bool HasSavedLyrics => book.Count > 0;
    public bool NoSavedLyrics => !HasSavedLyrics;
    public bool HasLyricUses => LyricUses.Count > 0;
    /// The ways to start where the singer brings the words (a song sheet has its own).
    bool ModeTakesLyrics => StartMode is "band" or "raw" or "overSong" or "file";
    public bool CanPickLyrics => HasSavedLyrics && ModeTakesLyrics;
    public bool CanUseEdited => !string.IsNullOrWhiteSpace(EditText);
    int SongsToBringIn => LyricBook.NotSaved(Songs.Select(i => i.Song), book).Count;
    public bool CanBringIn => SongsToBringIn > 0;
    public string BringInLabel => $"Add the words of {LyricItem.Count(SongsToBringIn, "song")}";

    partial void OnLyricsTabChanged(bool value) => OnPropertyChanged(nameof(SongsTab));
    partial void OnEditingChanged(SavedLyrics? value)
    {
        OnPropertyChanged(nameof(EditingLyrics));
        OnPropertyChanged(nameof(NotEditingLyrics));
    }
    partial void OnEditTitleChanged(string value) => Typed();
    partial void OnEditTextChanged(string value) { OnPropertyChanged(nameof(CanUseEdited)); Typed(); }

    /// Reads the list again. Called with the song list, so "in 2 songs" is right.
    void RefreshBook()
    {
        book = LyricBook.Load(Producer.LibraryRoot);
        if (Editing is { } e)
        {
            if (book.FindIndex(l => l.Id == e.Id) is >= 0 and var at) book[at] = e;   // the one on screen stays the same object
            else if (e.Text.Length > 0) Editing = null;
        }
        var picked = NewLyrics?.Saved?.Id;
        SavedLyricItems.Clear();
        LyricPicks.Clear();
        LyricPicks.Add(new LyricItem(null));
        foreach (var l in book)
        {
            var item = new LyricItem(l, Songs.Count(i => i.Song.LyricsId == l.Id))
            {
                IsSelected = l.Id == Editing?.Id, InSong = Song is { } s && s.LyricsId == l.Id && LyricBook.Same(s.Lyrics, l.Text),
            };
            SavedLyricItems.Add(item);
            LyricPicks.Add(item);
        }
        NewLyrics = LyricPicks.FirstOrDefault(p => p.Saved?.Id == picked) ?? LyricPicks[0];
        RefreshUses();
        foreach (var n in new[] { nameof(HasSavedLyrics), nameof(NoSavedLyrics), nameof(CanPickLyrics), nameof(CanBringIn), nameof(BringInLabel) }) OnPropertyChanged(n);
        RaiseSongLyrics();
    }

    void RefreshUses()
    {
        LyricUses.Clear();
        if (Editing is { } e)
            foreach (var i in Songs.Where(i => i.Song.LyricsId == e.Id)) LyricUses.Add(new LyricUse(i.Song, LyricBook.Same(i.Song.Lyrics, e.Text)));
        OnPropertyChanged(nameof(HasLyricUses));
    }

    // ---------- saving while typing ----------

    void Typed()
    {
        if (loadingEditor) return;
        typing ??= new DispatcherTimer(TypingPause, DispatcherPriority.Background, (_, _) => FlushLyrics()) { IsEnabled = false };
        typing.Stop();
        typing.Start();
    }

    /// Words typed in the open song: saved with it after a pause, or when the singer leaves it.
    void SongLyricsTyped()
    {
        songTyped = Song;
        RaiseSongLyrics();
        Typed();
    }

    /// Writes what was typed and not saved yet. Also called when the window closes.
    public void FlushLyrics()
    {
        typing?.Stop();
        try
        {
            // While Booth works on the song it saves the song itself when it's done.
            if (songTyped is { } s && !IsBusy)
            {
                if (Directory.Exists(s.Folder)) Library.Save(s);
                songTyped = null;
            }
            if (Editing is not { } e || (EditTitle.Trim() == e.Title && EditText == e.Text)) return;
            if (string.IsNullOrWhiteSpace(EditText) && string.IsNullOrWhiteSpace(EditTitle)) return;
            LyricBook.Save(Producer.LibraryRoot, e, EditTitle, EditText);
            if (SavedLyricItems.FirstOrDefault(i => i.Saved?.Id == e.Id) is { } item) { item.Refresh(); RefreshUses(); }
            else RefreshBook();
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { Error = $"Booth couldn't save your lyrics: {x.Message}"; }
    }

    // ---------- Start: the list and the editor ----------

    [RelayCommand] void ShowSongs() { CloseEditor(); LyricsTab = false; }
    [RelayCommand] void ShowLyrics() => LyricsTab = true;

    void CloseEditor()
    {
        FlushLyrics();
        Editing = null;
        RefreshBook();
    }

    void Edit(SavedLyrics l)
    {
        FlushLyrics();
        loadingEditor = true;
        Editing = l;
        EditTitle = l.Title;
        EditText = l.Text;
        loadingEditor = false;
        LyricsTab = true;
        foreach (var i in SavedLyricItems) i.IsSelected = i.Saved?.Id == l.Id;
        RefreshUses();
    }

    [RelayCommand] void OpenLyric(LyricItem item) { if (item.Saved is { } l) Edit(l); }
    /// A blank page; it joins the list with the first word.
    [RelayCommand] void WriteLyrics() => Edit(new SavedLyrics());
    [RelayCommand] void DoneEditing() => CloseEditor();

    [RelayCommand]
    void BringInLyrics()
    {
        FlushLyrics();
        try { LyricBook.BringIn(Producer.LibraryRoot, Songs.Select(i => OpenOr(i.Song)).ToList()); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { Error = $"Booth couldn't save your lyrics: {x.Message}"; }
        RefreshSongs();
    }

    [RelayCommand]
    void DeleteLyric(LyricItem item)
    {
        if (item.Saved is not { } l) return;
        var uses = Songs.Count(i => i.Song.LyricsId == l.Id);
        Confirm($"Delete “{l.Title}”?",
            $"This removes the lyrics from your list for good. {(uses == 0 ? "No song uses them." : $"The {LyricItem.Count(uses, "song")} with them keep their words and takes.")}",
            "Delete lyrics", () =>
            {
                if (Editing?.Id == l.Id) { typing?.Stop(); Editing = null; }
                try { LyricBook.Delete(Producer.LibraryRoot, l); }
                catch (Exception x) when (x is IOException or UnauthorizedAccessException) { Error = $"Booth couldn't delete the lyrics: {x.Message}"; }
                RefreshBook();
                return Task.CompletedTask;
            }, cancel: "Keep them");
    }

    /// Editor → the new song form, with these words picked.
    [RelayCommand]
    void SingLyrics()
    {
        FlushLyrics();
        var id = Editing?.Id;
        NewSong();
        if (!ModeTakesLyrics) StartMode = "band";
        NewLyrics = LyricPicks.FirstOrDefault(p => p.Saved?.Id == id && id is not null) ?? LyricPicks[0];
    }

    /// The song list holds copies read from disk; the song that was open last is the one to change.
    Song OpenOr(Song s) => Song is { } open && open.Id == s.Id ? open : s;

    [RelayCommand]
    void UpdateSongWords(LyricUse use)
    {
        FlushLyrics();
        if (Editing is { } l) GiveWords(OpenOr(use.Song), l, RefreshSongs);
    }

    [RelayCommand]
    void OpenLyricSong(LyricUse use)
    {
        if (Songs.FirstOrDefault(i => i.Song.Id == use.Song.Id) is { } item) OpenSong(item);
    }

    // ---------- a new song with saved words ----------

    /// The name typed, or the picked lyrics' name when it was left empty.
    string TitleForNew => string.IsNullOrWhiteSpace(NewTitle) && NewLyrics?.Saved is { } l
        ? SongNamer.Unique(l.Title, Songs.Select(i => i.Title)) : NewTitle;

    void PutNewLyrics(Song s, SavedLyrics? l)
    {
        if (l is null) return;
        LyricBook.UseIn(s, l);
        Library.Save(s);
        NewLyrics = LyricPicks.FirstOrDefault();
    }

    // ---------- the open song's words ----------

    SavedLyrics? LinkedLyrics => Song?.LyricsId is { } id ? book.FirstOrDefault(l => l.Id == id) : null;
    bool SongHasWords => !string.IsNullOrWhiteSpace(Song?.Lyrics);
    public bool LyricsDiffer => LinkedLyrics is { } l && Song is { } s && !LyricBook.Same(s.Lyrics, l.Text);
    public bool CanSaveSongLyrics => SongHasWords && LinkedLyrics is null;
    public bool CanSaveAsNew => SongHasWords && book.All(l => !LyricBook.Same(l.Text, Song?.Lyrics));
    public bool CanUpdateSaved => LyricsDiffer && SongHasWords;
    public string SongLyricsLine => LinkedLyrics is { } l
        ? LyricsDiffer ? $"Not the same as “{l.Title}” in your lyrics" : $"Saved in your lyrics as “{l.Title}”"
        : SongHasWords ? "Only in this song" : HasSavedLyrics ? "Type, or pick words you saved" : "Kept with this song";

    void RaiseSongLyrics()
    {
        foreach (var n in new[] { nameof(LyricsDiffer), nameof(CanSaveSongLyrics), nameof(CanSaveAsNew), nameof(CanUpdateSaved), nameof(SongLyricsLine) }) OnPropertyChanged(n);
    }

    /// Runs a change to the list or the song's link to it, and shows the result.
    void ChangeBook(Song s, Action change)
    {
        try { change(); Library.Save(s); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { Error = $"Booth couldn't save your lyrics: {x.Message}"; }
        RefreshSongs();
    }

    [RelayCommand]
    void SaveSongLyrics()
    {
        if (Song is not { } s || !SongHasWords) return;
        ChangeBook(s, () => LyricBook.AddFrom(Producer.LibraryRoot, s));
        Sheet = Sheet.None;
    }

    [RelayCommand]
    void UpdateSavedLyrics()
    {
        if (Song is not { } s || LinkedLyrics is not { } l || !CanUpdateSaved) return;
        ChangeBook(s, () => LyricBook.Save(Producer.LibraryRoot, l, l.Title, s.Lyrics));
    }

    [RelayCommand] void TakeSavedWords() { if (Song is { } s && LinkedLyrics is { } l) GiveWords(s, l, AfterWords); }

    [RelayCommand]
    void PickSavedLyrics()
    {
        if (Song is null || Recording) return;
        FlushLyrics();
        RefreshSongs();
        Sheet = Sheet.Lyrics;
    }

    [RelayCommand]
    void UseSavedLyrics(LyricItem item)
    {
        if (Song is not { } s || item.Saved is not { } l) return;
        Sheet = Sheet.None;
        GiveWords(s, l, AfterWords);
    }

    void AfterWords()
    {
        RefreshSongs();
        RefreshSong();
        RefreshCue();
    }

    /// Puts saved words in a song, and asks first when that would lose words kept nowhere else.
    void GiveWords(Song s, SavedLyrics l, Action after)
    {
        var kept = string.IsNullOrWhiteSpace(s.Lyrics) || LyricBook.Same(s.Lyrics, l.Text)
            || book.Any(b => LyricBook.Same(b.Text, s.Lyrics)) || s.Takes.Any(t => LyricBook.Same(t.Lyrics, s.Lyrics));
        if (kept) { Put(); return; }
        Confirm($"Replace the words in “{s.Title}”?",
            $"The words there now aren't in your lyrics, so they would be lost. Booth puts in “{l.Title}” instead.",
            "Replace them", () => { Put(); return Task.CompletedTask; }, cancel: "Keep the old ones");

        void Put()
        {
            try { LyricBook.UseIn(s, l); Library.Save(s); }
            catch (Exception x) when (x is IOException or UnauthorizedAccessException) { Error = $"Booth couldn't save the song: {x.Message}"; }
            after();
        }
    }

    /// Put before a take's line when it was sung to other words than the song has now.
    static string WordsNote(Song s, Take t) => t.Lyrics is { } sung && !LyricBook.Same(sung, s.Lyrics) ? "Other words · " : "";
}
