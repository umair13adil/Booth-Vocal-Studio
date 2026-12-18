import Foundation
import Security

/// "Ask Booth": Claude as the producer. It gets Booth's own high-level tools plus Ardour's MCP tools,
/// and runs a manual tool-use loop on the Messages API.
@MainActor
final class BoothAgent: ObservableObject {
    @Published var thinking = false
    @Published var transcript: [(role: String, text: String)] = []

    static let model = "claude-opus-5-5"
    private let endpoint = URL(string: "https://api.anthropic.com/v1/messages")!

    /// Ardour tools the agent should not touch: Booth owns recording, versions and the session file.
    private static let hiddenArdourTools: Set<String> = [
        "hello_world", "session_rename", "session_undo", "session_redo", "session_quick_snapshot",
        "session_store_mixer_scene", "session_recall_mixer_scene", "transport_set_record_enable",
        "track_set_rec_enable", "track_set_rec_safe", "session_save",
    ]

    // MARK: - API key (Keychain, falling back to ANTHROPIC_API_KEY)

    static var apiKey: String? {
        if let k = Keychain.read(), !k.isEmpty { return k }
        if let k = ProcessInfo.processInfo.environment["ANTHROPIC_API_KEY"], !k.isEmpty { return k }
        return nil
    }

    // MARK: - Tools

    private func boothTools() -> [[String: Any]] {
        func obj(_ props: [String: Any], _ required: [String] = []) -> [String: Any] {
            ["type": "object", "properties": props, "required": required, "additionalProperties": false]
        }
        return [
            ["name": "booth_song_state",
             "description": "Read the song as Booth sees it: key, tempo, sections with bar numbers, chords per section, lanes with Ardour track ids, MIDI region ids, levels and the vocal sound. Call this first.",
             "input_schema": obj([:])],
            ["name": "booth_change",
             "description": "Apply one of Booth's arrangement changes. upbeat = busier drums and bass; warmer = darker, roomier vocal; stripped = toggle stripped-back verses; new_chords = next chord progression; lift = toggle the chorus lift progression; strings = toggle a string pad on choruses; radio = radio vocal sound.",
             "input_schema": obj(["change": ["type": "string", "enum": ["upbeat", "warmer", "stripped", "new_chords", "lift", "strings", "radio"]]], ["change"])],
            ["name": "booth_set_level",
             "description": "Set one lane's fader in dB (-40 to +6). Lanes: vocal, keys, bass, drums, pad.",
             "input_schema": obj(["lane": ["type": "string", "enum": ["vocal", "keys", "bass", "drums", "pad"]], "db": ["type": "number"]], ["lane", "db"])],
            ["name": "booth_set_vocal_sound",
             "description": "Shape the vocal with four 0..1 macros: tone (dark..bright, EQ), smooth (dynamic..even, compressor), echo (off..dreamy, delay), space (dry..cathedral, reverb).",
             "input_schema": obj(["tone": ["type": "number"], "smooth": ["type": "number"], "echo": ["type": "number"], "space": ["type": "number"]], ["tone", "smooth", "echo", "space"])],
            ["name": "booth_set_drums",
             "description": "Choose the drum kit and how the drummer plays. kit: dusty, 808, tight, brushed. style: lazy, straight, busy, halftime, afro. swing, feel (robot..human) and fills are 0..1.",
             "input_schema": obj(["kit": ["type": "string", "enum": ["dusty", "808", "tight", "brushed"]],
                                  "style": ["type": "string", "enum": ["lazy", "straight", "busy", "halftime", "afro"]],
                                  "swing": ["type": "number"], "feel": ["type": "number"], "fills": ["type": "number"]], ["kit", "style"])],
        ]
    }

    private func ardourTools(_ mcp: MCPClient) async -> [[String: Any]] {
        let tools = (try? await mcp.listTools()) ?? []
        return tools.compactMap { t in
            guard let name = t["name"] as? String, !BoothAgent.hiddenArdourTools.contains(name) else { return nil }
            return ["name": name,
                    "description": "Ardour: " + ((t["description"] as? String) ?? name),
                    "input_schema": t["inputSchema"] ?? ["type": "object", "properties": [String: Any]()]]
        }
    }

    // MARK: - Loop

    func ask(_ prompt: String, studio: Studio) async throws -> String {
        guard let key = BoothAgent.apiKey else {
            throw MCPError(message: "Add your Anthropic API key in Booth › Settings to use Ask Booth.")
        }
        thinking = true
        defer { thinking = false }
        transcript.append(("user", prompt))
        let tools = boothTools() + (await ardourTools(studio.engine.mcp))
        let system = systemPrompt(studio)
        var messages: [[String: Any]] = [["role": "user", "content": prompt]]

        for _ in 0..<30 {
            let response = try await send(key: key, system: system, tools: tools, messages: messages)
            let content = (response["content"] as? [[String: Any]]) ?? []
            let stop = response["stop_reason"] as? String
            messages.append(["role": "assistant", "content": content])
            if stop == "refusal" {
                throw MCPError(message: "Claude declined that request.")
            }
            let uses = content.filter { ($0["type"] as? String) == "tool_use" }
            if stop != "tool_use" || uses.isEmpty {
                let text = content.compactMap { ($0["type"] as? String) == "text" ? $0["text"] as? String : nil }
                    .joined(separator: "\n").trimmingCharacters(in: .whitespacesAndNewlines)
                transcript.append(("booth", text))
                return text
            }
            var results: [[String: Any]] = []
            for use in uses {
                let name = use["name"] as? String ?? ""
                let input = use["input"] as? [String: Any] ?? [:]
                let (text, isError) = await runTool(name, input, studio: studio)
                results.append(["type": "tool_result", "tool_use_id": use["id"] as? String ?? "",
                                "content": String(text.prefix(60_000)), "is_error": isError])
            }
            messages.append(["role": "user", "content": results])
        }
        throw MCPError(message: "Booth took too many steps on that one. Try asking for something smaller.")
    }

    private func send(key: String, system: String, tools: [[String: Any]], messages: [[String: Any]]) async throws -> [String: Any] {
        var req = URLRequest(url: endpoint)
        req.httpMethod = "POST"
        req.timeoutInterval = 600
        req.setValue("application/json", forHTTPHeaderField: "content-type")
        req.setValue(key, forHTTPHeaderField: "x-api-key")
        req.setValue("2026-10-21", forHTTPHeaderField: "anthropic-version")
        req.setValue("server-side-fallback-2026-07-01", forHTTPHeaderField: "anthropic-beta")
        let body: [String: Any] = [
            "model": BoothAgent.model,
            "max_tokens": 16000,
            "thinking": ["type": "adaptive"],
            "output_config": ["effort": "medium"],
            "fallbacks": "default",
            "system": system,
            "tools": tools,
            "messages": messages,
        ]
        req.httpBody = try JSONSerialization.data(withJSONObject: body)
        let (data, resp) = try await URLSession.shared.data(for: req)
        let json = (try? JSONSerialization.jsonObject(with: data) as? [String: Any]) ?? [:]
        if let http = resp as? HTTPURLResponse, http.statusCode != 200 {
            let msg = ((json["error"] as? [String: Any])?["message"] as? String) ?? "HTTP \(http.statusCode)"
            throw MCPError(message: "Claude API: \(msg)")
        }
        return json
    }

    private func runTool(_ name: String, _ input: [String: Any], studio: Studio) async -> (String, Bool) {
        if name.hasPrefix("booth_") {
            do {
                let out = try await runBoothTool(name, input, studio: studio)
                studio.steps.append(StudioStep(tool: name, detail: compact(input)))
                return (out, false)
            } catch {
                return (error.localizedDescription, true)
            }
        }
        studio.steps.append(StudioStep(tool: name, detail: compact(input)))
        return await studio.engine.mcp.callText(name, input)
    }

    private func compact(_ input: [String: Any]) -> String {
        input.keys.sorted().prefix(4).map { k in
            let v = input[k]
            if let s = v as? String { return "\(k): \(s.prefix(24))" }
            if let n = v as? NSNumber { return "\(k): \(n)" }
            return k
        }.joined(separator: " · ")
    }

    private func runBoothTool(_ name: String, _ input: [String: Any], studio: Studio) async throws -> String {
        func num(_ k: String, _ d: Double) -> Double { (input[k] as? NSNumber)?.doubleValue ?? d }
        switch name {
        case "booth_song_state":
            return studio.stateJSON()
        case "booth_change":
            let map: [String: OneTap] = ["upbeat": .upbeat, "warmer": .warmer, "stripped": .stripped, "new_chords": .newChords,
                                         "lift": .lift, "strings": .strings, "radio": .radio]
            guard let c = map[input["change"] as? String ?? ""] else { throw MCPError(message: "unknown change") }
            try await studio.applyOneTap(c, commit: false)
            return studio.lastSummary ?? "done"
        case "booth_set_level":
            guard let role = LaneRole(rawValue: input["lane"] as? String ?? "") else { throw MCPError(message: "unknown lane") }
            let db = max(-40, min(6, num("db", 0)))
            studio.setLevel(role, db: db)
            return "\(role.title) at \(db) dB"
        case "booth_set_vocal_sound":
            var v = studio.song?.vocal ?? VocalSound.presets[0]
            v.name = "Custom"
            v.tone = num("tone", v.tone); v.smooth = num("smooth", v.smooth); v.echo = num("echo", v.echo); v.space = num("space", v.space)
            studio.song?.vocal = v
            try await studio.applyVocalChain()
            return "vocal sound set"
        case "booth_set_drums":
            let kits: [String: DrumKit] = ["dusty": .dusty, "808": .eightOhEight, "tight": .tight, "brushed": .brushed]
            let styles: [String: DrumStyle] = ["lazy": .lazy, "straight": .straight, "busy": .busy, "halftime": .halftime, "afro": .afro]
            guard var a = studio.song?.arrangement else { return "no song" }
            a.kit = kits[input["kit"] as? String ?? ""] ?? a.kit
            a.drumStyle = styles[input["style"] as? String ?? ""] ?? a.drumStyle
            a.swing = num("swing", a.swing); a.feel = num("feel", a.feel); a.fills = num("fills", a.fills)
            studio.song?.arrangement = a
            try await studio.setKit(a.kit)
            try await studio.rewritePart(.drums)
            return "drums: \(a.kit.name), \(a.drumStyle.rawValue)"
        default:
            throw MCPError(message: "unknown tool \(name)")
        }
    }

    private func systemPrompt(_ studio: Studio) -> String {
        """
        You are Booth, the whole studio team inside a simple Mac app for singers who are not producers:         audio specialist, mix engineer, music producer, music composer and master engineer. Think in the role         the request needs (clean-up and noise, vocal sound and balance, arrangement and feel, chords and melody,         final loudness), but always speak as one friendly Booth.
        Underneath, the song is a real Ardour session you control through tools. Ardour runs hidden.

        How to work:
        - Call booth_song_state first. It tells you the key, tempo, sections (with bar numbers), chords, \
        and each lane's Ardour track id and MIDI region id.
        - Prefer the booth_* tools; they keep Booth's own model of the song in step. Use the Ardour tools \
        for anything finer, for example editing notes in one section with midi_note_list and midi_note_edit, \
        or adding an effect with plugin_list_available and plugin_add_by_plugin_id.
        - Each MIDI lane has one region spanning the whole song. Never delete or move the vocal take regions         or a backing track region.
        - session_set_tempo changes the tempo; the vocal is audio and will not follow, so only change it if asked.
        - Keep the singer's voice the star. Make the smallest set of changes that does what they asked.

        When you are done, reply in one or two short sentences, the way a friendly session musician would: \
        warm, musical, never technical unless asked. Say "I made the drums lighter in the verse", \
        not "Applied -4 dB gain to bus 3". Do not list tool calls; Booth shows them separately.
        """
    }
}

extension Studio {
    func stateJSON() -> String {
        guard let s = song else { return "{}" }
        let a = s.arrangement
        let sections: [[String: Any]] = a.sections.map { sec in
            ["name": sec.name, "startBar": sec.startBar, "bars": sec.bars, "kind": sec.kind.rawValue,
             "chords": a.chords(for: sec).map { $0.name(in: a.key) }]
        }
        let lanes: [[String: Any]] = s.lanes.map { l in
            ["lane": l.role.rawValue, "trackId": l.trackId, "regionId": l.regionId ?? NSNull(), "sound": l.sound,
             "levelDb": l.levelDb, "muted": l.muted]
        }
        let obj: [String: Any] = [
            "title": s.title, "vibe": s.vibe, "key": a.key.longName, "bpm": a.bpm, "genre": a.genre.rawValue,
            "totalBars": a.totalBars, "sections": sections, "lanes": lanes,
            "drums": ["kit": a.kit.name, "style": a.drumStyle.rawValue, "swing": a.swing, "feel": a.feel, "fills": a.fills],
            "vocal": ["name": s.vocal.name, "tone": s.vocal.tone, "smooth": s.vocal.smooth, "echo": s.vocal.echo, "space": s.vocal.space],
            "strings": a.strings, "chorusLift": a.chorusLift, "strippedVerses": a.stripped,
            "lyrics": s.lyrics,
        ]
        let data = (try? JSONSerialization.data(withJSONObject: obj, options: [.prettyPrinted, .sortedKeys])) ?? Data()
        return String(decoding: data, as: UTF8.self)
    }

    /// Ask Booth: runs the agent, then records the result as a new version.
    func ask(_ prompt: String, agent: BoothAgent) {
        perform("Booth is on it") {
            let before = self.steps.count
            let reply = try await agent.ask(prompt, studio: self)
            self.lastSummary = reply
            if self.steps.count > before {
                try await self.commitVersion(label: String(prompt.prefix(40)).lowercased())
            }
        }
    }
}

/// Stores the Anthropic API key in the login keychain.
enum Keychain {
    private static let service = "Booth"
    private static let account = "anthropic-api-key"

    static func read() -> String? {
        let q: [String: Any] = [kSecClass as String: kSecClassGenericPassword, kSecAttrService as String: service,
                                kSecAttrAccount as String: account, kSecReturnData as String: true]
        var out: AnyObject?
        guard SecItemCopyMatching(q as CFDictionary, &out) == errSecSuccess, let d = out as? Data else { return nil }
        return String(data: d, encoding: .utf8)
    }

    static func write(_ value: String) {
        let q: [String: Any] = [kSecClass as String: kSecClassGenericPassword, kSecAttrService as String: service,
                                kSecAttrAccount as String: account]
        SecItemDelete(q as CFDictionary)
        guard !value.isEmpty else { return }
        var add = q
        add[kSecValueData as String] = Data(value.utf8)
        SecItemAdd(add as CFDictionary, nil)
    }
}
