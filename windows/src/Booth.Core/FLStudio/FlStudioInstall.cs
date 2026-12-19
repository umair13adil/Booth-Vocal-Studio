using System.Diagnostics;

namespace Booth.Core.FLStudio;

public sealed record FlTemplate(string Name, string Group, string Path);

/// Finds FL Studio and its templates, and renders projects with FL's command line (FL64.exe /R).
public sealed class FlStudioInstall
{
    /// Explicit FL64.exe, or null to search Program Files.
    public string? ExeOverride { get; set; }
    /// Extra folders with .flp templates.
    public List<string> ExtraTemplateDirs { get; } = [];

    public string? FindExe()
    {
        if (!string.IsNullOrWhiteSpace(ExeOverride)) return File.Exists(ExeOverride) ? ExeOverride : null;
        var env = Environment.GetEnvironmentVariable("FL_STUDIO_EXE");
        if (!string.IsNullOrEmpty(env) && File.Exists(env)) return env;
        if (!OperatingSystem.IsWindows()) return null;
        var found = new List<string>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType != DriveType.Fixed) continue;
            foreach (var pf in new[] { "Program Files", "Program Files (x86)" })
            {
                var root = Path.Combine(drive.Name, pf, "Image-Line");
                if (!Directory.Exists(root)) continue;
                foreach (var dir in Directory.EnumerateDirectories(root, "FL Studio*"))
                {
                    var exe = Path.Combine(dir, "FL64.exe");
                    if (File.Exists(exe)) found.Add(exe);
                }
            }
        }
        // Prefer the newest: "FL Studio 2025" > "FL Studio 21" > "FL Studio 20".
        static int Rank(string exe)
        {
            var digits = new string(Path.GetFileName(Path.GetDirectoryName(exe)!).Where(char.IsDigit).ToArray());
            var n = int.TryParse(digits, out var v) ? v : 0;
            return n > 1000 ? n : n + 1990;
        }
        return found.OrderByDescending(Rank).FirstOrDefault();
    }

    public List<string> TemplateDirs()
    {
        var dirs = new List<string>();
        if (FindExe() is { } exe) dirs.Add(Path.Combine(Path.GetDirectoryName(exe)!, "Data", "Templates"));
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        foreach (var d in new[] { docs, Path.Combine(home, "Documents"), Path.Combine(home, "OneDrive", "Documents") }.Distinct())
            dirs.Add(Path.Combine(d, "Image-Line", "FL Studio", "Projects", "Templates"));
        dirs.AddRange(ExtraTemplateDirs);
        return dirs.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public List<FlTemplate> Templates()
    {
        var output = new List<FlTemplate>();
        foreach (var d in TemplateDirs())
            foreach (var f in Directory.EnumerateFiles(d, "*.flp", SearchOption.AllDirectories).Order())
            {
                var rel = Path.GetRelativePath(d, Path.GetDirectoryName(f)!);
                var group = Path.GetDirectoryName(rel)?.Replace('\\', '/') ?? "";
                output.Add(new FlTemplate(Path.GetFileNameWithoutExtension(f), group, f));
            }
        return output;
    }

    public FlTemplate? FindTemplate(string name)
    {
        var all = Templates();
        return all.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase))
               ?? all.FirstOrDefault(t => t.Name.Contains(name, StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsRunning()
    {
        try { return Process.GetProcessesByName("FL64").Length > 0 || Process.GetProcessesByName("FL").Length > 0; }
        catch { return false; }
    }

    /// Renders with FL64.exe /R /Ewav "project.flp". FL writes project.wav next to the project and exits.
    /// FL must be closed first: a running FL grabs the command instead of rendering.
    public async Task<string> RenderAsync(string flp, string format = "wav", TimeSpan? timeout = null, CancellationToken ct = default)
    {
        flp = Path.GetFullPath(flp);
        if (!File.Exists(flp)) throw new FileNotFoundException(flp);
        if (!OperatingSystem.IsWindows())
            throw new InvalidOperationException("FL Studio's command-line render only runs on Windows. Open the .flp in FL Studio and export there.");
        if (IsRunning())
            throw new InvalidOperationException("FL Studio is open. Close it so Booth can render (an open FL Studio takes the render command instead).");
        var exe = FindExe() ?? throw new InvalidOperationException("FL Studio was not found. Set the path to FL64.exe in Booth's settings.");
        var first = format.Split(',')[0].Trim().ToLowerInvariant();
        var output = Path.ChangeExtension(flp, "." + first);
        var before = File.Exists(output) ? File.GetLastWriteTimeUtc(output) : DateTime.MinValue;
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(flp)! };
        psi.ArgumentList.Add("/R");
        psi.ArgumentList.Add("/E" + format);
        psi.ArgumentList.Add(flp);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Could not start FL Studio");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout ?? TimeSpan.FromMinutes(10));
        try
        {
            await p.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(entireProcessTree: true); } catch { /* already gone */ }
            if (ct.IsCancellationRequested) throw;
            throw new TimeoutException("FL Studio did not finish rendering in time (a dialog may be open in FL Studio).");
        }
        if (!File.Exists(output) || File.GetLastWriteTimeUtc(output) <= before)
            throw new InvalidOperationException(
                $"FL Studio closed without writing {Path.GetFileName(output)}. See Documents\\Image-Line\\FL Studio\\Support\\Logs.");
        return output;
    }

    /// Opens the project in FL Studio for the singer (or a producer) to keep working.
    public void Open(string flp)
    {
        if (FindExe() is { } exe)
        {
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false };
            psi.ArgumentList.Add(Path.GetFullPath(flp));
            Process.Start(psi);
        }
        else
        {
            Process.Start(new ProcessStartInfo(flp) { UseShellExecute = true });
        }
    }
}
