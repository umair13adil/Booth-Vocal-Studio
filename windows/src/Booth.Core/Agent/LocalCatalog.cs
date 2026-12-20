using System.Formats.Tar;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;

namespace Booth.Core.Agent;

/// A model Booth can download for Ask Booth. `MinMemoryGb` is the computer's memory it needs to run comfortably
/// alongside the DAW; `OllamaTag` is used when Ollama is installed, `GgufUrl` otherwise.
public sealed record CatalogModel(string Name, string Blurb, string OllamaTag, string GgufUrl, long ApproxBytes, int MinMemoryGb)
{
    public string GgufFile => GgufUrl[(GgufUrl.LastIndexOf('/') + 1)..];
    public string SizeText => $"{ApproxBytes / 1e9:0.#} GB";
}

/// What this computer has, for picking a model.
public sealed record Machine(long MemoryBytes, int Cores, string Arch, long FreeDiskBytes, bool AppleSilicon)
{
    public double MemoryGb => MemoryBytes / 1073741824.0;

    public string Summary =>
        $"This computer: {MemoryGb:0} GB memory, {Cores} CPU cores{(AppleSilicon ? ", Apple Silicon" : "")}, {FreeDiskBytes / 1e9:0} GB free disk";

    public static Machine Current(string modelsDir)
    {
        long free = 0;
        try
        {
            Directory.CreateDirectory(modelsDir);
            free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(modelsDir))!).AvailableFreeSpace;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        var arch = RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant();
        return new Machine(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes, Environment.ProcessorCount, arch, free,
                           OperatingSystem.IsMacOS() && RuntimeInformation.OSArchitecture == Architecture.Arm64);
    }
}

/// One line of the model drop-down: a catalog model, whether this computer can run it, and whether it's the pick.
public sealed record ModelOffer(CatalogModel Model, bool Fits, bool Recommended, bool Installed, string Why)
{
    public string Label =>
        $"{(Recommended ? "★ " : "")}{Model.Name} · {Model.SizeText} · {(Installed ? "installed" : Fits ? Model.Blurb : $"needs {Model.MinMemoryGb} GB memory")}";

    public override string ToString() => Label;
}

/// The models Booth offers to download, ranked for this computer, and the downloads themselves.
/// Small instruct models that follow a JSON schema well; Booth only needs them to plan its own steps.
public static class LocalCatalog
{
    public static readonly CatalogModel[] All =
    [
        new("Qwen3 1.7B", "fastest, for older or 4–8 GB computers", "qwen3:1.7b",
            "https://huggingface.co/unsloth/Qwen3-1.7B-GGUF/resolve/main/Qwen3-1.7B-Q4_K_M.gguf", 1_100_000_000, 4),
        new("Llama 3.2 3B", "small and quick", "llama3.2:3b",
            "https://huggingface.co/bartowski/Llama-3.2-3B-Instruct-GGUF/resolve/main/Llama-3.2-3B-Instruct-Q4_K_M.gguf", 2_000_000_000, 6),
        new("Qwen3 4B", "best balance for 8–16 GB", "qwen3:4b",
            "https://huggingface.co/Qwen/Qwen3-4B-GGUF/resolve/main/Qwen3-4B-Q4_K_M.gguf", 2_500_000_000, 8),
        new("Gemma 3 4B", "Google's small model, good with words", "gemma3:4b",
            "https://huggingface.co/unsloth/gemma-3-4b-it-GGUF/resolve/main/gemma-3-4b-it-Q4_K_M.gguf", 2_500_000_000, 8),
        new("Qwen3 8B", "smarter, for 16 GB and up", "qwen3:8b",
            "https://huggingface.co/Qwen/Qwen3-8B-GGUF/resolve/main/Qwen3-8B-Q4_K_M.gguf", 5_000_000_000, 16),
        new("Qwen3 14B", "smartest here, for 32 GB and up", "qwen3:14b",
            "https://huggingface.co/Qwen/Qwen3-14B-GGUF/resolve/main/Qwen3-14B-Q4_K_M.gguf", 9_000_000_000, 28),
    ];

    /// Booth's own folders: downloaded models, and llama.cpp when Booth fetched it.
    public static string BoothFolder =>
        OperatingSystem.IsMacOS()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support", "Booth")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Booth");
    public static string ModelsDir => Path.Combine(BoothFolder, "models");
    public static string RuntimeDir => Path.Combine(BoothFolder, "llama.cpp");

    /// The memory a model may use: the DAW, Booth and the OS need the rest. Intel Macs and PCs without a big GPU run
    /// models on the CPU, so the same model feels slower there; the tiers below already leave room for that.
    public static List<ModelOffer> Offers(Machine m, IEnumerable<LocalModel> installed)
    {
        var have = installed.ToList();
        bool Installed(CatalogModel c) => have.Any(l =>
            l.ServeName.Equals(c.OllamaTag, StringComparison.OrdinalIgnoreCase)
            || (l.Path is { } p && Path.GetFileName(p).Equals(c.GgufFile, StringComparison.OrdinalIgnoreCase)));
        var gb = m.MemoryGb + 0.5;   // 15.8 GB reported for a 16 GB machine
        var fits = All.Where(c => c.MinMemoryGb <= gb && c.ApproxBytes * 1.1 < Math.Max(m.FreeDiskBytes, 0) + (Installed(c) ? c.ApproxBytes * 2 : 0)).ToList();
        // The best Qwen3 that fits: it follows Booth's JSON plan most reliably in testing across sizes.
        var pick = fits.Where(c => c.Name.StartsWith("Qwen3")).LastOrDefault() ?? fits.LastOrDefault();
        return All.Select(c =>
        {
            var ok = fits.Contains(c);
            var why = c == pick ? $"Recommended for {m.MemoryGb:0} GB of memory."
                : !ok && c.MinMemoryGb > gb ? $"Needs about {c.MinMemoryGb} GB of memory; this computer has {m.MemoryGb:0} GB."
                : !ok ? $"Needs {c.SizeText} of free disk."
                : "";
            return new ModelOffer(c, ok, c == pick, Installed(c), why);
        }).ToList();
    }

    // ---------- downloads ----------

    static readonly HttpClient Http = CreateHttp();
    static HttpClient CreateHttp()
    {
        var h = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        h.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Booth", "1.0"));
        return h;
    }

    /// Pull a model with Ollama (it must be running). Reports progress 0..1.
    public static async Task PullWithOllamaAsync(CatalogModel c, IProgress<(string Text, double Fraction)> progress, CancellationToken ct)
    {
        var body = new JsonObject { ["model"] = c.OllamaTag, ["stream"] = true }.ToJsonString();
        using var req = new HttpRequestMessage(HttpMethod.Post, "http://127.0.0.1:11434/api/pull") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        using var res = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        res.EnsureSuccessStatusCode();
        using var reader = new StreamReader(await res.Content.ReadAsStreamAsync(ct));
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            if (line.Length == 0) continue;
            var j = JsonNode.Parse(line);
            if (j?["error"] is { } err) throw new InvalidOperationException($"Ollama: {err}");
            var status = j?["status"]?.ToString() ?? "";
            var total = j?["total"]?.GetValue<long>() ?? 0;
            var done = j?["completed"]?.GetValue<long>() ?? 0;
            progress.Report(total > 0 ? ($"Downloading {c.Name} with Ollama · {done / 1e9:0.0} of {total / 1e9:0.0} GB", (double)done / total)
                                      : ($"Ollama: {status}", -1));
        }
    }

    /// Download the GGUF file into Booth's models folder. Resumes a stopped download.
    public static async Task<string> DownloadGgufAsync(CatalogModel c, IProgress<(string Text, double Fraction)> progress, CancellationToken ct)
    {
        Directory.CreateDirectory(ModelsDir);
        var final = Path.Combine(ModelsDir, c.GgufFile);
        if (File.Exists(final) && LocalAI.IsGguf(final)) return final;
        await DownloadFileAsync(c.GgufUrl, final, $"Downloading {c.Name}", progress, ct);
        if (!LocalAI.IsGguf(final)) { File.Delete(final); throw new InvalidOperationException($"The {c.Name} download isn't a model file. Try again later."); }
        return final;
    }

    static async Task DownloadFileAsync(string url, string final, string label, IProgress<(string Text, double Fraction)> progress, CancellationToken ct)
    {
        var part = final + ".part";
        var have = File.Exists(part) ? new FileInfo(part).Length : 0;
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (have > 0) req.Headers.Range = new RangeHeaderValue(have, null);
        using var res = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (res.StatusCode == System.Net.HttpStatusCode.RequestedRangeNotSatisfiable) { File.Move(part, final, true); return; }
        res.EnsureSuccessStatusCode();
        if (res.StatusCode != System.Net.HttpStatusCode.PartialContent) have = 0;
        var total = have + (res.Content.Headers.ContentLength ?? 0);
        await using (var file = new FileStream(part, have > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20, true))
        await using (var net = await res.Content.ReadAsStreamAsync(ct))
        {
            var buf = new byte[1 << 20];
            var done = have;
            var last = DateTime.MinValue;
            int n;
            while ((n = await net.ReadAsync(buf, ct)) > 0)
            {
                await file.WriteAsync(buf.AsMemory(0, n), ct);
                done += n;
                if ((DateTime.UtcNow - last).TotalMilliseconds > 250)
                {
                    last = DateTime.UtcNow;
                    progress.Report(total > 0 ? ($"{label} · {Size(done)} of {Size(total)}", (double)done / total) : ($"{label} · {Size(done)}", -1));
                }
            }
        }
        File.Move(part, final, true);
    }

    /// "1.23 GB" for models, "28 MB" for the llama.cpp download.
    public static string Size(long bytes) => bytes >= 1_000_000_000 ? $"{bytes / 1e9:0.00} GB" : $"{bytes / 1e6:0} MB";

    /// llama.cpp's release asset for this computer, e.g. "llama-b7352-bin-win-cpu-x64.zip".
    public static bool IsLlamaAsset(string name, bool windows, bool mac, Architecture arch)
    {
        var n = name.ToLowerInvariant();
        if (!(n.EndsWith(".zip") || n.EndsWith(".tar.gz")) || !n.StartsWith("llama-")) return false;
        if (windows) return n.Contains(arch == Architecture.Arm64 ? "-bin-win-cpu-arm64" : "-bin-win-cpu-x64");
        if (mac) return n.Contains(arch == Architecture.Arm64 ? "-bin-macos-arm64" : "-bin-macos-x64");
        return n.Contains(arch == Architecture.Arm64 ? "-bin-ubuntu-arm64" : "-bin-ubuntu-x64") && !n.Contains("vulkan");
    }

    /// The newest uploaded llama.cpp build for this computer among `releases` (GitHub's list, newest first).
    public static JsonNode? PickLlamaAsset(JsonArray releases, bool windows, bool mac, Architecture arch) =>
        releases.Where(r => r?["draft"]?.GetValue<bool>() != true)
            .SelectMany(r => r?["assets"] as JsonArray ?? [])
            .FirstOrDefault(a => IsLlamaAsset(a?["name"]?.ToString() ?? "", windows, mac, arch)
                                 && (a?["state"]?.ToString() ?? "uploaded") == "uploaded");

    /// Fetch llama.cpp's llama-server from its GitHub releases into Booth's folder, when no runner is installed.
    public static async Task<string> EnsureLlamaServerAsync(IProgress<(string Text, double Fraction)> progress, CancellationToken ct)
    {
        if (LocalAI.FindProgram("llama-server") is { } have) return have;
        progress.Report(("Finding llama.cpp, the engine that runs the model", -1));
        // llama.cpp publishes its builds (b1234) as prereleases, and "latest" can be a release with no builds in it,
        // so look through the recent releases for the newest fully uploaded build for this computer.
        var releases = JsonNode.Parse(await Http.GetStringAsync("https://api.github.com/repos/ggml-org/llama.cpp/releases?per_page=20", ct)) as JsonArray ?? [];
        var asset = PickLlamaAsset(releases, OperatingSystem.IsWindows(), OperatingSystem.IsMacOS(), RuntimeInformation.OSArchitecture)
            ?? throw new InvalidOperationException("Couldn't find a llama.cpp build for this computer. Install Ollama (ollama.com) instead.");
        var name = asset["name"]!.ToString();
        Directory.CreateDirectory(RuntimeDir);
        var archive = Path.Combine(RuntimeDir, name);
        await DownloadFileAsync(asset["browser_download_url"]!.ToString(), archive, "Downloading llama.cpp", progress, ct);
        progress.Report(("Unpacking llama.cpp", -1));
        var dest = Path.Combine(RuntimeDir, Path.GetFileNameWithoutExtension(name.Replace(".tar.gz", "")));
        if (Directory.Exists(dest)) Directory.Delete(dest, true);
        Directory.CreateDirectory(dest);
        if (name.EndsWith(".zip")) ZipFile.ExtractToDirectory(archive, dest);
        else
        {
            await using var gz = new GZipStream(File.OpenRead(archive), CompressionMode.Decompress);
            await TarFile.ExtractToDirectoryAsync(gz, dest, true, ct);
        }
        File.Delete(archive);
        var exe = Directory.EnumerateFiles(dest, OperatingSystem.IsWindows() ? "llama-server.exe" : "llama-server", SearchOption.AllDirectories).FirstOrDefault()
                  ?? throw new InvalidOperationException("The llama.cpp download had no llama-server in it.");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(exe, File.GetUnixFileMode(exe) | UnixFileMode.UserExecute);
        return exe;
    }
}
