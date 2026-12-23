using System.Diagnostics;

namespace Booth.Core.FLStudio;

public sealed record FlTemplate(string Name, string Group, string Path);

/// Finds FL Studio and its templates, and renders projects with FL's command line (FL64.exe /R).
/// What Booth needs from FL Studio's command line: one project, or every project in a folder in one launch.
public interface IFlRenderer
{
    string? LastRenderNote { get; }
    Task<string> RenderAsync(string flp, string format = "wav", TimeSpan? timeout = null, CancellationToken ct = default);
    Task<IReadOnlyList<string>> RenderFolderAsync(string folder, Action<int>? ready = null, TimeSpan? timeout = null, CancellationToken ct = default);
}

public sealed class FlStudioInstall : IFlRenderer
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

    /// The FL Studio processes running now.
    public Func<IReadOnlyList<int>> RunningPids { get; set; } = () => FlProcesses().Select(p => p.Pid).ToList();

    /// Shown while a render runs: FL Studio's command-line render opens FL's window, renders, then closes it.
    public const string RenderNotice =
        "FL Studio opens by itself for a moment to render, then closes. Leave it be, and don't open FL Studio until Booth is done.";

    /// One render at a time in this process: a second FL64 /R started during a render is handed to the first and lost.
    static readonly SemaphoreSlim RenderLock = new(1, 1);

    /// Minimize FL's window while it renders, so the render doesn't take over the screen.
    public bool MinimizeWhileRendering { get; set; } = true;

    /// Set when the last render found that the singer opened FL Studio during it (see <see cref="FlRenderWatch"/>).
    public string? LastRenderNote { get; private set; }

    /// Renders with FL64.exe /R /Ewav "project.flp". FL writes project.wav next to the project and exits.
    ///
    /// Booth never closes an FL Studio the singer opened:
    /// - it refuses to start while any FL Studio is open (an open FL takes the render command and would render
    ///   and close the singer's own project);
    /// - if the singer opens FL Studio during the render, FL hands that to the render instance, which closes once
    ///   it has rendered. Booth notices, and opens FL Studio again for them with what they asked for;
    /// - on timeout it stops only the FL64 process it started (never another FL64), and not even that one
    ///   if the singer has opened something in it.
    public async Task<string> RenderAsync(string flp, string format = "wav", TimeSpan? timeout = null, CancellationToken ct = default)
    {
        flp = Path.GetFullPath(flp);
        if (!File.Exists(flp)) throw new FileNotFoundException(flp);
        var first = format.Split(',')[0].Trim().ToLowerInvariant();
        var output = Path.ChangeExtension(flp, "." + first);
        var before = File.Exists(output) ? File.GetLastWriteTimeUtc(output) : DateTime.MinValue;
        await RunAsync(psi =>
        {
            psi.ArgumentList.Add("/R");
            psi.ArgumentList.Add("/E" + format);
            psi.ArgumentList.Add(flp);
        }, Path.GetDirectoryName(flp)!, null, timeout, ct);
        if (!File.Exists(output) || File.GetLastWriteTimeUtc(output) <= before)
            throw new InvalidOperationException(
                $"FL Studio closed without writing {Path.GetFileName(output)}. See Documents\\Image-Line\\FL Studio\\Support\\Logs.");
        return output;
    }

    /// FL's documented batch form: /R /Ewav /F"folder" renders every project in the folder (and its subfolders).
    public static string FolderArguments(string folder) =>
        $"/R /Ewav /F\"{folder.TrimEnd('\\', '/')}\"";

    /// Renders every .flp in `folder` in one FL Studio launch, each to a .wav beside it, and returns the ones that were
    /// written. Starting FL Studio is most of a short render, so three clips take little longer than one.
    /// The folder must hold only what should be rendered. Fewer files than projects is not an error here: the caller
    /// decides whether to render the missing ones one by one.
    public async Task<IReadOnlyList<string>> RenderFolderAsync(string folder, Action<int>? ready = null, TimeSpan? timeout = null, CancellationToken ct = default)
    {
        folder = Path.GetFullPath(folder);
        var outputs = Directory.GetFiles(folder, "*.flp").Select(f => Path.ChangeExtension(f, ".wav")).ToList();
        foreach (var o in outputs) File.Delete(o);
        var told = -1;
        var stopped = false;
        try
        {
            await RunAsync(psi => psi.Arguments = FolderArguments(folder), folder, () =>
            {
                // FL writes them one after the other, so the newest one is still being written.
                var n = Math.Max(0, outputs.Count(File.Exists) - 1);
                if (n != told) ready?.Invoke(told = n);
            }, timeout, ct);
        }
        catch (RenderStoppedException) { stopped = true; }
        return Finished(outputs, stopped);
    }

    /// Booth stopped its own FL Studio because it took too long. (A plain TimeoutException means it was left running.)
    sealed class RenderStoppedException() : TimeoutException("FL Studio did not finish rendering in time (a dialog may be open in FL Studio).");

    /// The files of a folder render that are complete. When FL was stopped halfway, the newest one was still being written.
    public static IReadOnlyList<string> Finished(IEnumerable<string> outputs, bool stopped)
    {
        var made = outputs.Where(o => File.Exists(o) && new FileInfo(o).Length > 44).OrderBy(File.GetLastWriteTimeUtc).ToList();
        return stopped ? made.SkipLast(1).ToList() : made;
    }

    /// Runs one FL64 render and waits for it, with the rules described on RenderAsync.
    async Task RunAsync(Action<ProcessStartInfo> arguments, string workingFolder, Action? tick, TimeSpan? timeout, CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows())
            throw new InvalidOperationException("FL Studio's command-line render only runs on Windows. Open the .flp in FL Studio and export there.");
        var exe = FindExe() ?? throw new InvalidOperationException("FL Studio was not found. Set the path to FL64.exe in Booth's settings.");
        await RenderLock.WaitAsync(ct);
        try
        {
            LastRenderNote = null;
            if (IsRunning())
                throw new InvalidOperationException(
                    "FL Studio is open. Save your work and close FL Studio, then try again: Booth renders with its own FL Studio and never closes yours.");
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = workingFolder };
            arguments(psi);
            using var p = Process.Start(psi) ?? throw new InvalidOperationException("Could not start FL Studio");
            var watch = new FlRenderWatch(p.Id);
            var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromMinutes(10));
            var minimized = !MinimizeWhileRendering;
            while (!p.HasExited)
            {
                watch.Poll(FlProcesses());
                tick?.Invoke();
                if (!minimized) minimized = TryMinimize(p);
                if (DateTime.UtcNow > deadline || ct.IsCancellationRequested)
                {
                    if (watch.SingerOpenedFl)
                        throw new TimeoutException(
                            "FL Studio is still busy, and it now holds the project you opened, so Booth left it running. Save your work there, close FL Studio, and try again.");
                    // Only the process Booth started (and its plugin hosts); another FL64 is never a child of it.
                    try { p.Kill(entireProcessTree: true); } catch { /* already gone */ }
                    // Windows takes a moment to close it. Until then the next render would take it for an FL Studio the
                    // singer has open, and refuse to start.
                    using (var gone = new CancellationTokenSource(TimeSpan.FromSeconds(20)))
                        try { await p.WaitForExitAsync(gone.Token); } catch (OperationCanceledException) { }
                    ct.ThrowIfCancellationRequested();
                    throw new RenderStoppedException();
                }
                await Task.Delay(100, CancellationToken.None);
            }
            watch.Poll(FlProcesses());
            if (watch.ShouldReopen(IsRunning()))
            {
                var reopen = new ProcessStartInfo(exe) { UseShellExecute = false };
                if (watch.SingerArgs is { Length: > 0 } args) reopen.Arguments = args;
                Process.Start(reopen);
                LastRenderNote = "You opened FL Studio while Booth was rendering, so Booth opened it again for you once the render was done.";
            }
        }
        finally
        {
            RenderLock.Release();
        }
    }

    static IEnumerable<(int Pid, string? CommandLine)> FlProcesses()
    {
        foreach (var name in new[] { "FL64", "FL" })
        {
            Process[] ps;
            try { ps = Process.GetProcessesByName(name); } catch { continue; }
            foreach (var q in ps)
                using (q) yield return (q.Id, NativeProcess.CommandLine(q));
        }
    }

    static bool TryMinimize(Process p)
    {
        try
        {
            p.Refresh();
            var h = p.MainWindowHandle;
            if (h == IntPtr.Zero) return false;
            NativeProcess.ShowWindow(h, NativeProcess.SwShowMinNoActive);
            return true;
        }
        catch { return true; }   // don't keep trying if the window can't be reached
    }

    /// Opens the project in FL Studio for the singer (or a producer) to keep working.
    public void Open(string flp)
    {
        // A program the Store version starts can share its private registry and AppData, so settings changed in that
        // FL Studio would be missing the next time it is opened from the Start menu. Windows Explorer starts it apart.
        if (AppFolder.Package is not null)
        {
            Process.Start("explorer.exe", $"\"{Path.GetFullPath(flp)}\"");
        }
        else if (FindExe() is { } exe)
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
