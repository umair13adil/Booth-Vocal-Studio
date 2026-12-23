using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;

namespace Booth.Core.Agent;

/// A model on this computer that Ask Booth can use for free.
/// `Endpoint` is set when a local server is already serving it (OpenAI-compatible base URL, e.g. http://127.0.0.1:11434/v1).
/// `Path` is the GGUF file when Booth found the file itself; `ServeName` is the name the server knows it by.
public sealed record LocalModel(string Id, string Name, string? Quant, long SizeBytes, string Source, string? Path, string? Endpoint, string ServeName)
{
    public bool Running => Endpoint is not null;

    public string Label
    {
        get
        {
            var size = SizeBytes > 0 ? $" · {SizeBytes / 1e9:0.#} GB" : "";
            return $"{Name}{(Quant is null ? "" : " " + Quant)} · {Source}{size}{(Running ? " · running" : "")}";
        }
    }

    public override string ToString() => Label;
}

/// Finds AI models that are already on this computer, the same way Tidy does: local servers that are running now
/// (Ollama, LM Studio, llama.cpp's llama-server, Jan) and GGUF files in the folders those tools download into.
/// It reads file names, sizes and the 4-byte GGUF header, never anything else.
public static class LocalAI
{
    public static readonly (string Source, int Port, string Path)[] Servers =
    [
        ("Ollama", 11434, "/v1"),
        ("LM Studio", 1234, "/v1"),
        ("llama.cpp server", 8080, "/v1"),
        // Not Jan's server: it can also list cloud models it forwards to OpenAI and others. Jan's downloaded files are still found on disk.
    ];

    static readonly HttpClient Probe = new() { Timeout = TimeSpan.FromSeconds(2) };

    static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// Everything Booth can use: running servers first, then files on disk. One entry per model.
    public static async Task<List<LocalModel>> DetectAsync(CancellationToken ct = default)
    {
        var running = await RunningAsync(ct);
        var disk = await Task.Run(() => OnDisk(SearchLocations(), OllamaModelsDir()), ct);
        return Merge(running, disk);
    }

    /// Running servers win: an Ollama model that Ollama is serving is listed once, as running.
    /// When LM Studio's server is up it lists every model LM Studio has downloaded, so its files aren't listed again.
    public static List<LocalModel> Merge(List<LocalModel> running, List<LocalModel> disk)
    {
        var ids = running.Select(m => m.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var lmStudioUp = running.Any(m => m.Source == "LM Studio");
        var all = new List<LocalModel>(running);
        foreach (var m in disk)
        {
            if (ids.Contains(m.Id)) continue;
            if (lmStudioUp && m.Source == "LM Studio") continue;
            all.Add(m);
        }
        return all;
    }

    /// Ask each known local server which models it has. A server that isn't running costs one refused connection.
    public static async Task<List<LocalModel>> RunningAsync(CancellationToken ct = default)
    {
        var tasks = Servers.Select(async s =>
        {
            var baseUrl = $"http://127.0.0.1:{s.Port}";
            try
            {
                if (s.Source == "Ollama")
                {
                    var tags = JsonNode.Parse(await Probe.GetStringAsync(baseUrl + "/api/tags", ct));
                    return OllamaTags(tags, baseUrl + s.Path);
                }
                var list = JsonNode.Parse(await Probe.GetStringAsync(baseUrl + s.Path + "/models", ct));
                return ServerModels(list, s.Source, baseUrl + s.Path);
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException) { return []; }
        });
        return (await Task.WhenAll(tasks)).SelectMany(x => x).ToList();
    }

    /// Ollama's /api/tags: { models: [ { name: "llama3.2:3b", size: 2019393189 } ] }
    public static List<LocalModel> OllamaTags(JsonNode? tags, string endpoint) =>
        (tags?["models"] as JsonArray ?? [])
        .Where(m => !IsOllamaCloud(m))
        .Select(m => (Name: m?["name"]?.GetValue<string>() ?? m?["model"]?.GetValue<string>(), Size: m?["size"]?.GetValue<long>() ?? 0))
        .Where(m => !string.IsNullOrEmpty(m.Name) && Usable(m.Name!))
        .Select(m => new LocalModel("ollama:" + m.Name, m.Name!, null, m.Size, "Ollama", null, endpoint, m.Name!))
        .ToList();

    /// Ollama can also list cloud models ("gpt-oss:120b-cloud") that it runs on ollama.com, not here. Booth never offers those.
    public static bool IsOllamaCloud(JsonNode? m)
    {
        var name = (m?["name"] ?? m?["model"])?.ToString().ToLowerInvariant() ?? "";
        return name.EndsWith("-cloud") || name.EndsWith(":cloud") || name.Contains("-cloud:") || m?["remote_host"] is not null || m?["remote_model"] is not null;
    }

    /// OpenAI-style /v1/models: { data: [ { id: "qwen3-4b" } ] }
    public static List<LocalModel> ServerModels(JsonNode? list, string source, string endpoint) =>
        (list?["data"] as JsonArray ?? [])
        .Select(m => m?["id"]?.GetValue<string>())
        .OfType<string>()
        .Where(Usable)
        .Select(id =>
        {
            var file = System.IO.Path.GetFileName(id.Replace('\\', '/'));
            var (name, quant) = Describe(file);
            return new LocalModel($"{source}:{id}", name, quant, 0, source, null, endpoint, id);
        })
        .ToList();

    /// Vision projectors, embedding and reranking models can't plan anything.
    static bool Usable(string name)
    {
        var lower = name.ToLowerInvariant();
        return !(lower.Contains("mmproj") || lower.Contains("embed") || lower.Contains("rerank") || lower.Contains("whisper"));
    }

    // ---------- files on disk ----------

    public static string OllamaModelsDir() =>
        Environment.GetEnvironmentVariable("OLLAMA_MODELS") is { Length: > 0 } d ? d : System.IO.Path.Combine(Home, ".ollama", "models");

    /// Where local-AI tools keep their downloads. Each entry is (label, folder, how deep to search).
    public static List<(string Label, string Dir, int Depth)> SearchLocations(string? home = null)
    {
        home ??= Home;
        var list = new List<(string, string, int)>();
        if (Environment.GetEnvironmentVariable("LLAMA_CACHE") is { Length: > 0 } lc) list.Add(("llama.cpp cache", lc, 2));
        if (OperatingSystem.IsWindows())
            list.Add(("llama.cpp cache", System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "llama.cpp"), 2));
        else if (OperatingSystem.IsMacOS())
            list.Add(("llama.cpp cache", System.IO.Path.Combine(home, "Library", "Caches", "llama.cpp"), 2));
        list.Add(("llama.cpp cache", System.IO.Path.Combine(home, ".cache", "llama.cpp"), 2));

        var hf = Environment.GetEnvironmentVariable("HF_HUB_CACHE") is { Length: > 0 } h ? h
            : Environment.GetEnvironmentVariable("HF_HOME") is { Length: > 0 } hh ? System.IO.Path.Combine(hh, "hub")
            : System.IO.Path.Combine(home, ".cache", "huggingface", "hub");
        list.Add(("Hugging Face cache", hf, 5));

        list.Add(("LM Studio", System.IO.Path.Combine(home, ".lmstudio", "models"), 4));
        list.Add(("LM Studio", System.IO.Path.Combine(home, ".cache", "lm-studio", "models"), 4));
        list.Add(("Jan", System.IO.Path.Combine(home, "jan", "models"), 4));
        list.Add(("Booth", LocalCatalog.ModelsDir, 1));
        // The Store version also finds what a Booth installed another way downloaded.
        if (AppFolder.Package is not null) list.Add(("Booth", System.IO.Path.Combine(AppFolder.Usual, "models"), 1));
        return list;
    }

    /// GGUF model files in `locations`, plus models pulled with Ollama.
    public static List<LocalModel> OnDisk(IEnumerable<(string Label, string Dir, int Depth)> locations, string ollamaDir)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var found = new List<LocalModel>();
        foreach (var (label, dir, depth) in locations)
        {
            var files = new List<string>();
            WalkGguf(dir, depth, files);
            foreach (var f in files)
            {
                var file = System.IO.Path.GetFileName(f);
                if (!Usable(file) || !IsGguf(f) || !seen.Add(RealPath(f))) continue;
                var (name, quant) = Describe(file);
                found.Add(new LocalModel(f, name, quant, Length(f), label, f, null, name));
            }
        }
        foreach (var (tag, blob) in OllamaManifests(ollamaDir))
        {
            if (tag.Contains("-cloud") || tag.EndsWith(":cloud") || !Usable(tag) || !File.Exists(blob) || !seen.Add(RealPath(blob))) continue;
            found.Add(new LocalModel("ollama:" + tag, tag, null, Length(blob), "Ollama", blob, null, tag));
        }
        // Bigger models are usually better at following instructions; the list is short anyway.
        return found.OrderByDescending(m => m.SizeBytes).ToList();
    }

    static long Length(string f) { try { return new FileInfo(f).Length; } catch (IOException) { return 0; } }

    static string RealPath(string f)
    {
        try { return new FileInfo(f).ResolveLinkTarget(true)?.FullName ?? System.IO.Path.GetFullPath(f); }
        catch (IOException) { return f; }
    }

    static void WalkGguf(string dir, int depth, List<string> output)
    {
        IEnumerable<string> entries;
        try { entries = Directory.EnumerateFileSystemEntries(dir).ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
        foreach (var path in entries)
        {
            if (Directory.Exists(path)) { if (depth > 0) WalkGguf(path, depth - 1, output); }
            else if (path.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase)) output.Add(path);
        }
    }

    /// Every file llama.cpp can run starts with the four bytes "GGUF".
    public static bool IsGguf(string path)
    {
        try
        {
            using var f = File.OpenRead(path);
            Span<byte> magic = stackalloc byte[4];
            return f.Read(magic) == 4 && magic.SequenceEqual("GGUF"u8);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// Ollama keeps models as blobs named by hash, listed in manifests/<registry>/<namespace>/<model>/<tag>.
    public static List<(string Tag, string Blob)> OllamaManifests(string modelsDir)
    {
        var output = new List<(string, string)>();
        var manifests = System.IO.Path.Combine(modelsDir, "manifests");
        if (!Directory.Exists(manifests)) return output;
        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(manifests, "*", SearchOption.AllDirectories).ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return output; }
        foreach (var m in files)
        {
            try
            {
                var json = JsonNode.Parse(File.ReadAllText(m));
                var layer = (json?["layers"] as JsonArray)?.FirstOrDefault(l => l?["mediaType"]?.GetValue<string>() == "application/vnd.ollama.image.model");
                var digest = layer?["digest"]?.GetValue<string>();
                if (digest is null) continue;
                var model = System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(m));
                var ns = System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(System.IO.Path.GetDirectoryName(m)));
                var name = ns is null or "library" ? model : $"{ns}/{model}";
                output.Add(($"{name}:{System.IO.Path.GetFileName(m)}", System.IO.Path.Combine(modelsDir, "blobs", digest.Replace(':', '-'))));
            }
            catch (Exception e) when (e is IOException or System.Text.Json.JsonException or InvalidOperationException) { }
        }
        return output;
    }

    static readonly string[] Quants =
    [
        "IQ4_XS", "IQ4_NL", "IQ3_XXS", "IQ3_M", "IQ2_M", "Q2_K", "Q3_K_S", "Q3_K_M", "Q3_K_L", "Q4_K_S", "Q4_K_M", "Q4_0", "Q4_1",
        "Q5_K_S", "Q5_K_M", "Q5_0", "Q6_K", "Q8_0", "BF16", "F16", "F32",
    ];

    /// "Qwen_Qwen3-4B-GGUF_Qwen3-4B-Q4_K_M.gguf" → ("Qwen3 4B", "Q4_K_M").
    public static (string Name, string? Quant) Describe(string fileName)
    {
        var stem = fileName.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase) ? fileName[..^5] : fileName;
        // The llama.cpp cache prefixes the repo: keep the original file name after "GGUF_".
        var i = stem.LastIndexOf("GGUF_", StringComparison.Ordinal);
        var b = i >= 0 ? stem[(i + 5)..] : stem;
        var upper = b.ToUpperInvariant();
        var quant = Quants.FirstOrDefault(q => upper.Contains(q));
        var name = b;
        if (quant is not null) name = name[..upper.IndexOf(quant, StringComparison.Ordinal)];
        name = name.TrimEnd('-', '.', '_', ':').Replace('-', ' ').Replace('_', ' ').Replace(" Instruct", "").Replace(" instruct", "").Trim();
        return (name.Length == 0 ? b : name, quant);
    }

    // ---------- programs that can run a model ----------

    /// Find `stem` (e.g. "ollama", "llama-server") on PATH or where its installer puts it.
    public static string? FindProgram(string stem)
    {
        var exe = OperatingSystem.IsWindows() ? stem + ".exe" : stem;
        var dirs = new List<string>();
        dirs.Add(AppContext.BaseDirectory);
        if (Environment.GetEnvironmentVariable("PATH") is { } path) dirs.AddRange(path.Split(System.IO.Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries));
        if (OperatingSystem.IsWindows())
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            dirs.Add(System.IO.Path.Combine(local, "Programs", "Ollama"));
            dirs.Add(System.IO.Path.Combine(local, "Microsoft", "WinGet", "Links"));
            dirs.Add(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "llama.cpp"));
        }
        else
        {
            // Apps opened from the Dock or Start menu don't get the shell's PATH.
            dirs.AddRange(["/opt/homebrew/bin", "/usr/local/bin", "/usr/bin", "/Applications/Ollama.app/Contents/Resources"]);
        }
        if (dirs.Select(d => System.IO.Path.Combine(d, exe)).FirstOrDefault(File.Exists) is { } found) return found;
        // llama.cpp that Booth downloaded itself (LocalCatalog.EnsureLlamaServerAsync).
        if (stem != "llama-server" || !Directory.Exists(LocalCatalog.RuntimeDir)) return null;
        try { return Directory.EnumerateFiles(LocalCatalog.RuntimeDir, exe, SearchOption.AllDirectories).FirstOrDefault(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}

/// Starts the program that runs a local model when nothing is serving it yet, and stops what it started when Booth closes.
public sealed class LocalRuntime : IDisposable
{
    Process? llama;
    string? llamaModel;
    string? llamaEndpoint;
    Process? ollama;
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(2) };

    /// The OpenAI-compatible endpoint and model name to send to. Starts Ollama or llama-server when needed.
    public async Task<(string Endpoint, string Model)> EnsureAsync(LocalModel m, Action<string>? status = null, CancellationToken ct = default)
    {
        if (m.Endpoint is { } ep && await Up(ep + "/models", ct)) return (ep, m.ServeName);

        if (m.Source == "Ollama")
        {
            if (!await StartOllamaAsync(status, ct))
                throw new InvalidOperationException($"{m.Name} is an Ollama model, but Ollama isn't running. Open Ollama, then ask again.");
            return (OllamaUrl + "/v1", m.ServeName);
        }

        if (m.Path is null)
            throw new InvalidOperationException($"{m.Source} isn't serving {m.Name} any more. Open {m.Source} and start its server, then ask again.");

        if (llama is { HasExited: false } && llamaModel == m.Path && llamaEndpoint is { } running) return (running, "booth-local");
        StopLlama();
        // A model Booth downloaded itself comes with its engine: fetch llama.cpp if that part didn't finish.
        if (LocalAI.FindProgram("llama-server") is null && m.Source == "Booth")
            await LocalCatalog.EnsureLlamaServerAsync(new Progress<(string Text, double Fraction)>(p => status?.Invoke(p.Text)), ct);
        var server = LocalAI.FindProgram("llama-server")
                     ?? throw new InvalidOperationException(
                         $"Booth found {m.Name} ({m.Source}) but nothing to run it with. Open {(m.Source == "LM Studio" ? "LM Studio and start its server" : "LM Studio or Ollama")}, or install llama.cpp (llama-server), then ask again.");
        var port = FreePort();
        status?.Invoke($"Loading {m.Name}");
        llama = Start(server, ["--model", m.Path, "--host", "127.0.0.1", "--port", port.ToString(), "--ctx-size", "8192", "--n-gpu-layers", "99", "--jinja"]);
        await WaitAsync($"http://127.0.0.1:{port}/health", TimeSpan.FromMinutes(3), llama, ct);
        llamaModel = m.Path;
        llamaEndpoint = $"http://127.0.0.1:{port}/v1";
        return (llamaEndpoint, "booth-local");
    }

    public const string OllamaUrl = "http://127.0.0.1:11434";

    /// True when Ollama is serving, starting it first if it's installed but not running. False when it isn't installed.
    public async Task<bool> StartOllamaAsync(Action<string>? status = null, CancellationToken ct = default)
    {
        if (await Up(OllamaUrl + "/api/tags", ct)) return true;
        if (LocalAI.FindProgram("ollama") is not { } exe) return false;
        status?.Invoke("Starting Ollama");
        ollama = Start(exe, ["serve"]);
        await WaitAsync(OllamaUrl + "/api/tags", TimeSpan.FromSeconds(30), ollama, ct);
        return true;
    }

    static async Task<bool> Up(string url, CancellationToken ct)
    {
        try { using var r = await Http.GetAsync(url, ct); return r.IsSuccessStatusCode; }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return false; }
    }

    static async Task WaitAsync(string url, TimeSpan timeout, Process p, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            ct.ThrowIfCancellationRequested();
            if (p.HasExited) throw new InvalidOperationException("The local AI stopped while it was loading. The model may be too big for this computer's memory.");
            if (await Up(url, ct)) return;
            await Task.Delay(500, ct);
        }
        throw new InvalidOperationException("The local AI took too long to load.");
    }

    static Process Start(string exe, string[] args)
    {
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        var p = Process.Start(psi) ?? throw new InvalidOperationException($"Couldn't start {System.IO.Path.GetFileName(exe)}.");
        // Drain the output so the process never blocks on a full pipe.
        p.OutputDataReceived += (_, _) => { };
        p.ErrorDataReceived += (_, _) => { };
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        return p;
    }

    static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    void StopLlama()
    {
        Kill(llama);
        llama = null;
        llamaModel = null;
        llamaEndpoint = null;
    }

    static void Kill(Process? p)
    {
        try { if (p is { HasExited: false }) p.Kill(entireProcessTree: true); }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        p?.Dispose();
    }

    public void Dispose()
    {
        StopLlama();
        Kill(ollama);
        ollama = null;
    }
}
