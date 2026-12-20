using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Booth.Core.Agent;

namespace Booth.Core.Tests;

// Ask Booth on this computer: finding local models, recommending one for the machine, and the checked JSON plan.
public class LocalAITests
{
    static string TempDir()
    {
        var d = Path.Combine(Path.GetTempPath(), $"booth-local-{Guid.NewGuid():N}");
        Directory.CreateDirectory(d);
        return d;
    }

    [Theory]
    [InlineData("Qwen_Qwen3-4B-GGUF_Qwen3-4B-Q4_K_M.gguf", "Qwen3 4B", "Q4_K_M")]
    [InlineData("Llama-3.2-3B-Instruct-Q4_K_M.gguf", "Llama 3.2 3B", "Q4_K_M")]
    [InlineData("gemma-3-4b-it-Q8_0.gguf", "gemma 3 4b it", "Q8_0")]
    [InlineData("qwen3:4b", "qwen3:4b", null)]
    public void DescribesModelFileNames(string file, string name, string? quant) =>
        Assert.Equal((name, quant), LocalAI.Describe(file));

    [Fact]
    public void FindsGgufFilesAndOllamaModelsAndSkipsTheRest()
    {
        var root = TempDir();
        try
        {
            var cache = Path.Combine(root, "llama.cpp");
            Directory.CreateDirectory(cache);
            File.WriteAllBytes(Path.Combine(cache, "Qwen_Qwen3-4B-GGUF_Qwen3-4B-Q4_K_M.gguf"), "GGUF...."u8.ToArray());
            File.WriteAllBytes(Path.Combine(cache, "broken.gguf"), "nope"u8.ToArray());
            File.WriteAllBytes(Path.Combine(cache, "mmproj-x.gguf"), "GGUF"u8.ToArray());
            File.WriteAllBytes(Path.Combine(cache, "nomic-embed-text.gguf"), "GGUF"u8.ToArray());

            var ollama = Path.Combine(root, "ollama");
            var manifest = Path.Combine(ollama, "manifests", "registry.ollama.ai", "library", "llama3.2");
            Directory.CreateDirectory(manifest);
            Directory.CreateDirectory(Path.Combine(ollama, "blobs"));
            File.WriteAllText(Path.Combine(manifest, "3b"),
                """{"layers":[{"mediaType":"application/vnd.ollama.image.model","digest":"sha256:abc"}]}""");
            File.WriteAllBytes(Path.Combine(ollama, "blobs", "sha256-abc"), "GGUF1234567"u8.ToArray());

            var found = LocalAI.OnDisk([("llama.cpp cache", cache, 2)], ollama);
            Assert.Equal(2, found.Count);
            var o = found.Single(m => m.Source == "Ollama");
            Assert.Equal("ollama:llama3.2:3b", o.Id);
            Assert.Equal("llama3.2:3b", o.ServeName);
            var q = found.Single(m => m.Source == "llama.cpp cache");
            Assert.Equal("Qwen3 4B", q.Name);
            Assert.Equal("Q4_K_M", q.Quant);
            Assert.False(q.Running);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void ReadsWhatRunningServersList()
    {
        var tags = JsonNode.Parse("""{"models":[{"name":"qwen3:4b","size":2500000000},{"name":"nomic-embed-text:latest","size":1}]}""");
        var o = LocalAI.OllamaTags(tags, "http://127.0.0.1:11434/v1");
        Assert.Single(o);
        Assert.Equal("ollama:qwen3:4b", o[0].Id);
        Assert.True(o[0].Running);

        var list = JsonNode.Parse("""{"data":[{"id":"qwen3-8b"},{"id":"text-embedding-nomic"}]}""");
        var lm = LocalAI.ServerModels(list, "LM Studio", "http://127.0.0.1:1234/v1");
        Assert.Single(lm);
        Assert.Equal("qwen3-8b", lm[0].ServeName);
    }

    [Fact]
    public void NeverOffersOllamaCloudModels()
    {
        var tags = JsonNode.Parse("""
            {"models":[{"name":"qwen3:4b","size":2500000000},{"name":"gpt-oss:120b-cloud","size":384},
                       {"name":"deepseek-v3.1:671b-cloud","remote_host":"https://ollama.com:443","remote_model":"deepseek-v3.1:671b"}]}
            """);
        Assert.Equal(["qwen3:4b"], LocalAI.OllamaTags(tags, "http://127.0.0.1:11434/v1").Select(m => m.ServeName));
    }

    [Theory]
    [InlineData("http://127.0.0.1:11434/v1", true)]
    [InlineData("http://localhost:1234/v1", true)]
    [InlineData("http://[::1]:8080/v1", true)]
    [InlineData("https://api.openai.com/v1", false)]
    [InlineData("http://192.168.1.20:11434/v1", false)]
    public void LocalAsksOnlyGoToThisComputer(string url, bool ok)
    {
        Assert.Equal(ok, CloudGuard.IsThisComputer(url));
        if (!ok) Assert.Throws<InvalidOperationException>(() => CloudGuard.RequireThisComputer(url));
    }

    [Fact]
    public async Task TheLocalPlannerRefusesARemoteEndpoint() =>
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            LocalPlanner.AskAsync("https://api.openai.com/v1", "gpt", [], "{}", "drums busier", false, CancellationToken.None));

    [Fact]
    public void RunningServersWinOverFilesOnDisk()
    {
        var running = new List<LocalModel>
        {
            new("ollama:qwen3:4b", "qwen3:4b", null, 1, "Ollama", null, "http://127.0.0.1:11434/v1", "qwen3:4b"),
            new("LM Studio:qwen3-8b", "qwen3 8b", null, 0, "LM Studio", null, "http://127.0.0.1:1234/v1", "qwen3-8b"),
        };
        var disk = new List<LocalModel>
        {
            new("ollama:qwen3:4b", "qwen3:4b", null, 1, "Ollama", "/blob", null, "qwen3:4b"),
            new("/lm/Qwen3-8B-Q4_K_M.gguf", "Qwen3 8B", "Q4_K_M", 1, "LM Studio", "/lm/Qwen3-8B-Q4_K_M.gguf", null, "Qwen3 8B"),
            new("/hf/x.gguf", "X", null, 1, "Hugging Face cache", "/hf/x.gguf", null, "X"),
        };
        var all = LocalAI.Merge(running, disk);
        Assert.Equal(3, all.Count);
        Assert.True(all.Single(m => m.Id == "ollama:qwen3:4b").Running);
        Assert.DoesNotContain(all, m => m.Path == "/lm/Qwen3-8B-Q4_K_M.gguf");
    }

    static Machine Pc(int gb, long freeGb = 500) => new(gb * 1073741824L, 8, "x64", freeGb * 1_000_000_000, false);

    [Theory]
    [InlineData(4, "Qwen3 1.7B")]
    [InlineData(8, "Qwen3 4B")]
    [InlineData(16, "Qwen3 8B")]
    [InlineData(32, "Qwen3 14B")]
    public void RecommendsTheBestModelThatFitsThisComputer(int gb, string pick)
    {
        var offers = LocalCatalog.Offers(Pc(gb), []);
        Assert.Equal(pick, offers.Single(o => o.Recommended).Model.Name);
        Assert.All(offers.Where(o => o.Model.MinMemoryGb > gb + 0.5), o => Assert.False(o.Fits));
    }

    [Fact]
    public void A16GbMachineReporting15point8GbStillGetsThe8B()
    {
        var m = new Machine((long)(15.8 * 1073741824), 8, "x64", 500_000_000_000, false);
        Assert.Equal("Qwen3 8B", LocalCatalog.Offers(m, []).Single(o => o.Recommended).Model.Name);
    }

    [Fact]
    public void ModelsThatDontFitOnDiskAreNotRecommended()
    {
        var offers = LocalCatalog.Offers(Pc(16, freeGb: 2), []);
        Assert.Equal("Qwen3 1.7B", offers.Single(o => o.Recommended).Model.Name);
        Assert.False(offers.Single(o => o.Model.Name == "Qwen3 8B").Fits);
    }

    [Fact]
    public void MarksModelsAlreadyInstalled()
    {
        var installed = new LocalModel("ollama:qwen3:4b", "qwen3:4b", null, 1, "Ollama", null, null, "qwen3:4b");
        var offers = LocalCatalog.Offers(Pc(8), [installed]);
        Assert.True(offers.Single(o => o.Model.Name == "Qwen3 4B").Installed);
        Assert.Contains("installed", offers.Single(o => o.Model.Name == "Qwen3 4B").Label);
    }

    [Theory]
    [InlineData("llama-b7352-bin-win-cpu-x64.zip", true, false, Architecture.X64, true)]
    [InlineData("llama-b7352-bin-win-cuda-12.4-x64.zip", true, false, Architecture.X64, false)]
    [InlineData("cudart-llama-bin-win-cuda-12.4-x64.zip", true, false, Architecture.X64, false)]
    [InlineData("llama-b7352-bin-macos-arm64.zip", false, true, Architecture.Arm64, true)]
    [InlineData("llama-b7352-bin-macos-arm64.tar.gz", false, true, Architecture.Arm64, true)]
    [InlineData("llama-b7352-bin-macos-x64.zip", false, true, Architecture.Arm64, false)]
    public void PicksTheRightLlamaCppBuild(string name, bool win, bool mac, Architecture arch, bool ok) =>
        Assert.Equal(ok, LocalCatalog.IsLlamaAsset(name, win, mac, arch));

    [Fact]
    public void FindsTheLlamaCppBuildInPrereleasesNotJustLatest()
    {
        var releases = JsonNode.Parse("""
            [
              {"tag_name":"v1.2.0","draft":false,"prerelease":false,"assets":[{"name":"nightly-tag.txt","state":"uploaded"}]},
              {"tag_name":"b13549","draft":false,"prerelease":true,"assets":[{"name":"llama-b13549-bin-win-cpu-x64.zip","state":"new"}]},
              {"tag_name":"b13548","draft":false,"prerelease":true,"assets":[
                {"name":"llama-b13548-bin-win-cuda-12.4-x64.zip","state":"uploaded"},
                {"name":"llama-b13548-bin-win-cpu-x64.zip","state":"uploaded","browser_download_url":"https://example/b13548.zip"}]}
            ]
            """)!.AsArray();
        var a = LocalCatalog.PickLlamaAsset(releases, true, false, Architecture.X64);
        Assert.Equal("llama-b13548-bin-win-cpu-x64.zip", a?["name"]?.ToString());
        Assert.Null(LocalCatalog.PickLlamaAsset(releases, false, true, Architecture.Arm64));
    }

    [Theory]
    [InlineData(28_400_000, "28 MB")]
    [InlineData(1_234_000_000, "1.23 GB")]
    public void ShowsSmallDownloadsInMegabytes(long bytes, string text) => Assert.Equal(text, LocalCatalog.Size(bytes));

    [Fact]
    public void KeepsOnlyStepsBoothCanRun()
    {
        var plan = LocalPlanner.Parse("""
            <think>The singer wants busier drums.</think>
            {"steps":[
              {"do":"change","change":"upbeat"},
              {"do":"level","lane":"drums","db":12},
              {"do":"level","lane":"choir","db":2},
              {"do":"delete_vocal"},
              {"do":"vocal","tone":1.7},
              {"do":"drums","kit":"808","style":"polka"}
            ],"reply":"I gave it more bounce."}
            """);
        Assert.Equal("I gave it more bounce.", plan.Reply);
        Assert.Equal(["booth_change", "booth_set_level", "booth_set_vocal_sound", "booth_set_drums"], plan.Steps.Select(s => s.Tool));
        Assert.Equal(6, plan.Steps[1].Input["db"].GetDouble());          // clamped to +6
        Assert.Equal(1, plan.Steps[2].Input["tone"].GetDouble());        // clamped to 0..1
        Assert.False(plan.Steps[3].Input.ContainsKey("style"));          // unknown style dropped, kit kept
        Assert.Equal(2, plan.Dropped);
    }

    [Fact]
    public void NoMoreThanFourSteps()
    {
        var steps = string.Join(",", Enumerable.Repeat("""{"do":"change","change":"lift"}""", 7));
        var plan = LocalPlanner.Parse($$"""{"steps":[{{steps}}],"reply":"ok"}""");
        Assert.Equal(LocalPlanner.MaxSteps, plan.Steps.Count);
    }

    [Fact]
    public void ARepliesWithoutJsonIsAnError() =>
        Assert.Throws<FormatException>(() => LocalPlanner.Parse("Sure! I'll make the drums busier."));

    [Fact]
    public void TheRequestAsksForTheSchemaAndNoThinkingByDefault()
    {
        var r = LocalPlanner.Request("qwen3:4b", "drums busier", "{}", think: false);
        Assert.Equal("json_schema", r["response_format"]!["type"]!.ToString());
        Assert.False(r["chat_template_kwargs"]!["enable_thinking"]!.GetValue<bool>());
        Assert.DoesNotContain("response_format", LocalPlanner.Request("m", "a", "{}", false, "none").Select(kv => kv.Key));
    }

    /// A tiny OpenAI-compatible server: answers every chat completion with `reply`, after `reject` 400s.
    static (HttpListener Server, string Url) FakeServer(string content, int reject = 0)
    {
        var port = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        port.Start();
        var p = ((IPEndPoint)port.LocalEndpoint).Port;
        port.Stop();
        var server = new HttpListener();
        server.Prefixes.Add($"http://127.0.0.1:{p}/");
        server.Start();
        var left = reject;
        _ = Task.Run(async () =>
        {
            while (server.IsListening)
            {
                HttpListenerContext ctx;
                try { ctx = await server.GetContextAsync(); } catch { return; }
                using var body = new StreamReader(ctx.Request.InputStream);
                await body.ReadToEndAsync();
                string json;
                if (left-- > 0) { ctx.Response.StatusCode = 400; json = """{"error":{"message":"response_format not supported"}}"""; }
                else json = new JsonObject
                {
                    ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = content } }),
                    ["usage"] = new JsonObject { ["prompt_tokens"] = 900, ["completion_tokens"] = 40 },
                }.ToJsonString();
                var bytes = Encoding.UTF8.GetBytes(json);
                ctx.Response.ContentType = "application/json";
                await ctx.Response.OutputStream.WriteAsync(bytes);
                ctx.Response.Close();
            }
        });
        return (server, $"http://127.0.0.1:{p}/v1");
    }

    [Fact]
    public async Task RunsTheCheckedPlanThroughBoothsTools()
    {
        var (server, url) = FakeServer("""{"steps":[{"do":"change","change":"upbeat"},{"do":"level","lane":"vocal","db":2}],"reply":"More bounce, and you're up front."}""", reject: 1);
        try
        {
            var ran = new List<string>();
            var empty = JsonSerializer.SerializeToElement(new { type = "object", properties = new { }, required = Array.Empty<string>() });
            List<AgentTool> tools =
            [
                new("booth_change", "", empty, i => { ran.Add("change " + i["change"].GetString()); return "ok"; }),
                new("booth_set_level", "", empty, i => { ran.Add($"level {i["lane"].GetString()} {i["db"].GetDouble()}"); return "ok"; }),
            ];
            var (reply, use, calls, _) = await LocalPlanner.AskAsync(url, "test", tools, "{}", "more upbeat and my voice louder", false, CancellationToken.None);
            Assert.Equal(["change upbeat", "level vocal 2"], ran);
            Assert.Equal("More bounce, and you're up front.", reply);
            Assert.Equal(2, calls);                 // the schema was refused once, then plain JSON mode
            Assert.Equal(940, use.Total);
        }
        finally { server.Stop(); }
    }

    [Fact]
    public async Task TheModelTestReportsAPlan()
    {
        var (server, url) = FakeServer("""{"steps":[{"do":"drums","style":"busy"},{"do":"vocal","tone":0.7}],"reply":"Busier drums, brighter you."}""");
        try
        {
            var (ok, summary, _) = await LocalPlanner.TestAsync(url, "test");
            Assert.True(ok);
            Assert.Contains("drums", summary);
            Assert.Contains("vocal sound", summary);
        }
        finally { server.Stop(); }
    }
}
