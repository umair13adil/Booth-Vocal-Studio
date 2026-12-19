using System.Text.Json;
using Anthropic;
using Anthropic.Helpers.Beta;
using Anthropic.Models.Beta.Messages;
using Booth.Core.Model;
using Booth.Core.Music;

namespace Booth.Core.Agent;

/// "Ask Booth": Claude as the producer, working through Booth's own song tools. The tools change Booth's
/// model of the song; after the agent is done Booth commits one version, which syncs the engine
/// (rewrites the FL Studio project, or updates Ardour) and renders a preview.
public sealed class BoothAgent
{
    public const string Model = "claude-opus-5-5";

    public static string? ApiKey(string? saved) =>
        !string.IsNullOrWhiteSpace(saved) ? saved : Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY");

    static InputSchema Schema(object props, params string[] required) => new()
    {
        Properties = JsonSerializer.SerializeToElement(props).EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone()),
        Required = required,
    };

    static double Num(IReadOnlyDictionary<string, JsonElement> input, string key, double fallback) =>
        input.TryGetValue(key, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : fallback;

    static string? Str(IReadOnlyDictionary<string, JsonElement> input, string key) =>
        input.TryGetValue(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    static BetaRunnableTool Tool(string name, string description, InputSchema schema,
                                 Func<IReadOnlyDictionary<string, JsonElement>, string> run, Action<string, string> onStep) => new()
    {
        Name = name,
        Definition = new BetaTool { Name = name, Description = description, InputSchema = schema },
        Run = (use, _) =>
        {
            var input = use.Input;
            onStep(name, string.Join(" · ", input.Take(4).Select(kv => $"{kv.Key}: {kv.Value}")));
            try { return Task.FromResult<BetaToolResultBlockParamContent>(run(input)); }
            catch (Exception e) { throw new BetaToolError(e.Message); }
        },
    };

    public static List<BetaRunnableTool> Tools(Producer producer, Song song, Action<string, string> onStep) =>
    [
        Tool("booth_song_state",
            "Read the song as Booth sees it: key, tempo, sections with bar numbers, chords per section, lanes with levels and mutes, drums and the vocal sound. Call this first.",
            Schema(new { }), _ => StateJson(song), onStep),
        Tool("booth_change",
            "Apply one of Booth's arrangement changes. upbeat = busier drums and bass; warmer = darker, roomier vocal; stripped = toggle stripped-back verses; new_chords = next chord progression; lift = toggle the chorus lift progression; strings = toggle a string pad on choruses; radio = radio vocal sound.",
            Schema(new { change = new { type = "string", @enum = new[] { "upbeat", "warmer", "stripped", "new_chords", "lift", "strings", "radio" } } }, "change"),
            input =>
            {
                var c = Str(input, "change") switch
                {
                    "upbeat" => OneTap.Upbeat, "warmer" => OneTap.Warmer, "stripped" => OneTap.Stripped,
                    "new_chords" => OneTap.NewChords, "lift" => OneTap.Lift, "strings" => OneTap.Strings, "radio" => OneTap.Radio,
                    var other => throw new ArgumentException($"unknown change {other}"),
                };
                return producer.ApplyOneTap(song, c);
            }, onStep),
        Tool("booth_set_level",
            "Set one lane's level in dB (-40 to +6). Lanes: vocal, keys, bass, drums, pad.",
            Schema(new { lane = new { type = "string", @enum = new[] { "vocal", "keys", "bass", "drums", "pad" } }, db = new { type = "number" } }, "lane", "db"),
            input =>
            {
                var role = LaneRoleInfo.Parse(Str(input, "lane") ?? "") ?? throw new ArgumentException("unknown lane");
                var db = Math.Clamp(Num(input, "db", 0), -40, 6);
                producer.SetLevel(song, role, db);
                return $"{role.Title()} at {db} dB";
            }, onStep),
        Tool("booth_set_vocal_sound",
            "Shape the vocal with four 0..1 macros: tone (dark..bright, EQ), smooth (dynamic..even, compressor), echo (off..dreamy, delay), space (dry..cathedral, reverb).",
            Schema(new { tone = new { type = "number" }, smooth = new { type = "number" }, echo = new { type = "number" }, space = new { type = "number" } },
                "tone", "smooth", "echo", "space"),
            input =>
            {
                var v = song.Vocal;
                producer.SetVocal(song, new VocalSound("Custom", Math.Clamp(Num(input, "tone", v.Tone), 0, 1), Math.Clamp(Num(input, "smooth", v.Smooth), 0, 1),
                    Math.Clamp(Num(input, "echo", v.Echo), 0, 1), Math.Clamp(Num(input, "space", v.Space), 0, 1)));
                return "vocal sound set";
            }, onStep),
        Tool("booth_set_drums",
            "Choose the drum kit and how the drummer plays. kit: dusty, 808, tight, brushed. style: lazy, straight, busy, halftime, afro. swing, feel (robot..human) and fills are 0..1.",
            Schema(new
            {
                kit = new { type = "string", @enum = new[] { "dusty", "808", "tight", "brushed" } },
                style = new { type = "string", @enum = new[] { "lazy", "straight", "busy", "halftime", "afro" } },
                swing = new { type = "number" }, feel = new { type = "number" }, fills = new { type = "number" },
            }, "kit", "style"),
            input =>
            {
                var a = song.Arrangement;
                var kit = Str(input, "kit") switch
                {
                    "dusty" => DrumKit.Dusty, "808" => DrumKit.EightOhEight, "tight" => DrumKit.Tight, "brushed" => DrumKit.Brushed, _ => a.Kit,
                };
                var style = Enum.TryParse<DrumStyle>(Str(input, "style"), true, out var s) ? s : a.DrumStyle;
                producer.SetDrums(song, kit, style, Num(input, "swing", a.Swing), Num(input, "feel", a.Feel), Num(input, "fills", a.Fills));
                return $"drums: {kit.Name()}, {style.Title()}";
            }, onStep),
    ];

    public static string StateJson(Song s)
    {
        var a = s.Arrangement;
        return JsonSerializer.Serialize(new
        {
            title = s.Title, vibe = s.Vibe, key = a.Key.LongName, bpm = a.Bpm, genre = a.Genre.Title(), totalBars = a.TotalBars,
            sections = a.Sections.Select(sec => new
            {
                name = sec.Name, startBar = sec.StartBar, bars = sec.Bars, kind = sec.Kind.ToString().ToLowerInvariant(),
                chords = a.ChordsFor(sec).Select(c => c.NameIn(a.Key)),
            }),
            lanes = s.Lanes.Select(l => new { lane = l.Role.ToString().ToLowerInvariant(), sound = l.Sound, levelDb = l.LevelDb, muted = l.Muted }),
            drums = new { kit = a.Kit.Name(), style = a.DrumStyle.Title(), swing = a.Swing, feel = a.Feel, fills = a.Fills },
            vocal = new { name = s.Vocal.Name, tone = s.Vocal.Tone, smooth = s.Vocal.Smooth, echo = s.Vocal.Echo, space = s.Vocal.Space },
            strings = a.Strings, chorusLift = a.ChorusLift, strippedVerses = a.Stripped, lyrics = s.Lyrics,
        }, new JsonSerializerOptions { WriteIndented = true });
    }

    static string SystemPrompt(string engine) => $"""
        You are Booth, the whole studio team inside a simple Windows app for singers who are not producers: audio specialist, mix engineer, music producer, music composer and master engineer. Think in the role the request needs, but always speak as one friendly Booth.
        Underneath, the song is a real {engine} project that Booth rebuilds from its own song model after you finish.

        How to work:
        - Call booth_song_state first. It tells you the key, tempo, sections (with bar numbers), chords, lanes and levels.
        - Use the booth_* tools; they are the only way to change the song. Make the smallest set of changes that does what was asked.
        - Keep the singer's voice the star.
        - If they ask for something these tools can't do, say so plainly and suggest the closest thing you can do.

        When you are done, reply in one or two short sentences, the way a friendly session musician would: warm, musical, never technical unless asked. Say "I made the drums lighter", not "Applied -4 dB gain to bus 3". Do not list tool calls; Booth shows them separately.
        """;

    /// Runs the agent loop and returns Booth's reply. Tool calls change `song` in memory only.
    public static async Task<(string Reply, int Changes)> AskAsync(string apiKey, Producer producer, Song song, string prompt,
                                                                   Action<string, string> onStep, CancellationToken ct = default)
    {
        AnthropicClient client = new() { ApiKey = apiKey };
        var changes = 0;
        void Step(string tool, string detail)
        {
            if (tool != "booth_song_state") changes++;
            onStep(tool, detail);
        }
        var runner = client.Beta.Messages.ToolRunner(new MessageCreateParams
        {
            Model = Model,
            MaxTokens = 16000,
            Thinking = new BetaThinkingConfigAdaptive(),
            OutputConfig = new BetaOutputConfig { Effort = Effort.Medium },
            Betas = ["server-side-fallback-2026-07-01"],
            Fallbacks = new Default(),
            System = SystemPrompt(producer.Engine.DisplayName),
            Messages = [new BetaUserMessageParam { Content = prompt }],
        }, Tools(producer, song, Step), maxIterations: 30);

        BetaMessage final = await runner.RunUntilDoneAsync(ct);
        if (final.StopReason?.Raw() == "refusal") return ("Booth can't help with that one.", changes);
        var text = string.Join("\n", final.Content.Select(b => b.TryPickText(out var t) ? t.Text : null).OfType<string>()).Trim();
        return (text.Length == 0 ? "Done." : text, changes);
    }
}
