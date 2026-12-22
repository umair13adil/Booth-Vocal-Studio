using System.Collections.ObjectModel;
using System.Diagnostics;
using Booth.Core.Agent;
using Booth.Core.Model;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Booth.App;

// Ask Booth on this computer: find local models (Ollama, LM Studio, llama.cpp, Jan), pick one in Settings,
// and switch between local (free, private) and cloud.
public sealed partial class MainViewModel
{
    /// Starts Ollama or llama-server when a picked model needs it, and stops them when Booth closes.
    public LocalRuntime LocalRuntime { get; } = new();

    public ObservableCollection<LocalModel> LocalModels { get; } = [];
    [ObservableProperty] string settingsAiMode = "cloud";
    [ObservableProperty] LocalModel? settingsLocalModel;
    [ObservableProperty] string? localNote;
    [ObservableProperty] bool detectingLocal;

    public bool AiLocal => SettingsAiMode == "local";
    public bool AiCloud => SettingsAiMode != "local";
    [RelayCommand] void PickAiMode(string mode)
    {
        SettingsAiMode = mode;
        if (mode == "local" && LocalModels.Count == 0 && !DetectingLocal) _ = DetectLocal();
    }
    partial void OnSettingsAiModeChanged(string value) { OnPropertyChanged(nameof(AiLocal)); OnPropertyChanged(nameof(AiCloud)); }

    /// Look for local models now. Keeps the current pick if it's still there.
    [RelayCommand]
    async Task DetectLocal()
    {
        DetectingLocal = true;
        LocalNote = "Looking for AI models on this computer…";
        try
        {
            var found = await LocalAI.DetectAsync();
            var keep = SettingsLocalModel?.Id ?? Settings.LocalModelId;
            LocalModels.Clear();
            foreach (var m in found) LocalModels.Add(m);
            SettingsLocalModel = found.FirstOrDefault(m => m.Id == keep) ?? found.FirstOrDefault(m => m.Running) ?? found.FirstOrDefault();
            RefreshOffers();
            LocalNote = found.Count == 0
                ? "No models on this computer yet. Pick one under Recommended for this computer and press Download."
                : $"Found {found.Count} model{(found.Count == 1 ? "" : "s")}. A 3–8B instruct model (Qwen3, Llama 3.x, Gemma) works well. "
                  + "Local AI is free and private; it plans Booth's own steps, so it can't make the finer edits a cloud AI can.";
        }
        catch (Exception e) { LocalNote = e.Message; RefreshOffers(); }
        finally { DetectingLocal = false; }
    }

    // ---------- recommended models: this computer's specs, a drop-down to download, and a test ----------

    public ObservableCollection<ModelOffer> Offers { get; } = [];
    [ObservableProperty] ModelOffer? selectedOffer;
    [ObservableProperty] string machineText = "";
    [ObservableProperty] string? downloadText;
    [ObservableProperty] double downloadPercent;
    [ObservableProperty] bool downloadIndeterminate;
    [ObservableProperty] bool downloading;
    [ObservableProperty] bool testingLocal;
    CancellationTokenSource? downloadCts;

    public string OfferWhy => SelectedOffer is { } o ? $"{o.Model.Name}: {o.Model.Blurb}. {o.Why}".Trim() : "";
    public string DownloadButtonLabel => SelectedOffer is { Installed: true } ? "Use and test" : "Download and test";
    partial void OnSelectedOfferChanged(ModelOffer? value) { OnPropertyChanged(nameof(OfferWhy)); OnPropertyChanged(nameof(DownloadButtonLabel)); }

    void RefreshOffers()
    {
        var machine = Machine.Current(LocalCatalog.ModelsDir);
        MachineText = machine.Summary;
        var keep = SelectedOffer?.Model.Name;
        var offers = LocalCatalog.Offers(machine, LocalModels);
        Offers.Clear();
        foreach (var o in offers) Offers.Add(o);
        SelectedOffer = offers.FirstOrDefault(o => o.Model.Name == keep) ?? offers.FirstOrDefault(o => o.Recommended) ?? offers.FirstOrDefault();
    }

    /// Download the model picked in the drop-down (with Ollama when it's installed, else the GGUF file plus llama.cpp),
    /// then pick it for Ask Booth and try it.
    [RelayCommand] Task DownloadOffer() => DownloadPickedAsync();

    /// True when the model is on this computer and picked in the form.
    async Task<bool> DownloadPickedAsync()
    {
        if (SelectedOffer is not { } offer || Downloading) return false;
        if (!offer.Fits && !offer.Installed)
        {
            DownloadText = $"{offer.Why} Pick a smaller model, or download it anyway from Ollama or LM Studio if you want to try.";
            return false;
        }
        Downloading = true;
        downloadCts = new CancellationTokenSource();
        var ct = downloadCts.Token;
        var progress = new Progress<(string Text, double Fraction)>(p =>
        {
            DownloadText = p.Text;
            DownloadIndeterminate = p.Fraction < 0;
            DownloadPercent = Math.Max(0, p.Fraction) * 100;
        });
        try
        {
            if (!offer.Installed)
            {
                if (await LocalRuntime.StartOllamaAsync(t => DownloadText = t, ct))
                    await LocalCatalog.PullWithOllamaAsync(offer.Model, progress, ct);
                else
                {
                    await LocalCatalog.DownloadGgufAsync(offer.Model, progress, ct);
                    await LocalCatalog.EnsureLlamaServerAsync(progress, ct);
                }
            }
            await DetectLocal();
            var model = LocalModels.FirstOrDefault(m => m.ServeName.Equals(offer.Model.OllamaTag, StringComparison.OrdinalIgnoreCase))
                        ?? LocalModels.FirstOrDefault(m => m.Path is { } p && Path.GetFileName(p).Equals(offer.Model.GgufFile, StringComparison.OrdinalIgnoreCase));
            if (model is null) { DownloadText = $"{offer.Model.Name} downloaded, but Booth can't see it yet. Press Look again."; return false; }
            SettingsLocalModel = model;
            SettingsAiMode = "local";
            DownloadText = $"{offer.Model.Name} is ready.";
            await TestLocal();
            return true;
        }
        catch (OperationCanceledException) { DownloadText = "Download stopped. Press Download again to carry on where it left off."; }
        catch (Exception e) { DownloadText = e.Message; }
        finally
        {
            Downloading = false;
            DownloadIndeterminate = false;
            downloadCts = null;
            RefreshOffers();
        }
        return false;
    }

    [RelayCommand] void CancelDownload() => downloadCts?.Cancel();

    /// Try the picked local model with a sample ask, without touching any song.
    [RelayCommand]
    async Task TestLocal()
    {
        if (SettingsLocalModel is not { } m || TestingLocal) return;
        TestingLocal = true;
        LocalNote = $"Testing {m.Name}: \"{LocalPlanner.TestAsk}\" (the first run loads the model, so it can take a minute)…";
        try
        {
            var (endpoint, model) = await LocalRuntime.EnsureAsync(m, t => LocalNote = t + "…");
            var (ok, summary, took) = await LocalPlanner.TestAsync(endpoint, model);
            LocalNote = ok ? $"✓ {m.Name} works ({took.TotalSeconds:0.#} s). {summary}"
                           : $"✗ {m.Name} answered in {took.TotalSeconds:0.#} s but not in a way Booth can use. {summary} Try a bigger model.";
        }
        catch (Exception e) { LocalNote = e.Message; }
        finally { TestingLocal = false; }
    }

    /// The picked model as it is now: re-detects, because a server may have started or stopped since Settings.
    async Task<LocalModel> FindLocalModelAsync(CancellationToken ct)
    {
        if (Settings.LocalModelId is not { } id)
            throw new InvalidOperationException("Pick a model on this computer in Settings, or switch Ask Booth to Cloud.");
        var found = await LocalAI.DetectAsync(ct);
        return found.FirstOrDefault(m => m.Id == id)
               // Same Ollama model, now running or stopped: the id is the same; an LM Studio model can show up by file or by server.
               ?? found.FirstOrDefault(m => Settings.LocalModelLabel is { } l && l.StartsWith(m.Name + (m.Quant is null ? "" : " " + m.Quant) + " · "))
               ?? throw new InvalidOperationException($"Booth can't find {Settings.LocalModelLabel ?? "the local model"} any more. Pick another in Settings.");
    }

    /// The line under the Ask box that says where an ask goes.
    public string PrivacyLine => Settings.Local
        ? $"🔒 Private: Ask Booth runs only on this PC. Booth checks that every ask goes to this computer (127.0.0.1), never to a cloud AI. Cloud AI calls since Booth opened: {CloudGuard.Calls}."
        : $"☁ Cloud: Ask Booth sends your ask and the song's details (title, key, chords, levels, lyrics) to {Settings.Agent().Provider.Name}. Simple asks Booth does itself stay on this PC. Cloud AI calls since Booth opened: {CloudGuard.Calls}.";
    public bool PrivacyLocal => Settings.Local;

    string LocalModelName => Settings.LocalModelLabel is { } l ? l.Split(" · ")[0] : "a local model";

    async Task SendLocalAsk(Song s, string prompt)
    {
        Transcript.Add(new Bubble(prompt, true));
        Thinking = true;
        AgentResult? result = null;
        var took = TimeSpan.Zero;
        var name = LocalModelName;
        StopAll();
        await Run($"Booth is thinking on this computer ({name})", async ct =>
        {
            var m = await FindLocalModelAsync(ct);
            name = m.Name;
            var (endpoint, model) = await LocalRuntime.EnsureAsync(m, null, ct);
            var sw = Stopwatch.StartNew();
            result = await BoothAgent.AskLocalAsync(endpoint, model, Producer, s, prompt, (_, _) => { }, Settings.AskEffort == "high", ct);
            took = sw.Elapsed;
            if (result.Changes > 0) await Producer.CommitVersionAsync(s, prompt.Length > 40 ? prompt[..40].ToLowerInvariant() : prompt.ToLowerInvariant(), ct);
        });
        Thinking = false;
        OnPropertyChanged(nameof(PrivacyLine));
        if (result is not null)
        {
            Transcript.Add(new Bubble(result.Reply, false, $"🔒 Free · on this computer ({name}) · {took.TotalSeconds:0.#} s"));
            LastSummary = null;
        }
    }
}
