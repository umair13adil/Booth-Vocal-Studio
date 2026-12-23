using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Booth.Core.Agent;
using Booth.Core.Audio;
using Booth.Core.Model;
using Booth.Core.Music;

namespace Booth.App;

/// Booth's settings, in %APPDATA%\Booth\settings.json (AppFolder says where the Store version keeps them). API keys are encrypted with Windows DPAPI (per user).
public sealed class Settings
{
    public string Engine { get; set; } = "flstudio";
    /// "quick" (Quick Vocal, no music program needed) or "studio". Null until the singer picks one: Booth works as the studio.
    public string? AppMode { get; set; }
    /// Quick Vocal: how far the singer last moved a take against the beat, in milliseconds.
    public double QuickNudgeMs { get; set; }
    public string? FlExe { get; set; }
    public string? ExtraTemplates { get; set; }
    public int ArdourPort { get; set; } = 4820;
    public string LibraryRoot { get; set; } = Library.DefaultRoot;
    public bool RenderPreviews { get; set; } = true;
    /// Play the song in FL Studio itself when it is open there. Does nothing until both MIDI ports exist (see README).
    public bool FlLivePlay { get; set; } = true;
    public string FlMidiPort { get; set; } = "Booth";
    public string FlMidiReplyPort { get; set; } = "Booth Reply";

    /// Ask Booth runs on "cloud" (a provider below) or "local" (a model on this PC, found by LocalAI).
    public string AiMode { get; set; } = "cloud";
    /// The local model picked in Settings (LocalModel.Id) and how it was shown, to explain if it goes missing.
    public string? LocalModelId { get; set; }
    public string? LocalModelLabel { get; set; }

    /// The microphone picked in the setup assistant, by its Windows name. Null, or one that's unplugged, means the first one.
    public string? Mic { get; set; }

    /// The setup assistant: true once finished or skipped, false while it's under way, null in files from before it existed.
    public bool? SetupDone { get; set; }
    public string? SetupStep { get; set; }
    /// There was no settings file: Booth is new on this computer.
    [JsonIgnore] public bool IsNew { get; private set; }

    /// Ask Booth: which AI provider, model and (for "Other") endpoint.
    public string Provider { get; set; } = "anthropic";
    public Dictionary<string, string> Models { get; set; } = [];
    public string? BaseUrl { get; set; }
    /// provider id → DPAPI-protected key (base64).
    public Dictionary<string, string> KeysProtected { get; set; } = [];
    /// Player volume, 0..100.
    public double Volume { get; set; } = 100;
    /// The singer's comfortable range, from the range check in "Fit to my voice". Null until they've done it.
    public VoiceRange? VoiceRange { get; set; }

    /// Ask Booth's token budget: tokens per calendar month (0 = no limit), the size of an ask that needs a yes first,
    /// and whether Booth refuses to send once the month's budget is used.
    public long MonthlyTokens { get; set; } = 300_000;
    public long ConfirmAboveTokens { get; set; } = 40_000;
    public bool StopAtBudget { get; set; } = true;
    /// How hard the AI thinks: "low" (cheapest), "medium" or "high".
    public string AskEffort { get; set; } = "medium";

    /// The language "Help me write" last wrote in.
    public LyricLanguage LyricLanguage { get; set; }

    /// Text size on the booth screen, 1 = normal.
    public double BoothTextSize { get; set; } = 1;

    /// Older settings files kept one Anthropic key here.
    public string? ApiKeyProtected { get; set; }

    public static string Folder => Booth.Core.AppFolder.Current;
    static string File_ => Path.Combine(Folder, "settings.json");
    public static string KitFile => Path.Combine(Folder, "fl-kit.json");

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static Settings Load()
    {
        Booth.Core.AppFolder.TakeOver();
        try
        {
            if (File.Exists(File_))
            {
                var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(File_), Json) ?? new();
                if (s.ApiKeyProtected is { } old && !s.KeysProtected.ContainsKey("anthropic")) s.KeysProtected["anthropic"] = old;
                s.ApiKeyProtected = null;
                // Older versions listed Ollama as a cloud provider; it's a local model now.
                if (s.Provider == "ollama") { s.Provider = "anthropic"; s.AiMode = "local"; }
                return s;
            }
            return new() { IsNew = true };
        }
        catch (JsonException) { }
        return new();
    }

    public void Save()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(File_, JsonSerializer.Serialize(this, Json));
    }

    public string? KeyFor(LlmProvider p)
    {
        if (KeysProtected.TryGetValue(p.Id, out var prot) && OperatingSystem.IsWindows())
        {
            try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(prot), null, DataProtectionScope.CurrentUser)); }
            catch { /* another user's or a damaged key */ }
        }
        return string.IsNullOrEmpty(p.EnvVar) ? null : Environment.GetEnvironmentVariable(p.EnvVar) is { Length: > 0 } env ? env : null;
    }

    public bool HasSavedKey(LlmProvider p) => KeysProtected.ContainsKey(p.Id);

    public void SetKey(LlmProvider p, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) { KeysProtected.Remove(p.Id); return; }
        if (!OperatingSystem.IsWindows()) return;   // never store a key in plain text
        KeysProtected[p.Id] = Convert.ToBase64String(
            ProtectedData.Protect(Encoding.UTF8.GetBytes(value.Trim()), null, DataProtectionScope.CurrentUser));
    }

    public string ModelFor(LlmProvider p) => Models.TryGetValue(p.Id, out var m) && m.Length > 0 ? m : p.DefaultModel;

    public bool Local => AiMode == "local";

    public AgentSettings Agent()
    {
        var p = LlmProvider.Find(Provider);
        return new AgentSettings(p, KeyFor(p), ModelFor(p), p.Id == "custom" ? BaseUrl : null);
    }
}
