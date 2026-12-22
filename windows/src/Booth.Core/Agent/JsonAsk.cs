using System.Text.Json;
using System.Text.Json.Nodes;
using Anthropic;
using Anthropic.Models.Beta.Messages;

namespace Booth.Core.Agent;

/// One question, one JSON answer, with no song tools: for writing (lyrics), where Ask Booth's tool loop isn't needed.
public static class JsonAsk
{
    static readonly HttpClient LocalHttp = new() { Timeout = TimeSpan.FromMinutes(4) };

    /// With the cloud provider picked in Settings.
    public static JsonCall Cloud(AgentSettings s, string effort) => (system, prompt, schema, ct) =>
        s.Provider.Kind == ProviderKind.Anthropic ? Claude(s, effort, system, prompt, schema, ct) : OpenAiCompatible.JsonAsync(s, system, prompt, schema, ct);

    /// With a model on this computer. Refuses any other address.
    public static JsonCall Local(string endpoint, string model, bool think, int room = 1500, double temperature = 0.8) => async (system, prompt, schema, ct) =>
    {
        CloudGuard.RequireThisComputer(endpoint);
        var (text, use) = await OpenAiCompatible.JsonAsync(LocalHttp, "The local AI", format =>
        {
            var body = OpenAiCompatible.JsonRequest(model, system, prompt, schema, format);
            body["temperature"] = temperature;   // writing wants more variety than planning
            body["max_tokens"] = think ? room + 3500 : room;
            body["stream"] = false;
            body["chat_template_kwargs"] = new JsonObject { ["enable_thinking"] = think };
            return new HttpRequestMessage(HttpMethod.Post, endpoint.TrimEnd('/') + "/chat/completions")
            {
                Content = new StringContent(body.ToJsonString(), System.Text.Encoding.UTF8, "application/json"),
            };
        }, ct);
        return (text, use);
    };

    static async Task<(string, TokenUse)> Claude(AgentSettings s, string effort, string system, string prompt, JsonObject schema, CancellationToken ct)
    {
        CloudGuard.Count("https://api.anthropic.com");
        AnthropicClient client = new() { ApiKey = s.ApiKey };
        var message = await client.Beta.Messages.Create(new MessageCreateParams
        {
            Model = string.IsNullOrWhiteSpace(s.Model) ? BoothAgent.Model : s.Model,
            MaxTokens = 16000,
            Thinking = new BetaThinkingConfigAdaptive(),
            OutputConfig = new BetaOutputConfig
            {
                Effort = effort switch { "low" => Effort.Low, "high" => Effort.High, _ => Effort.Medium },
                Format = new BetaJsonOutputFormat
                {
                    Schema = schema.ToDictionary(p => p.Key, p => JsonSerializer.SerializeToElement(p.Value)),
                },
            },
            Betas = ["server-side-fallback-2026-07-01"],
            Fallbacks = new Default(),
            System = system,
            Messages = [new BetaUserMessageParam { Content = prompt }],
        }, ct);
        var u = message.Usage;
        var use = new TokenUse(u.InputTokens, u.OutputTokens, u.CacheReadInputTokens ?? 0, u.CacheCreationInputTokens ?? 0);
        var stop = message.StopReason?.Raw();
        if (stop == "refusal") throw new LyricException("Claude can't write that one. Try describing it another way.", use, 1);
        // Anything but a finished answer may hold half the JSON.
        var text = stop == "end_turn" ? message.Content.Select(b => b.TryPickText(out var t) ? t.Text : null).OfType<string>().LastOrDefault() : null;
        return (text ?? "", use);
    }
}
