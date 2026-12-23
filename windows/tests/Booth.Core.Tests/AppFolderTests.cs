using Booth.Core.Agent;

namespace Booth.Core.Tests;

public class AppFolderTests
{
    static string Temp() => Directory.CreateTempSubdirectory("booth-folder-").FullName;

    [Fact]
    public void OutsideTheStoreNothingMoves()
    {
        Assert.Null(AppFolder.Package);
        Assert.Equal(AppFolder.Usual, AppFolder.Current);
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Booth"), AppFolder.Current);
        if (!OperatingSystem.IsMacOS()) Assert.Equal(AppFolder.Current, LocalCatalog.BoothFolder);
    }

    [Fact]
    public void TheStoreVersionUsesItsOwnFolder() =>
        Assert.Equal(Path.Combine("local", "Packages", "Some.App_abc", "LocalState", "Booth"), AppFolder.For("Some.App_abc", "usual", "local"));

    [Fact]
    public void TheStoreVersionCarriesOnWithTheOldSettingsOnce()
    {
        var (from, to) = (Temp(), Path.Combine(Temp(), "new"));
        File.WriteAllText(Path.Combine(from, "settings.json"), "old");
        File.WriteAllText(Path.Combine(from, "memory.json"), "habits");
        Directory.CreateDirectory(Path.Combine(from, "models"));
        File.WriteAllText(Path.Combine(from, "models", "big.gguf"), "big");

        AppFolder.TakeOver(from, to);
        Assert.Equal("old", File.ReadAllText(Path.Combine(to, "settings.json")));
        Assert.Equal("habits", File.ReadAllText(Path.Combine(to, "memory.json")));
        Assert.False(Directory.Exists(Path.Combine(to, "models")));
        Assert.True(File.Exists(Path.Combine(from, "settings.json")));

        File.WriteAllText(Path.Combine(to, "settings.json"), "changed");
        AppFolder.TakeOver(from, to);
        Assert.Equal("changed", File.ReadAllText(Path.Combine(to, "settings.json")));
    }

    [Fact]
    public void NothingToTakeOverMakesNothing()
    {
        var (from, to) = (Temp(), Path.Combine(Temp(), "new"));
        AppFolder.TakeOver(from, to);
        Assert.False(Directory.Exists(to));
    }
}
