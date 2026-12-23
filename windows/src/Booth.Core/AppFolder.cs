using System.Runtime.InteropServices;

namespace Booth.Core;

/// Where Booth keeps its settings, what it remembers and the AI models it downloads. Songs are in Music\Booth, not here.
///
/// Normally that is %APPDATA%\Booth. In the Microsoft Store version Windows redirects what an app writes there to a
/// private place that other programs may not see, and Booth hands files from this folder to llama-server. So the Store
/// version uses its own LocalState folder, whose path is the same for every program. Windows removes it with the app.
public static class AppFolder
{
    /// The files the Store version takes over from a Booth that was installed another way. Models stay where they are.
    static readonly string[] Kept = ["settings.json", "memory.json", "tours.json", "usage.json", "fl-kit.json", "fl-levels.json"];

    /// The package's family name in the Store version, null in every other one.
    public static string? Package { get; } = FamilyName();

    /// %APPDATA%\Booth, the folder outside the Store version.
    public static string Usual { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Booth");

    public static string Current { get; } =
        For(Package, Usual, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    public static string For(string? package, string usual, string localAppData) =>
        package is null ? usual : Path.Combine(localAppData, "Packages", package, "LocalState", "Booth");

    /// The Store version's first start: carry on with the settings of a Booth installed another way. The originals stay.
    public static void TakeOver() => TakeOver(Usual, Current);

    public static void TakeOver(string from, string to)
    {
        if (from == to || File.Exists(Path.Combine(to, "settings.json")) || !File.Exists(Path.Combine(from, "settings.json"))) return;
        try
        {
            Directory.CreateDirectory(to);
            // settings.json last: once it is there, this never runs again.
            foreach (var name in Kept.Reverse())
                if (File.Exists(Path.Combine(from, name))) File.Copy(Path.Combine(from, name), Path.Combine(to, name), true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // start fresh instead
    }

    static string? FamilyName()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(6, 2)) return null;
        var length = 0;
        if (GetCurrentPackageFamilyName(ref length, null) != InsufficientBuffer) return null;   // not a package
        var name = new char[length];
        return GetCurrentPackageFamilyName(ref length, name) == 0 ? new string(name, 0, length - 1) : null;
    }

    const int InsufficientBuffer = 122;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern int GetCurrentPackageFamilyName(ref int length, [Out] char[]? name);
}
