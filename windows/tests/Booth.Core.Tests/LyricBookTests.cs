using System.Text.Json;
using Booth.Core.Model;
using Booth.Core.Music;

namespace Booth.Core.Tests;

public class LyricBookTests : IDisposable
{
    readonly string root = Directory.CreateTempSubdirectory("booth-lyrics").FullName;
    public void Dispose() => Directory.Delete(root, recursive: true);

    const string Words = "[Verse]\nRain on the window\nYou on my mind\n\n[Chorus]\nStay a while";

    Song NewSong(string title, string lyrics = "", bool auto = false)
    {
        var s = new Song
        {
            Title = title, AutoNamed = auto, Lyrics = lyrics, Folder = Path.Combine(root, Library.Slug(title, root)),
            Arrangement = Arrangement.For(Genre.Lofi, new MusicalKey(9, true), 80), Vocal = VocalSound.Preset("Clean"),
        };
        Library.Save(s);
        return s;
    }

    [Fact]
    public void SavesLoadsAndDeletesApartFromSongs()
    {
        var a = LyricBook.Add(root, "Rain", Words);
        LyricBook.Add(root, "", "First line of it,\nsecond");
        NewSong("My song");
        var all = LyricBook.Load(root);
        Assert.Equal(["First line of it", "Rain"], all.Select(l => l.Title).Order());
        Assert.Equal(Words, all.Single(l => l.Id == a.Id).Text);
        Assert.Equal(3, a.LineCount);
        Assert.Single(Library.Load(root));
        LyricBook.Delete(root, a);
        Assert.Single(LyricBook.Load(root));
        Assert.Single(Library.Load(root));
    }

    [Fact]
    public void ASongNamedLyricsCannotTouchTheList()
    {
        LyricBook.Add(root, "Rain", Words);
        foreach (var title in new[] { "lyrics", ".lyrics", "Lyrics" }) Library.Delete(NewSong(title), root);
        Assert.Single(LyricBook.Load(root));
    }

    [Fact]
    public void KeepsFieldsFromANewerBoothAndSkipsDamagedFiles()
    {
        var a = LyricBook.Add(root, "Rain", Words);
        var file = Directory.GetFiles(LyricBook.Folder(root)).Single();
        File.WriteAllText(file, File.ReadAllText(file).Replace("\"title\"", "\"sheet\": \"[VERSE] Rain /\",\n  \"title\""));
        File.WriteAllText(Path.Combine(LyricBook.Folder(root), "bad.json"), "{ nope");
        var loaded = LyricBook.Load(root).Single();
        LyricBook.Save(root, loaded, "Rain", "New words");
        using var json = JsonDocument.Parse(File.ReadAllText(file));
        Assert.Equal("[VERSE] Rain /", json.RootElement.GetProperty("sheet").GetString());
        Assert.Equal("New words", json.RootElement.GetProperty("text").GetString());
        Assert.Equal(a.Id, LyricBook.Load(root).Single().Id);
    }

    [Fact]
    public void EditingSavedLyricsLeavesSongsAlone()
    {
        var l = LyricBook.Add(root, "Rain", Words);
        Song one = NewSong("One"), two = NewSong("Two");
        LyricBook.UseIn(one, l);
        LyricBook.UseIn(two, l);
        Library.Save(one);
        Library.Save(two);
        LyricBook.Save(root, l, l.Title, "Changed");
        Assert.All(Library.Load(root), s => { Assert.Equal(Words, s.Lyrics); Assert.Equal(l.Id, s.LyricsId); });
        LyricBook.UseIn(one, l);
        Assert.Equal("Changed", one.Lyrics);
        Assert.Equal(Words, two.Lyrics);
    }

    [Fact]
    public void BringsInTheWordsOfSongsOnce()
    {
        NewSong("Rain", Words);
        NewSong("Rain again", Words.Replace("\n", "\r\n") + "\n");
        NewSong("Voice sketch", "[Verse]\nA line to name it by", auto: true);
        NewSong("Empty");
        LyricBook.BringIn(root, Library.Load(root));
        Assert.Equal(["A line to name it by", "Rain"], LyricBook.Load(root).Select(l => l.Title == "Rain again" ? "Rain" : l.Title).Order());
        Assert.Empty(LyricBook.NotSaved(Library.Load(root), LyricBook.Load(root)));
        LyricBook.BringIn(root, Library.Load(root));
        Assert.Equal(2, LyricBook.Load(root).Count);
    }

    [Fact]
    public void WordsOfADeletedEntryCountAsNotSaved()
    {
        var s = NewSong("Rain", Words);
        LyricBook.Delete(root, LyricBook.AddFrom(root, s));
        Assert.Single(LyricBook.NotSaved([s], LyricBook.Load(root)));
        Assert.Equal(Words, s.Lyrics);
    }

    [Fact]
    public void SheetSongsShowTheNewLinesWhileRecording()
    {
        var s = NewSong("Sheet", "old");
        Section Sec(string name, int start, params LyricCue[] lines) =>
            new(name, start, 8, SectionKind.Verse, new SectionCues { BassFromBar = 3, Lines = [.. lines] });
        s.Arrangement = s.Arrangement with
        {
            Sections = [Sec("Verse", 1, new(2, "a"), new(6, "b")), Sec("Chorus", 9, new LyricCue(1, "c")), Sec("Verse", 17, new LyricCue(1, "d")),
                Sec("Outro", 25, new LyricCue(1, "e"))],
        };
        var l = LyricBook.Add(root, "New", "[verse]\nOne  (soft)\nTwo\n\n[Chorus]\nThree\nFour\n\n[Verse]\nFive\nSix");
        LyricBook.UseIn(s, l);
        var cues = s.Arrangement.Sections.Select(x => x.Cues!).ToList();
        Assert.Equal([new LyricCue(2, "One", "soft"), new LyricCue(6, "Two")], cues[0].Lines);
        Assert.Equal([new LyricCue(1, "Three"), new LyricCue(5, "Four")], cues[1].Lines);
        Assert.Equal(["Five", "Six"], cues[2].Lines.Select(x => x.Text));
        Assert.Empty(cues[3].Lines);
        Assert.All(cues, c => Assert.Equal(3, c.BassFromBar));
    }

    [Theory]
    [InlineData("", "Untitled lyrics")]
    [InlineData("[Verse]\n\nHello there,", "Hello there")]
    [InlineData("Dil-e-nadaan tujhe hua kya hai  (soft)", "Dil-e-nadaan tujhe hua kya hai")]
    [InlineData("This is a very long first line that goes on and on", "This is a very long first line that goes…")]
    public void NamesFromTheFirstLine(string text, string title) => Assert.Equal(title, LyricBook.TitleFrom(text));
}
