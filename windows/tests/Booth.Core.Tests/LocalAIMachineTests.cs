using Booth.Core.Agent;
using Xunit.Abstractions;

namespace Booth.Core.Tests;

// Runs only on a real machine with BOOTH_LOCAL_E2E=1: finds the models there, shows the recommendations, and tries one.
// With BOOTH_LOCAL_E2E_DOWNLOAD=1 and nothing installed, it downloads the smallest catalog model the way Booth does.
public class LocalAIMachineTests(ITestOutputHelper log)
{
    [Fact]
    public async Task FindsRecommendsDownloadsAndTestsOnThisMachine()
    {
        if (Environment.GetEnvironmentVariable("BOOTH_LOCAL_E2E") != "1") return;
        var machine = Machine.Current(LocalCatalog.ModelsDir);
        log.WriteLine(machine.Summary);
        var found = await LocalAI.DetectAsync();
        foreach (var m in found) log.WriteLine("found: " + m.Label);
        foreach (var o in LocalCatalog.Offers(machine, found)) log.WriteLine($"offer: {o.Label} {o.Why}");
        log.WriteLine("ollama: " + (LocalAI.FindProgram("ollama") ?? "not installed") + " · llama-server: " + (LocalAI.FindProgram("llama-server") ?? "not installed"));

        using var runtime = new LocalRuntime();
        var progress = new Progress<(string Text, double Fraction)>(p => { if (p.Fraction < 0 || (int)(p.Fraction * 100) % 10 == 0) log.WriteLine(p.Text); });
        if (found.Count == 0 && Environment.GetEnvironmentVariable("BOOTH_LOCAL_E2E_DOWNLOAD") == "1")
        {
            var small = LocalCatalog.All[0];
            if (await runtime.StartOllamaAsync()) await LocalCatalog.PullWithOllamaAsync(small, progress, default);
            else { await LocalCatalog.DownloadGgufAsync(small, progress, default); await LocalCatalog.EnsureLlamaServerAsync(progress, default); }
            found = await LocalAI.DetectAsync();
            foreach (var m in found) log.WriteLine("found after download: " + m.Label);
        }
        if (found.Count == 0) { log.WriteLine("No local model to test."); return; }

        var pick = found.FirstOrDefault(m => m.Running) ?? found[0];
        var (endpoint, model) = await runtime.EnsureAsync(pick, s => log.WriteLine(s));
        log.WriteLine($"serving {pick.Name} at {endpoint} as {model}");
        var (ok, summary, took) = await LocalPlanner.TestAsync(endpoint, model);
        log.WriteLine($"test: ok={ok} in {took.TotalSeconds:0.0} s · {summary}");
        Assert.True(ok, summary);
    }
}
