using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Booth.Core.Agent;

public enum ProviderKind { Anthropic, OpenAiCompatible }

/// An AI provider Ask Booth can use. Anything that speaks OpenAI's Chat Completions API with tool calling works
/// (OpenAI, Google Gemini's OpenAI-compatible endpoint, OpenRouter, Groq, Mistral, DeepSeek, xAI).
/// Models on this computer (Ollama, LM Studio, llama.cpp) go through LocalAI and LocalPlanner instead.
public sealed record LlmProvider(
    string Id, string Name, ProviderKind Kind, string BaseUrl, string DefaultModel, string EnvVar, string KeyHelp, bool NeedsKey = true)
{
    public static readonly LlmProvider[] All =
    [
        new("anthropic", "Claude (Anthropic)", ProviderKind.Anthropic, "https://api.anthropic.com", BoothAgent.Model,
            "ANTHROPIC_API_KEY", "console.anthropic.com → API keys"),
        new("openai", "OpenAI", ProviderKind.OpenAiCompatible, "https://api.openai.com/v1", "gpt-6.3-astra",
            "OPENAI_API_KEY", "platform.openai.com → API keys"),
        new("gemini", "Google Gemini", ProviderKind.OpenAiCompatible, "https://generativelanguage.googleapis.com/v1beta/openai", "gemini-3.8-flash",
            "GEMINI_API_KEY", "aistudio.google.com → Get API key"),
        new("openrouter", "OpenRouter (many models)", ProviderKind.OpenAiCompatible, "https://openrouter.ai/api/v1", "openrouter/auto",
            "OPENROUTER_API_KEY", "openrouter.ai → Keys"),
        new("groq", "Groq", ProviderKind.OpenAiCompatible, "https://api.groq.com/openai/v1", "", "GROQ_API_KEY", "console.groq.com → API keys"),
        new("mistral", "Mistral", ProviderKind.OpenAiCompatible, "https://api.mistral.ai/v1", "", "MISTRAL_API_KEY", "console.mistral.ai → API keys"),
        new("deepseek", "DeepSeek", ProviderKind.OpenAiCompatible, "https://api.deepseek.com/v1", "", "DEEPSEEK_API_KEY", "platform.deepseek.com → API keys"),
        new("xai", "xAI Grok", ProviderKind.OpenAiCompatible, "https://api.x.ai/v1", "", "XAI_API_KEY", "console.x.ai → API keys"),
        new("custom", "Other (OpenAI-compatible)", ProviderKind.OpenAiCompatible, "", "", "", "Any server with an OpenAI-compatible /chat/completions endpoint and tool calling."),
    ];

    public static LlmProvider Find(string? id) => All.FirstOrDefault(p => p.Id == id) ?? All[0];
    public override string ToString() => Name;
}

/// What Ask Booth runs with: the provider, its key, the model, and (for "Other") the base URL.
public sealed record AgentSettings(LlmProvider Provider, string? ApiKey, string Model, string? BaseUrl = null)
{
    public string Endpoint => (string.IsNullOrWhiteSpace(BaseUrl) ? Provider.BaseUrl : BaseUrl!).TrimEnd('/');
    public bool Ready => (!Provider.NeedsKey || !string.IsNullOrWhiteSpace(ApiKey)) && !string.IsNullOrWhiteSpace(Endpoint)
                         && (Provider.Kind == ProviderKind.Anthropic || !string.IsNullOrWhiteSpace(Model));
}

/// Ask Booth over OpenAI's Chat Completions API: a manual tool-calling loop.
public static class OpenAiCompatible
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(5) };

    public static JsonObject Request(string model, JsonArray messages, IEnumerable<AgentTool> tools) => new()
    {
        ["model"] = model,
        ["messages"] = messages,
        ["tools"] = new JsonArray(tools.Select(t => (JsonNode)new JsonObject
        {
            ["type"] = "function",
            ["function"] = new JsonObject
            {
                ["name"] = t.Name,
                ["description"] = t.Description,
                ["parameters"] = JsonNode.Parse(t.Schema.GetRawText()),
            },
        }).ToArray()),
        ["tool_choice"] = "auto",
    };

    static HttpRequestMessage Post(AgentSettings s, string path, JsonNode body)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, s.Endpoint + path)
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        if (!string.IsNullOrWhiteSpace(s.ApiKey)) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", s.ApiKey);
        if (s.Provider.Id == "openrouter") { req.Headers.Add("X-Title", "Booth"); }
        return req;
    }

    public static async Task<(string Reply, TokenUse Usage, int Calls)> AskAsync(AgentSettings s, string system, string prompt, List<AgentTool> tools,
                                                                             int maxCalls, CancellationToken ct)
    {
        var use = TokenUse.Zero;
        var made = 0;
        var messages = new JsonArray
        {
            new JsonObject { ["role"] = "system", ["content"] = system },
            new JsonObject { ["role"] = "user", ["content"] = prompt },
        };
        var byName = tools.ToDictionary(t => t.Name);
        for (var turn = 0; turn < maxCalls; turn++)
        {
            CloudGuard.Count(s.Endpoint);
            using var res = await Http.SendAsync(Post(s, "/chat/completions", Request(s.Model, messages, tools)), ct);
            var body = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode) throw new InvalidOperationException($"{s.Provider.Name}: {Error(body, (int)res.StatusCode)}");
            var json = JsonNode.Parse(body)!;
            made++;
            use += Usage(json["usage"]);
            var msg = json["choices"]?[0]?["message"] as JsonObject
                      ?? throw new InvalidOperationException($"{s.Provider.Name} sent no reply.");
            var calls = msg["tool_calls"] as JsonArray;
            if (calls is null || calls.Count == 0)
            {
                var text = Text(msg["content"]).Trim();
                return (text.Length == 0 ? "Done." : text, use, made);
            }
            // Keep the assistant turn as sent (some providers need their own fields back), then answer each call.
            messages.Add(msg.DeepClone());
            foreach (var call in calls)
            {
                var id = call?["id"]?.GetValue<string>() ?? "";
                var name = call?["function"]?["name"]?.GetValue<string>() ?? "";
                var args = call?["function"]?["arguments"]?.GetValue<string>() ?? "{}";
                string result;
                try
                {
                    if (!byName.TryGetValue(name, out var tool)) throw new ArgumentException($"unknown tool {name}");
                    var input = ParseArgs(args);
                    result = tool.Run(input);
                }
                catch (Exception e) { result = "Error: " + e.Message; }
                messages.Add(new JsonObject { ["role"] = "tool", ["tool_call_id"] = id, ["content"] = result });
            }
        }
        return ("I made the changes I could.", use, made);
    }

    /// A request for one JSON answer. `format` is "json_schema", "json_object" or "text", for servers that know fewer of them.
    public static JsonObject JsonRequest(string model, string system, string prompt, JsonObject schema, string format)
    {
        var req = new JsonObject
        {
            ["model"] = model,
            ["messages"] = new JsonArray(
                // Without a schema to hold the model to, the shape goes into the text.
                new JsonObject { ["role"] = "system", ["content"] = format == "json_schema" ? system : $"{system}\nThe JSON must match this schema: {schema.ToJsonString()}" },
                new JsonObject { ["role"] = "user", ["content"] = prompt }),
        };
        if (format == "json_schema")
            req["response_format"] = new JsonObject
            {
                ["type"] = "json_schema",
                ["json_schema"] = new JsonObject { ["name"] = "booth_answer", ["strict"] = true, ["schema"] = schema.DeepClone() },
            };
        else if (format == "json_object") req["response_format"] = new JsonObject { ["type"] = "json_object" };
        return req;
    }

    public static Task<(string Json, TokenUse Usage)> JsonAsync(AgentSettings s, string system, string prompt, JsonObject schema, CancellationToken ct) =>
        JsonAsync(Http, s.Provider.Name, format =>
        {
            CloudGuard.Count(s.Endpoint);
            return Post(s, "/chat/completions", JsonRequest(s.Model, system, prompt, schema, format));
        }, ct);

    /// Sends a JSON request, stepping down to a simpler answer format when the server doesn't take the first one.
    internal static async Task<(string Json, TokenUse Usage)> JsonAsync(HttpClient http, string name, Func<string, HttpRequestMessage> request, CancellationToken ct)
    {
        foreach (var format in new[] { "json_schema", "json_object", "text" })
        {
            using var res = await http.SendAsync(request(format), ct);
            var body = await res.Content.ReadAsStringAsync(ct);
            if ((int)res.StatusCode is 400 or 422 && format != "text") continue;
            if (!res.IsSuccessStatusCode) throw new InvalidOperationException($"{name}: {Error(body, (int)res.StatusCode)}");
            var json = JsonNode.Parse(body);
            return (Text(json?["choices"]?[0]?["message"]?["content"]), Usage(json?["usage"]));
        }
        throw new InvalidOperationException($"{name} didn't accept Booth's request.");
    }

    /// OpenAI-style usage: prompt_tokens (with cached ones inside), completion_tokens.
    public static TokenUse Usage(JsonNode? u)
    {
        if (u is null) return TokenUse.Zero;
        long N(JsonNode? n) => n is JsonValue v && v.TryGetValue<long>(out var x) ? x : 0;
        var prompt = N(u["prompt_tokens"]);
        var cached = N(u["prompt_tokens_details"]?["cached_tokens"]);
        return new TokenUse(Math.Max(0, prompt - cached), N(u["completion_tokens"]), cached);
    }

    public static IReadOnlyDictionary<string, JsonElement> ParseArgs(string args)
    {
        if (string.IsNullOrWhiteSpace(args)) return new Dictionary<string, JsonElement>();
        using var doc = JsonDocument.Parse(args);
        if (doc.RootElement.ValueKind != JsonValueKind.Object) throw new ArgumentException("tool input must be a JSON object");
        return doc.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone());
    }

    /// Message content as text: a string, or an array of text parts.
    public static string Text(JsonNode? content) => content switch
    {
        JsonValue v when v.TryGetValue<string>(out var str) => str,
        JsonArray parts => string.Join("", parts.Select(p => p?["text"]?.GetValue<string>() ?? "")),
        _ => "",
    };

    static string Error(string body, int status)
    {
        try
        {
            var e = JsonNode.Parse(body);
            var m = e?["error"]?["message"]?.GetValue<string>() ?? e?[0]?["error"]?["message"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(m)) return m;
        }
        catch (JsonException) { }
        return $"HTTP {status}";
    }

    /// The models the provider offers (GET /models), for the Settings model list.
    public static async Task<List<string>> ModelsAsync(AgentSettings s, CancellationToken ct = default)
    {
        CloudGuard.Count(s.Provider.Kind == ProviderKind.Anthropic ? "https://api.anthropic.com" : s.Endpoint);
        if (s.Provider.Kind == ProviderKind.Anthropic)
        {
            var req = new HttpRequestMessage(HttpMethod.Get, "https://api.anthropic.com/v1/models?limit=100");
            req.Headers.Add("x-api-key", s.ApiKey);
            req.Headers.Add("anthropic-version", "2023-06-01");
            using var r = await Http.SendAsync(req, ct);
            var b = await r.Content.ReadAsStringAsync(ct);
            if (!r.IsSuccessStatusCode) throw new InvalidOperationException($"{s.Provider.Name}: {Error(b, (int)r.StatusCode)}");
            return (JsonNode.Parse(b)?["data"] as JsonArray ?? []).Select(m => m?["id"]?.GetValue<string>()).OfType<string>().ToList();
        }
        var get = new HttpRequestMessage(HttpMethod.Get, s.Endpoint + "/models");
        if (!string.IsNullOrWhiteSpace(s.ApiKey)) get.Headers.Authorization = new AuthenticationHeaderValue("Bearer", s.ApiKey);
        using var res = await Http.SendAsync(get, ct);
        var body = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode) throw new InvalidOperationException($"{s.Provider.Name}: {Error(body, (int)res.StatusCode)}");
        return (JsonNode.Parse(body)?["data"] as JsonArray ?? [])
            .Select(m => m?["id"]?.GetValue<string>())
            .OfType<string>()
            .Select(id => id.StartsWith("models/") ? id["models/".Length..] : id)
            .OrderBy(id => id, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
