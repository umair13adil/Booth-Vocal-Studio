using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Booth.Core.Engine;
using Booth.Core.Model;
using Booth.Core.Music;

namespace Booth.Core.Ardour;

public sealed class McpException(string message) : Exception(message);

/// Minimal JSON-RPC client for an MCP HTTP endpoint (the Ardour fork's surface at http://127.0.0.1:4820/mcp).
/// Every Ardour tool returns its result as JSON text inside result.content[0].text.
public sealed class McpClient(Uri endpoint)
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(10) };
    int nextId;
    public Uri Endpoint { get; } = endpoint;

    async Task<JsonObject> Rpc(string method, JsonObject? @params, TimeSpan? timeout = null, CancellationToken ct = default)
    {
        var body = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = Interlocked.Increment(ref nextId), ["method"] = method };
        if (@params is not null) body["params"] = @params;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout ?? TimeSpan.FromMinutes(10));
        using var req = new HttpRequestMessage(HttpMethod.Post, Endpoint) { Content = JsonContent.Create(body) };
        req.Headers.Accept.ParseAdd("application/json");
        req.Headers.Accept.ParseAdd("text/event-stream");
        using var res = await Http.SendAsync(req, cts.Token);
        var text = await res.Content.ReadAsStringAsync(cts.Token);
        if (text.StartsWith("event:") || text.StartsWith("data:"))
            text = string.Join("", text.Split('\n').Where(l => l.StartsWith("data:")).Select(l => l[5..].Trim()));
        var obj = JsonNode.Parse(text) as JsonObject ?? throw new McpException("The engine sent an unreadable reply");
        if (obj["error"] is JsonObject err) throw new McpException(err["message"]?.GetValue<string>() ?? "engine error");
        return obj["result"] as JsonObject ?? [];
    }

    public async Task<bool> PingAsync(CancellationToken ct = default)
    {
        try
        {
            await Rpc("initialize", new JsonObject
            {
                ["protocolVersion"] = "2025-03-26",
                ["capabilities"] = new JsonObject(),
                ["clientInfo"] = new JsonObject { ["name"] = "booth-windows", ["version"] = BoothInfo.Version },
            }, TimeSpan.FromSeconds(2), ct);
            return true;
        }
        catch { return false; }
    }

    public async Task<JsonArray> ListToolsAsync(CancellationToken ct = default) =>
        (await Rpc("tools/list", null, ct: ct))["tools"] as JsonArray ?? [];

    /// Calls one tool and returns its decoded JSON payload (a string node when the result isn't JSON).
    public async Task<JsonNode?> CallAsync(string name, JsonObject? args = null, CancellationToken ct = default)
    {
        var r = await Rpc("tools/call", new JsonObject { ["name"] = name, ["arguments"] = args ?? [] }, ct: ct);
        var text = r["content"]?[0]?["text"]?.GetValue<string>() ?? "";
        if (r["isError"]?.GetValue<bool>() == true) throw new McpException($"{name}: {text}");
        try { return JsonNode.Parse(text); }
        catch (JsonException) { return JsonValue.Create(text); }
    }

    /// Raw text result for an agent transcript.
    public async Task<(string Text, bool IsError)> CallTextAsync(string name, JsonObject args, CancellationToken ct = default)
    {
        try
        {
            var r = await Rpc("tools/call", new JsonObject { ["name"] = name, ["arguments"] = args }, ct: ct);
            return (r["content"]?[0]?["text"]?.GetValue<string>() ?? "", r["isError"]?.GetValue<bool>() == true);
        }
        catch (Exception e) { return (e.Message, true); }
    }
}

/// Booth's Ardour engine on Windows: drives a running Ardour (umair13adil/ardour, built with the MCP
/// HTTP surface) that has a session open. Same tools the Mac app uses.
public sealed class ArdourEngine(McpClient mcp) : IStudioEngine
{
    public const string ReasonableSynth = "lv2:https://community.ardour.org/node/7596";

    public string Id => "ardour";
    public string DisplayName => "Ardour";
    public McpClient Mcp => mcp;

    public EngineFeatures Features { get; } = new(
        LiveTransport: true, LoadsPlugins: true, HeadlessRender: true,
        Notes: "Booth drives a running Ardour with a session open and the MCP surface on (port 4820).");

    public async Task<EngineCheck> CheckAsync(CancellationToken ct = default)
    {
        if (!await mcp.PingAsync(ct))
            return new EngineCheck(false, "Ardour is not answering", [$"Start the Ardour fork with a session open and the MCP surface on ({mcp.Endpoint})."]);
        var info = await mcp.CallAsync("session_get_info", ct: ct);
        return new EngineCheck(true, "Ardour ready", [$"Session: {info?["sessionName"]}"]);
    }

    static JsonObject Args(params (string, JsonNode?)[] kv)
    {
        var o = new JsonObject();
        foreach (var (k, v) in kv) o[k] = v;
        return o;
    }

    static JsonArray Events(IEnumerable<NoteEvent> notes) =>
        new(notes.Select(e => (JsonNode)new JsonObject
        {
            ["bar"] = e.Bar, ["b"] = Math.Round(e.Beat * 1000) / 1000, ["n"] = e.Note, ["v"] = e.Velocity,
            ["l"] = Math.Round(e.Length * 1000) / 1000,
        }).ToArray());

    async Task<string> AddTrack(LaneRole role, bool audio, IStepLog log, CancellationToken ct)
    {
        var args = Args(("type", audio ? "audio" : "midi"), ("name", role.TrackName()));
        if (audio) args["inputChannels"] = 2;
        var r = await mcp.CallAsync("tracks_add", args, ct);
        var id = r?["created"]?["routes"]?[0]?["id"]?.GetValue<string>()
                 ?? throw new McpException($"Ardour did not create the {role.Title()} track");
        log.Step("tracks_add", $"{role.TrackName()} ({(audio ? "audio" : "MIDI")})");
        return id;
    }

    async Task<bool> TrackExists(string id, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(id)) return false;
        try { await mcp.CallAsync("track_get_info", Args(("id", id)), ct); return true; }
        catch (McpException) { return false; }
    }

    async Task<string?> DrumsPluginId(CancellationToken ct)
    {
        var r = await mcp.CallAsync("plugin_list_available", Args(("search", "Booth Drums")), ct);
        return (r?["plugins"] as JsonArray)?.FirstOrDefault(p => p?["name"]?.GetValue<string>() == "Booth Drums")?["pluginId"]?.GetValue<string>();
    }

    public async Task<string> SyncAsync(Song song, SongMix mix, IStepLog log, CancellationToken ct = default)
    {
        var a = mix.Arrangement;
        await mcp.CallAsync("session_set_tempo", Args(("bpm", a.ExactBpm)), ct);
        foreach (var ml in mix.Lanes)
        {
            var lane = song.LaneFor(ml.Role);
            if (lane is null) { lane = new Lane { Role = ml.Role, Sound = ml.Sound }; song.Lanes.Add(lane); }
            if (!await TrackExists(lane.TrackId, ct))
            {
                lane.TrackId = await AddTrack(ml.Role, audio: false, log, ct);
                lane.RegionId = null;
                var plugin = ml.Role.IsDrum() ? await DrumsPluginId(ct) ?? ReasonableSynth : ml.Source ?? ReasonableSynth;
                await mcp.CallAsync("plugin_add_by_plugin_id", Args(("id", lane.TrackId), ("pluginId", plugin), ("position", 0)), ct);
                lane.PluginId = plugin;
                log.Step("plugin_add", $"{ml.Role.TrackName()} · {(plugin == ReasonableSynth ? "ACE Reasonable Synth" : "Booth Drums")}");
                if (ml.Role == LaneRole.Drums && plugin != ReasonableSynth) await SetKit(lane.TrackId, a.Kit, ct);
            }
            else if (!ml.Role.IsDrum() && ml.Source is { } src && src != lane.PluginId)
            {
                await mcp.CallAsync("plugin_remove", Args(("id", lane.TrackId), ("pluginIndex", 0)), ct);
                await mcp.CallAsync("plugin_add_by_plugin_id", Args(("id", lane.TrackId), ("pluginId", src), ("position", 0)), ct);
                lane.PluginId = src;
                log.Step("plugin_add", $"{ml.Role.TrackName()} · {ml.Sound}");
            }
            var drum = ml.Role.IsDrum();
            var midi = new JsonObject { ["is_drum_mode"] = drum, ["channel"] = drum ? 10 : 1, ["midi_events"] = Events(ml.Notes) };
            if (lane.RegionId is null)
            {
                var r = await mcp.CallAsync("midi_note_import_json_to_new_region_bbt", Args(
                    ("trackId", lane.TrackId), ("name", ml.Role.TrackName()), ("startBar", 1), ("startBeat", 1),
                    ("endBar", a.TotalBars + 1), ("endBeat", 1), ("midi", midi)), ct);
                lane.RegionId = r?["region"]?["regionId"]?.GetValue<string>();
            }
            else
            {
                var listing = await mcp.CallAsync("midi_note_list", Args(("regionId", lane.RegionId)), ct);
                var ids = (listing?["notes"] as JsonArray ?? []).Select(n => n?["noteId"]?.GetValue<int>()).OfType<int>().ToList();
                if (ids.Count > 0)
                    await mcp.CallAsync("midi_note_edit", Args(("regionId", lane.RegionId),
                        ("edits", new JsonArray(ids.Select(i => (JsonNode)new JsonObject { ["noteId"] = i, ["delete"] = true }).ToArray()))), ct);
                if (ml.Notes.Count > 0)
                    await mcp.CallAsync("midi_note_import_json_into_region", Args(("regionId", lane.RegionId), ("midi", midi)), ct);
            }
            log.Step("midi_note_import", $"{ml.Role.TrackName()} · {ml.Notes.Count} notes");
            await mcp.CallAsync("track_set_fader_db", Args(("id", lane.TrackId), ("db", ml.LevelDb)), ct);
            await mcp.CallAsync("track_set_mute", Args(("id", lane.TrackId), ("value", ml.Muted)), ct);
        }

        if (mix.VocalFile is { } vocal)
            await PlaceAudio(song, LaneRole.Vocal, vocal, mix.VocalOffsetSeconds, 0, mix.VocalMuted, log, ct);
        if (mix.BackingFile is { } backing)
            await PlaceAudio(song, LaneRole.Backing, backing, mix.VocalOffsetSeconds, mix.BackingLevelDb, mix.BackingMuted, log, ct);
        await mcp.CallAsync("session_save", ct: ct);
        log.Step("session_save", song.SessionName);
        return song.SessionName;
    }

    async Task PlaceAudio(Song song, LaneRole role, string file, double offset, double db, bool muted, IStepLog log, CancellationToken ct)
    {
        var lane = song.LaneFor(role);
        if (lane is null) { lane = new Lane { Role = role, Sound = role == LaneRole.Vocal ? "Mic take" : "Your backing track" }; song.Lanes.Add(lane); }
        if (!await TrackExists(lane.TrackId, ct)) { lane.TrackId = await AddTrack(role, audio: true, log, ct); lane.RegionId = null; }
        if (lane.RegionId is not null)
            try { await mcp.CallAsync("region_remove", Args(("regionId", lane.RegionId)), ct); } catch (McpException) { }
        var info = await mcp.CallAsync("session_get_info", ct: ct);
        var rate = info?["sampleRate"]?.GetValue<double>() ?? 48000;
        var r = await mcp.CallAsync("track_import_audio", Args(("id", lane.TrackId), ("path", file),
            ("positionSample", (long)(offset * rate))), ct);
        lane.RegionId = r?["regionId"]?.GetValue<string>();
        log.Step("track_import_audio", $"{role.TrackName()} · {Path.GetFileName(file)}");
        await mcp.CallAsync("track_set_fader_db", Args(("id", lane.TrackId), ("db", db)), ct);
        await mcp.CallAsync("track_set_mute", Args(("id", lane.TrackId), ("value", muted)), ct);
    }

    public async Task<IReadOnlyList<InstrumentChoice>> InstrumentsAsync(LaneRole role, CancellationToken ct = default)
    {
        var r = await mcp.CallAsync("plugin_list_available", Args(), ct);
        return (r?["plugins"] as JsonArray ?? [])
            .Where(p => p?["isInstrument"]?.GetValue<bool>() == true && p?["name"]?.GetValue<string>() != "ACE DTMF Phone")
            .Select(p => new InstrumentChoice(p!["pluginId"]!.GetValue<string>(), p["name"]!.GetValue<string>(),
                $"{p["creator"]?.GetValue<string>() ?? ""} · {p["typeLabel"]?.GetValue<string>() ?? ""}",
                InstrumentKinds.Of(p["name"]!.GetValue<string>())))
            .ToList();
    }

    async Task SetKit(string trackId, DrumKit kit, CancellationToken ct)
    {
        var d = await mcp.CallAsync("plugin_get_description", Args(("id", trackId), ("pluginIndex", 0)), ct);
        var control = (d?["parameters"] as JsonArray)?.FirstOrDefault(p => p?["label"]?.GetValue<string>() == "Kit")?["controlId"]?.GetValue<int>();
        if (control is int c)
            await mcp.CallAsync("plugin_set_parameter_by_control_value",
                Args(("id", trackId), ("pluginIndex", 0), ("controlId", c), ("value", (int)(kit > DrumKit.Brushed ? DrumKit.Tight : kit))), ct);
    }

    public async Task<string> RenderAsync(Song song, string outputWav, IStepLog log, CancellationToken ct = default)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(outputWav))!;
        Directory.CreateDirectory(folder);
        var name = Path.GetFileNameWithoutExtension(outputWav);
        var r = await mcp.CallAsync("session_export", Args(("format", "wav"), ("sampleFormat", "int24"), ("folder", folder),
            ("name", name), ("startBar", 1), ("endBar", song.Arrangement.TotalBars + 1), ("normalize", true), ("normalizeTargetDb", -1)), ct);
        var path = r?["path"]?.GetValue<string>() ?? r?["file"]?.GetValue<string>() ?? outputWav;
        if (!string.Equals(Path.GetFullPath(path), Path.GetFullPath(outputWav), StringComparison.OrdinalIgnoreCase) && File.Exists(path))
            File.Copy(path, outputWav, overwrite: true);
        log.Step("session_export", Path.GetFileName(outputWav));
        return outputWav;
    }

    public async Task OpenInDawAsync(Song song, CancellationToken ct = default) =>
        await mcp.CallAsync("session_save", ct: ct);
}

public static class BoothInfo
{
    public const string Version = "0.1.0";
}
