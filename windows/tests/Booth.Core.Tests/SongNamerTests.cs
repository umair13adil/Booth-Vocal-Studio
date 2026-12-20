using Booth.Core.Model;
using Booth.Core.Music;

namespace Booth.Core.Tests;

// Same checks as Tests/BoothTests/SongNamerTests.swift.
public class SongNamerTests
{
    [Theory]
    [InlineData("dil_e_nadaan-vocal_take3_FINAL.m4a", "Dil e Nadaan")]
    [InlineData(@"C:\Users\me\Music\Midnight Rain (Acapella).wav", "Midnight Rain")]
    [InlineData("/Users/me/Desktop/midnightRain_vox_v2.wav", "Midnight Rain")]
    [InlineData("01 - Lead Me Home.mp3", "Lead Me Home")]
    [InlineData("tum hi ho dry.wav", "Tum Hi Ho")]
    [InlineData("SUMMER NIGHTS final mix 2024.wav", "Summer Nights")]
    [InlineData("DJ Night.wav", "DJ Night")]
    public void NamesSongsFromVocalFiles(string file, string expected) => Assert.Equal(expected, SongNamer.FromFile(file));

    [Theory]
    [InlineData("New Recording 12.m4a")]
    [InlineData("Audio 3.wav")]
    [InlineData("vocal.wav")]
    [InlineData("take_04.wav")]
    [InlineData("20241220_181530.m4a")]
    public void GivesUpOnFilesWithNoSongName(string file) => Assert.Null(SongNamer.FromFile(file));

    [Fact]
    public void NamesFromTheVibeOrTheKey()
    {
        var aMinor = new MusicalKey(9, true);
        Assert.Equal("Rainy Night", SongNamer.FromVibe("Mellow lo-fi for a rainy night. Soft piano, lazy drums.", Genre.Lofi, aMinor));
        Assert.Equal("Lo-fi in A minor", SongNamer.FromVibe("", Genre.Lofi, aMinor));
        Assert.Equal("Lo-fi in A minor", SongNamer.FromVibe("Soft piano, lazy drums", Genre.Lofi, aMinor));
    }

    [Fact]
    public void ProvisionalNamesPerStartMode()
    {
        Assert.Equal("New vocal", SongNamer.Provisional("file", "", Genre.Lofi, null));
        Assert.Equal("New cover", SongNamer.Provisional("overSong", "", Genre.Lofi, null));
        Assert.Equal("Voice sketch", SongNamer.Provisional("raw", "", Genre.Lofi, null));
        Assert.Equal("Rainy Night", SongNamer.Provisional("band", "lo-fi for a rainy night", Genre.Lofi, new MusicalKey(9, true)));
    }

    [Fact]
    public void BackingTracksAndDuplicates()
    {
        Assert.Equal("Midnight Rain (my version)", SongNamer.FromBacking("midnight_rain_instrumental.mp3"));
        Assert.Equal("Rainy Night 2", SongNamer.Unique("Rainy Night", ["rainy night", "Other"]));
        Assert.Equal("Rainy Night 3", SongNamer.Unique("Rainy Night", ["Rainy Night", "Rainy Night 2"]));
        Assert.Equal("Fresh", SongNamer.Unique("Fresh", ["Rainy Night"]));
        Assert.Null(SongNamer.Clean("   "));
        Assert.Equal("My new name", SongNamer.Clean("  My   new name "));
    }

    [Fact]
    public void RenameKeepsTheSongFolder()
    {
        var root = Path.Combine(Path.GetTempPath(), "booth-rename-" + Guid.NewGuid().ToString("N"));
        var song = new Song
        {
            Title = "New vocal", AutoNamed = true, Folder = Path.Combine(root, "New vocal"), SessionName = "New vocal",
            Arrangement = Arrangement.For(Genre.Lofi, new MusicalKey(9, true), 85), Vocal = VocalSound.Preset("Clean"),
        };
        try
        {
            Library.Save(song);
            Assert.True(Library.Rename(song, "  Dil-e-nadaan  "));
            Assert.Equal("Dil-e-nadaan", song.Title);
            Assert.False(song.AutoNamed);
            Assert.False(Library.Rename(song, " "));
            var back = Library.Load(root).Single();
            Assert.Equal("Dil-e-nadaan", back.Title);
            Assert.Equal(Path.Combine(root, "New vocal"), back.Folder);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
