import AppKit
import AVFoundation
import Foundation

/// One Ardour MCP call Booth made, shown as "Studio steps".
struct StudioStep: Identifiable, Equatable {
    let id = UUID()
    var tool: String
    var detail: String
}

enum StudioSheet: Identifiable, Equatable {
    case sound(LaneRole), vocal
    var id: String { switch self { case .sound(let r): return r.rawValue; case .vocal: return "vocal" } }
}

enum Screen: Equatable {
    case start, soundcheck, record, studio, guide, jam
}

enum OneTap: String, CaseIterable, Identifiable {
    case upbeat = "More upbeat"
    case warmer = "Warmer"
    case stripped = "Stripped back"
    case newChords = "New chords"
    case lift = "Chorus lift"
    case strings = "Add strings"
    case radio = "Vocal: Radio"
    var id: String { rawValue }
}

/// The producer: turns singer-level intents into exact Ardour MCP calls.
@MainActor
final class Studio: ObservableObject {
    @Published var songs: [Song] = Library.load()
    @Published var song: Song?
    @Published var screen: Screen = .start
    @Published var busy: String?
    @Published var error: String?
    @Published var steps: [StudioStep] = []
    @Published var lastSummary: String?
    /// Which sheet the Studio screen shows (instrument picker for a lane, or the vocal chain).
    @Published var sheet: StudioSheet?
    /// Guided session: what Booth heard (with pitch frames), and which option preview is playing.
    @Published var guideAnalysis: VocalAnalysis?
    @Published var previewing: String?
    var previewPlayer: AVAudioPlayer?

    // transport
    @Published var rolling = false
    @Published var recording = false
    @Published var positionSeconds: Double = 0
    @Published var sampleRate: Double = 48000
    /// The part the player loops (Ardour's loop range), or nil.
    @Published var loopPart: Section?
    /// Listening volume 0...1. Booth sets Ardour's master fader to it, and back to 0 dB for every export.
    @Published var volume: Double = UserDefaults.standard.object(forKey: "listenVolume") as? Double ?? 1
    @Published var outputMuted = false
    /// What the player is playing, for its label.
    @Published var nowPlaying = ""

    // Ask Booth: the token log, and the "are you sure?" card.
    @Published var usage = UsageLedger.load()
    @Published var confirm: ConfirmRequest?
    var masterTrackId: String?

    let engine: Engine
    var mcp: MCPClient { engine.mcp }
    var pollTask: Task<Void, Never>?

    static let reasonableSynth = "lv2:https://community.ardour.org/node/7596"

    init(engine: Engine) {
        self.engine = engine
    }

    // MARK: - Helpers

    func step(_ tool: String, _ detail: String) {
        steps.append(StudioStep(tool: tool, detail: detail))
    }

    func save() {
        guard let song else { return }
        Library.save(song)
        if let i = songs.firstIndex(where: { $0.id == song.id }) { songs[i] = song } else { songs.insert(song, at: 0) }
    }

    // MARK: - Naming

    /// The singer's name for a new song, or one Booth makes up (unique in the library) when they left it empty.
    func nameFor(_ typed: String, suggest: () -> String) -> (title: String, auto: Bool) {
        if let t = SongNamer.clean(typed) { return (t, false) }
        return (SongNamer.unique(suggest(), among: songs.map(\.title)), true)
    }

    /// While Booth still owns the open song's name, a better one replaces it (from a picked file, the key it heard...).
    func improveName(_ better: String?) {
        guard let s = song, s.autoNamed == true, let better, !better.isEmpty, better != s.title else { return }
        let name = SongNamer.unique(better, among: songs.filter { $0.id != s.id }.map(\.title))
        step("song_name", "\(s.title) → \(name)")
        song?.title = name
        save()
    }

    /// Renames a song any time: just its name in Booth. The song folder and the Ardour session keep the
    /// name they were made with, so nothing that points at them breaks. Empty names are ignored.
    func rename(_ id: UUID, to typed: String) {
        guard let t = SongNamer.clean(typed) else { error = "A song needs a name. Booth kept the old one."; return }
        if song?.id == id {
            song?.title = t
            song?.autoNamed = false
            save()
        } else if let i = songs.firstIndex(where: { $0.id == id }) {
            songs[i].title = t
            songs[i].autoNamed = false
            Library.save(songs[i])
        }
    }

    func perform(_ label: String, _ work: @escaping () async throws -> Void) {
        guard busy == nil else { return }
        busy = label
        error = nil
        Task {
            do { try await work() } catch { self.error = error.localizedDescription }
            self.busy = nil
        }
    }

    var barSeconds: Double { song?.arrangement.barSeconds ?? 2 }
    var songSeconds: Double { Double(song?.arrangement.totalBars ?? 40) * barSeconds }
    var currentBar: Int { Int(positionSeconds / barSeconds) + 1 }
    var currentSection: Section? {
        guard let a = song?.arrangement else { return nil }
        return a.sections.first { currentBar >= $0.startBar && currentBar < $0.endBar }
    }

    // MARK: - Songs

    func open(_ s: Song) {
        perform("Opening \(s.title)") {
            try await self.engine.open(s.sessionFile)
            self.song = s
            self.steps = []
            if let g = s.guide, !g.finished {
                self.screen = .guide
                if g.step != .capture, let f = g.vocalFile {
                    self.guideAnalysis = try? await Task.detached { try VocalAnalyzer.analyze(URL(fileURLWithPath: f)) }.value
                }
            } else {
                // A song with its band and a take opens in the studio, as you left it: no rebuilding, no AI.
                self.screen = s.bandReady && !s.takes.isEmpty ? .studio : .record
                if self.screen == .studio {
                    self.lastSummary = s.versions.isEmpty ? "Your band and take are here. Press play to hear them together."
                        : "Back on v\(s.currentVersion). Press play or space to listen."
                }
            }
            self.loopPart = nil
            self.nowPlaying = ""
            await self.applyListeningVolume()
            await self.refreshTransport()
        }
    }

    /// Start screen → a new Ardour session with tempo, sections, a click, guide chords and an armed vocal track.
    func startSong(title: String, vibe: String, genre: Genre, key: MusicalKey, bpm: Int) {
        perform("Setting up the studio") {
            let (songTitle, auto) = self.nameFor(title) { SongNamer.provisional(mode: "band", vibe: vibe, genre: genre, key: key) }
            let name = Library.slug(songTitle)
            let folder = Library.root.appendingPathComponent(name)
            let file = try self.engine.createSession(in: folder, name: name, bpm: bpm)
            self.step("session_new", "\(name) · \(bpm) BPM")
            try await self.engine.open(file)
            var arrangement = Arrangement(key: key, bpm: bpm, genre: genre, drumStyle: genre.defaultDrums, kit: genre.defaultKit)
            arrangement.chorusLift = vibe.lowercased().contains("lift")
            arrangement.strings = vibe.lowercased().contains("string")
            var s = Song(title: songTitle, vibe: vibe, folder: folder.path, sessionName: name,
                         arrangement: arrangement, vocal: VocalSound.preset(genre == .lofi ? "Lo-fi intimate" : "Clean"))
            s.autoNamed = auto
            self.song = s
            self.steps = []
            try await self.addMarkers()
            let vocal = try await self.addTrack(.vocal, audio: true)
            s = self.song!
            s.lanes.append(Lane(role: .vocal, trackId: vocal, sound: "Mic take", levelDb: 0))
            self.song = s
            try await self.addMidiLane(.click, sound: "Click", events: Arranger.click(arrangement), drum: true, level: -8)
            try await self.addMidiLane(.keys, sound: genre.keysSound, events: Arranger.keys(arrangement), drum: false, level: -6)
            try await self.applyVocalChain()
            _ = try await self.mcp.call("session_save")
            self.step("session_save", "sketch")
            self.save()
            self.screen = .record
            await self.refreshTransport()
        }
    }

    /// Start screen, song sheet → a session with the whole band already playing the sheet, then the sound check.
    func startFromSheet(_ plan: SheetPlan, tempo: TempoOption, title: String, sheetText: String) {
        perform("Booth is building your band from the sheet") {
            let (songTitle, auto) = self.nameFor(title) { plan.suggestedTitle }
            let name = Library.slug(songTitle)
            let folder = Library.root.appendingPathComponent(name)
            let file = try self.engine.createSession(in: folder, name: name, bpm: tempo.bpm)
            self.step("session_new", "\(name) · \(tempo.bpm) BPM · \(plan.key.longName)")
            try await self.engine.open(file)
            let a = plan.arrangement(tempo: tempo)
            var s = Song(title: songTitle, vibe: "From a song sheet" + (tempo.label.isEmpty ? "" : " · \(tempo.label)"),
                         folder: folder.path, sessionName: name, arrangement: a,
                         vocal: VocalSound.preset(tempo.genre == .lofi ? "Lo-fi intimate" : "Clean"))
            s.lyrics = plan.lyricsText
            s.sheet = sheetText
            s.autoNamed = auto
            s.bandBuilt = true   // the band comes first here; reopening the song must not build it again
            self.song = s
            self.steps = []
            try await self.addMarkers()
            let vocal = try await self.addTrack(.vocal, audio: true)
            self.song?.lanes.append(Lane(role: .vocal, trackId: vocal, sound: "Mic take", levelDb: 0))
            try await self.addMidiLane(.click, sound: "Click", events: Arranger.click(a), drum: true, level: -14)
            try await self.addMidiLane(.keys, sound: plan.keysSound, events: Arranger.keys(a), drum: false, level: -6)
            try await self.addMidiLane(.bass, sound: "Warm sub", events: Arranger.bass(a), drum: false, level: -7)
            try await self.addMidiLane(.drums, sound: a.kit.name, events: Arranger.drums(a), drum: true, level: -5)
            try await self.applyVocalChain()
            _ = try await self.mcp.call("session_save")
            self.step("session_save", "band from the sheet")
            self.save()
            self.screen = .soundcheck
            await self.refreshTransport()
        }
    }

    /// Sound check: play the band from the first chorus (or the top) so the singer can set headphone volume.
    func playForSoundCheck() {
        guard let a = song?.arrangement else { return }
        let bar = a.sections.first(where: { $0.kind == .chorus })?.startBar ?? 1
        Task {
            _ = try? await mcp.call("transport_locate_bbt", ["bar": bar, "beat": 1])
            _ = try? await mcp.call("transport_play")
            step("transport_play", "sound check from bar \(bar)")
            rolling = true
            startPolling()
        }
    }

    /// The guide click in the singer's headphones, on or off.
    func setClickInHeadphones(_ on: Bool) {
        guard let click = song?.lane(.click) else { return }
        Task {
            _ = try? await mcp.call("track_set_mute", ["id": click.trackId, "value": !on])
            setLane(.click) { $0.muted = !on }
            step("track_set_mute", "Click \(on ? "on" : "off")")
            save()
        }
    }

    /// Sound check done: straight into recording from the top.
    func recordFromSoundCheck() {
        Task {
            if rolling { await stop() }
            screen = .record
            startTake()
        }
    }

    func addMarkers() async throws {
        guard let a = song?.arrangement else { return }
        for s in a.sections {
            _ = try await mcp.call("markers_add", ["name": s.name, "type": "section", "bar": s.startBar, "beat": 1])
        }
        _ = try await mcp.call("markers_add", ["name": "End", "type": "mark", "bar": a.totalBars + 1, "beat": 1])
        step("markers_add", a.sections.map(\.name).joined(separator: " · "))
    }

    func addTrack(_ role: LaneRole, audio: Bool, channels: Int = 1) async throws -> String {
        var args: [String: Any] = ["type": audio ? "audio" : "midi", "name": role.trackName]
        if audio { args["inputChannels"] = channels }
        let r = try await mcp.dict("tracks_add", args)
        guard let routes = (r["created"] as? [String: Any])?["routes"] as? [[String: Any]],
              let id = routes.first?["id"] as? String else {
            throw MCPError(message: "Ardour did not create the \(role.title) track")
        }
        step("tracks_add", "\(role.trackName) (\(audio ? "audio" : "MIDI"))")
        return id
    }

    func drumsPluginId() async -> String? {
        guard let r = try? await mcp.dict("plugin_list_available", ["search": "Booth Drums"]),
              let list = r["plugins"] as? [[String: Any]] else { return nil }
        return list.first { ($0["name"] as? String) == "Booth Drums" }?["pluginId"] as? String
    }

    func addMidiLane(_ role: LaneRole, sound: String, events: [NoteEvent], drum: Bool, level: Double) async throws {
        guard let a = song?.arrangement else { return }
        let id = try await addTrack(role, audio: false)
        var plugin = Studio.reasonableSynth
        var soundName = sound
        if drum {
            if let d = await drumsPluginId() { plugin = d } else { soundName = sound + " (synth stand-in)" }
        }
        _ = try await mcp.call("plugin_add_by_plugin_id", ["id": id, "pluginId": plugin, "position": 0])
        step("plugin_add", "\(role.trackName) · \(plugin.contains("Booth") || drum ? "Booth Drums" : "ACE Reasonable Synth")")
        var lane = Lane(role: role, trackId: id, sound: soundName, pluginId: plugin, levelDb: level)
        if !events.isEmpty {
            lane.regionId = try await newRegion(trackId: id, name: role.trackName, events: events, bars: a.totalBars, drum: drum)
            step("midi_note_import", "\(role.trackName) · \(events.count) notes")
        }
        _ = try await mcp.call("track_set_fader_db", ["id": id, "db": level])
        song?.lanes.removeAll { $0.role == role }
        song?.lanes.append(lane)
        if drum, role == .drums { try await setKit(a.kit) }
    }

    func newRegion(trackId: String, name: String, events: [NoteEvent], bars: Int, drum: Bool) async throws -> String {
        let r = try await mcp.dict("midi_note_import_json_to_new_region_bbt", [
            "trackId": trackId, "name": name, "startBar": 1, "startBeat": 1, "endBar": bars + 1, "endBeat": 1,
            "midi": ["is_drum_mode": drum, "channel": drum ? 10 : 1, "midi_events": events.map(\.json)],
        ])
        guard let rid = (r["region"] as? [String: Any])?["regionId"] as? String else {
            throw MCPError(message: "Ardour did not create the \(name) region")
        }
        return rid
    }

    /// Replaces every note of a lane's region with new ones (Ardour keeps one undoable region per lane).
    func rewrite(_ role: LaneRole, _ events: [NoteEvent]) async throws {
        guard let lane = song?.lane(role), let rid = lane.regionId else { return }
        let listing = try await mcp.dict("midi_note_list", ["regionId": rid])
        let ids = ((listing["notes"] as? [[String: Any]]) ?? []).compactMap { $0["noteId"] as? Int }
        if !ids.isEmpty {
            _ = try await mcp.call("midi_note_edit", ["regionId": rid, "edits": ids.map { ["noteId": $0, "delete": true] }])
        }
        if !events.isEmpty {
            _ = try await mcp.call("midi_note_import_json_into_region", [
                "regionId": rid,
                "midi": ["is_drum_mode": role == .drums || role == .click, "channel": role == .drums || role == .click ? 10 : 1,
                         "midi_events": events.map(\.json)],
            ])
        }
        step("midi_note_edit", "\(role.trackName) · \(events.count) notes")
    }

    // MARK: - Recording

    func refreshTransport() async {
        guard let info = try? await mcp.dict("session_get_info") else { return }
        sampleRate = (info["sampleRate"] as? Double) ?? Double((info["sampleRate"] as? Int) ?? 48000)
        if let t = info["transport"] as? [String: Any] { applyTransport(t) }
    }

    func applyTransport(_ t: [String: Any]) {
        rolling = (t["rolling"] as? Bool) ?? false
        let sample = (t["sample"] as? Double) ?? Double((t["sample"] as? Int) ?? 0)
        positionSeconds = sample / max(sampleRate, 1)
    }

    func startPolling() {
        pollTask?.cancel()
        pollTask = Task { [weak self] in
            while !Task.isCancelled {
                guard let self else { return }
                if let t = try? await self.mcp.dict("transport_get_state") {
                    self.applyTransport(t)
                    if !self.rolling && !self.recording { break }
                    let free = self.song?.guide.map { $0.step == .capture } ?? false
                    if !free, self.positionSeconds >= self.songSeconds { await self.stop(); break }
                }
                try? await Task.sleep(nanoseconds: 120_000_000)
            }
        }
    }

    func play(fromStart: Bool = false) {
        Task {
            if fromStart { _ = try? await mcp.call("transport_goto_start") }
            _ = try? await mcp.call("transport_play")
            rolling = true
            startPolling()
        }
    }

    func stop() async {
        _ = try? await mcp.call("transport_stop")
        rolling = false
        if recording {
            recording = false
            _ = try? await mcp.call("transport_set_record_enable", ["enabled": false])
            if let v = song?.lane(.vocal) {
                _ = try? await mcp.call("track_set_rec_enable", ["id": v.trackId, "value": false])
            }
            await collectTakes()
        }
    }

    func startTake() {
        guard let v = song?.lane(.vocal) else { return }
        Task {
            do {
                _ = try await mcp.call("transport_goto_start")
                _ = try await mcp.call("track_set_rec_enable", ["id": v.trackId, "value": true])
                _ = try await mcp.call("transport_set_record_enable", ["enabled": true])
                _ = try await mcp.call("transport_play")
                step("transport_record", "Take \((song?.takes.count ?? 0) + 1)")
                recording = true
                rolling = true
                startPolling()
            } catch {
                self.error = error.localizedDescription
            }
        }
    }

    var lastTakeScore: Int?

    func collectTakes() async {
        guard let v = song?.lane(.vocal) else { return }
        // Ardour writes the new region a moment after the transport stops: wait for it (up to ~3 s).
        var ids: [String] = []
        for attempt in 0..<12 {
            if let r = try? await mcp.dict("track_get_regions", ["id": v.trackId]),
               let regions = r["regions"] as? [[String: Any]] {
                ids = regions.compactMap { $0["regionId"] as? String }
                if ids.contains(where: { id in !(song?.takes ?? []).contains { $0.regionId == id } }) { break }
            }
            if attempt < 11 { try? await Task.sleep(nanoseconds: 250_000_000) }
        }
        var takes = song?.takes ?? []
        for rid in ids where !takes.contains(where: { $0.regionId == rid }) {
            takes.append(Take(number: takes.count + 1, regionId: rid, inKey: lastTakeScore, note: "Recorded"))
        }
        song?.takes = takes
        save()
    }

    // MARK: - Build the band

    func buildBand() {
        if song?.bandReady == true {
            // The band is already there (built before, or from a song sheet): mute the guide click and go to the studio.
            // Nothing is rebuilt and no AI is used.
            perform("Opening the studio") {
                if let click = self.song?.lane(.click), !click.muted {
                    _ = try await self.mcp.call("track_set_mute", ["id": click.trackId, "value": true])
                    self.setLane(.click) { $0.muted = true }
                    self.step("track_set_mute", "Click")
                }
                self.song?.bandBuilt = true
                self.save()
                self.lastSummary = "Your band and your take are together. Press play to hear them."
                self.screen = .studio
            }
            return
        }
        perform("Booth is building your band") {
            guard let a = self.song?.arrangement else { return }
            if self.song?.lane(.bass) == nil {
                try await self.addMidiLane(.bass, sound: "Warm sub", events: Arranger.bass(a), drum: false, level: -7)
            }
            if self.song?.lane(.drums) == nil {
                try await self.addMidiLane(.drums, sound: a.kit.name, events: Arranger.drums(a), drum: true, level: -5)
            }
            try await self.rewrite(.keys, Arranger.keys(a))
            if a.strings { try await self.ensurePad() }
            if let click = self.song?.lane(.click) {
                _ = try await self.mcp.call("track_set_mute", ["id": click.trackId, "value": true])
                self.setLane(.click) { $0.muted = true }
                self.step("track_set_mute", "Click")
            }
            try await self.applyVocalChain()
            self.song?.bandBuilt = true
            try await self.commitVersion(label: "first band")
            self.screen = .studio
        }
    }

    func ensurePad() async throws {
        guard let a = song?.arrangement else { return }
        if song?.lane(.pad) == nil {
            try await addMidiLane(.pad, sound: "Soft strings", events: Arranger.pad(a), drum: false, level: -12)
        } else {
            try await rewrite(.pad, Arranger.pad(a))
        }
    }

    func setLane(_ role: LaneRole, _ change: (inout Lane) -> Void) {
        guard let i = song?.lanes.firstIndex(where: { $0.role == role }) else { return }
        change(&song!.lanes[i])
    }

    // MARK: - Mix

    func setLevel(_ role: LaneRole, db: Double) {
        guard let lane = song?.lane(role) else { return }
        setLane(role) { $0.levelDb = db }
        Task { _ = try? await mcp.call("track_set_fader_db", ["id": lane.trackId, "db": db]) }
    }

    func toggleMute(_ role: LaneRole) {
        guard let lane = song?.lane(role) else { return }
        let v = !lane.muted
        setLane(role) { $0.muted = v }
        Task { _ = try? await mcp.call("track_set_mute", ["id": lane.trackId, "value": v]) }
        save()
    }

    // MARK: - Drums

    func kitControl(_ trackId: String) async -> Int? {
        guard let d = try? await mcp.dict("plugin_get_description", ["id": trackId, "pluginIndex": 0]),
              let params = d["parameters"] as? [[String: Any]] else { return nil }
        return params.first { ($0["label"] as? String) == "Kit" }?["controlId"] as? Int
    }

    func setKit(_ kit: DrumKit) async throws {
        guard let lane = song?.lane(.drums) else { return }
        song?.arrangement.kit = kit
        setLane(.drums) { $0.sound = kit.name }
        if let c = await kitControl(lane.trackId) {
            _ = try await mcp.call("plugin_set_parameter_by_control_value",
                                   ["id": lane.trackId, "pluginIndex": 0, "controlId": c, "value": kit.rawValue])
            step("plugin_set_parameter", "Drums · kit \(kit.name)")
        }
    }

    func applyDrums(kit: DrumKit, style: DrumStyle, swing: Double, feel: Double, fills: Double) {
        perform("Changing the drums") {
            guard var a = self.song?.arrangement else { return }
            a.drumStyle = style; a.swing = swing; a.feel = feel; a.fills = fills
            self.song?.arrangement = a
            try await self.setKit(kit)
            try await self.rewrite(.drums, Arranger.drums(a))
            try await self.commitVersion(label: "\(kit.name.lowercased()), \(style.rawValue.lowercased())")
        }
    }

    /// Plays the chorus with the given kit so the singer can audition it.
    func audition(_ kit: DrumKit) {
        Task {
            try? await setKit(kit)
            if let chorus = song?.arrangement.sections.first(where: { $0.kind == .chorus }) {
                _ = try? await mcp.call("transport_locate_bbt", ["bar": chorus.startBar, "beat": 1])
            }
            _ = try? await mcp.call("transport_play")
            rolling = true
            startPolling()
        }
    }

    // MARK: - Instruments

    func instruments() async -> [[String: Any]] {
        guard let r = try? await mcp.dict("plugin_list_available", [:]),
              let list = r["plugins"] as? [[String: Any]] else { return [] }
        return list.filter { ($0["isInstrument"] as? Bool) == true && ($0["name"] as? String) != "ACE DTMF Phone" }
    }

    func swapInstrument(_ role: LaneRole, pluginId: String, name: String) {
        perform("Swapping the \(role.title.lowercased()) sound") {
            guard let lane = self.song?.lane(role) else { return }
            _ = try await self.mcp.call("plugin_remove", ["id": lane.trackId, "pluginIndex": 0])
            _ = try await self.mcp.call("plugin_add_by_plugin_id", ["id": lane.trackId, "pluginId": pluginId, "position": 0])
            self.step("plugin_add", "\(role.trackName) · \(name)")
            self.setLane(role) { $0.pluginId = pluginId; $0.sound = name }
            try await self.commitVersion(label: "\(role.title.lowercased()) on \(name)")
        }
    }

    // MARK: - Vocal effects (ACE EQ → Compressor → Delay → Reverb on the vocal track)

    static let chain = ["lv2:urn:ardour:a-eq", "lv2:urn:ardour:a-comp", "lv2:urn:ardour:a-delay", "lv2:urn:ardour:a-reverb"]

    /// 1 when the guide's rumble filter sits in front of the chain.
    func vocalChainOffset() async throws -> Int {
        try await vocalPlugins().first == Studio.rumbleFilter ? 1 : 0
    }

    func ensureVocalChain(_ trackId: String) async throws {
        let info = try await mcp.dict("track_get_info", ["id": trackId])
        var names = ((info["plugins"] as? [[String: Any]]) ?? []).compactMap { $0["name"] as? String }
        let offset = names.first == Studio.rumbleFilter ? 1 : 0
        names.removeFirst(offset)
        if names.starts(with: ["ACE EQ", "ACE Compressor", "ACE Delay", "ACE Reverb"]) { return }
        for i in (0..<names.count).reversed() {
            _ = try await mcp.call("plugin_remove", ["id": trackId, "pluginIndex": i + offset])
        }
        for (i, p) in Studio.chain.enumerated() {
            _ = try await mcp.call("plugin_add_by_plugin_id", ["id": trackId, "pluginId": p, "position": i + offset])
        }
        step("plugin_add", "Vocal · EQ, compressor, echo, reverb")
    }

    /// Maps the four singer macros onto ACE plugin parameters.
    nonisolated static func parameters(for v: VocalSound) -> [(plugin: Int, control: Int, value: Double)] {
        let t = v.tone, c = v.smooth, e = v.echo, s = v.space
        return [
            // ACE EQ: low cut-ish shelf, presence and air
            (0, 17, 1), (0, 0, 160), (0, 1, -4 - 4 * (1 - t)),
            (0, 18, 1), (0, 2, 3200), (0, 3, (t - 0.35) * 8), (0, 4, 1.2),
            (0, 22, 1), (0, 14, 9000), (0, 15, (t - 0.45) * 12),
            // ACE Compressor
            (1, 0, 10), (1, 1, 80), (1, 3, 1.5 + 4.5 * c), (1, 4, -10 - 20 * c), (1, 5, 1 + 7 * c),
            // ACE Delay (synced quarter notes)
            (2, 4, 1), (2, 6, 4), (2, 7, 45 * e), (2, 8, 15 + 45 * e), (2, 9, 6000),
            // ACE Reverb
            (3, 4, 0.04 + 0.6 * s), (3, 5, 0.5 + 0.5 * s),
        ]
    }

    func applyVocalChain() async throws {
        guard let v = song?.lane(.vocal), let sound = song?.vocal else { return }
        try await ensureVocalChain(v.trackId)
        let offset = try await vocalChainOffset()
        for p in Studio.parameters(for: sound) {
            _ = try await mcp.call("plugin_set_parameter_by_control_value",
                                   ["id": v.trackId, "pluginIndex": p.plugin + offset, "controlId": p.control, "value": p.value])
        }
        for i in [0, 1, 3] { _ = try await mcp.call("plugin_set_enabled", ["id": v.trackId, "pluginIndex": i + offset, "enabled": true]) }
        _ = try await mcp.call("plugin_set_enabled", ["id": v.trackId, "pluginIndex": 2 + offset, "enabled": sound.echo > 0.01])
        step("plugin_set_parameter", "Vocal · \(sound.name)")
    }

    func setVocal(_ sound: VocalSound, commit: Bool) {
        song?.vocal = sound
        perform("Shaping your vocal") {
            try await self.applyVocalChain()
            if commit { try await self.commitVersion(label: "vocal: \(sound.name.lowercased())") } else { self.save() }
        }
    }

    // MARK: - One-tap changes

    func oneTap(_ change: OneTap) {
        perform(change.rawValue) { try await self.applyOneTap(change, commit: true) }
    }

    func rewritePart(_ role: LaneRole) async throws {
        guard let a = song?.arrangement else { return }
        switch role {
        case .keys: try await rewrite(.keys, Arranger.keys(a))
        case .bass: try await rewrite(.bass, Arranger.bass(a))
        case .drums: try await rewrite(.drums, Arranger.drums(a))
        case .pad: try await rewrite(.pad, Arranger.pad(a))
        case .click: try await rewrite(.click, Arranger.click(a))
        case .vocal, .backing: break
        }
    }

    func applyOneTap(_ change: OneTap, commit: Bool) async throws {
        do {
            guard var a = self.song?.arrangement else { return }
            var parts: Set<LaneRole> = []
            var summary = ""
            switch change {
            case .upbeat:
                a.drumStyle = .busy; a.fills = max(a.fills, 0.6)
                a.bpm += 0  // tempo stays: the take was sung at this tempo
                parts = [.drums, .bass]
                summary = "The drums play busier with more fills, and the bass pushes a little more."
            case .warmer:
                self.song?.vocal.tone = max(0, (self.song?.vocal.tone ?? 0.5) - 0.2)
                self.song?.vocal.space = min(1, (self.song?.vocal.space ?? 0.2) + 0.1)
                self.song?.vocal.name = "Custom · warmer"
                a.kit = a.kit == .tight ? .dusty : a.kit
                try await self.applyVocalChain()
                summary = "Your voice is a touch darker with a little more room around it."
            case .stripped:
                a.stripped.toggle()
                parts = [.drums, .bass, .keys]
                summary = a.stripped ? "The verses are stripped back to keys and a soft pulse; the chorus keeps the band." : "The full band is back in the verses."
            case .newChords:
                a.progressionVariant = (a.progressionVariant + 1) % Progressions.variantCount
                parts = [.keys, .bass, .pad]
                let names = a.chords(for: a.sections[1]).map { $0.name(in: a.key) }.joined(separator: " ")
                summary = "New verse chords: \(names)."
            case .lift:
                a.chorusLift.toggle()
                parts = [.keys, .bass, .pad]
                let names = a.chords(for: a.sections[2]).map { $0.name(in: a.key) }.joined(separator: " ")
                summary = "The chorus now moves through \(names)."
            case .strings:
                a.strings.toggle()
                summary = a.strings ? "A soft string pad comes in on the choruses." : "The string pad is out."
            case .radio:
                self.song?.vocal = VocalSound.preset("Radio")
                try await self.applyVocalChain()
                summary = "Your voice has the bright, squeezed radio sound."
            }
            self.song?.arrangement = a
            for p in [LaneRole.keys, .bass, .drums] where parts.contains(p) {
                try await self.rewrite(p, p == .keys ? Arranger.keys(a) : p == .bass ? Arranger.bass(a) : Arranger.drums(a))
            }
            if change == .strings || (parts.contains(.pad) && a.strings) { try await self.ensurePad() }
            if change == .strings, !a.strings, let pad = self.song?.lane(.pad) {
                _ = try await self.mcp.call("track_set_mute", ["id": pad.trackId, "value": true])
                self.setLane(.pad) { $0.muted = true }
            } else if change == .strings, let pad = self.song?.lane(.pad) {
                _ = try await self.mcp.call("track_set_mute", ["id": pad.trackId, "value": false])
                self.setLane(.pad) { $0.muted = false }
            }
            self.lastSummary = summary
            if commit { try await self.commitVersion(label: change.rawValue.lowercased()) }
        }
    }

    // MARK: - Versions

    /// Saves the session as a snapshot, renders a preview and records a version the singer can A/B or go back to.
    func commitVersion(label: String) async throws {
        guard var s = song else { return }
        let n = (s.versions.map(\.number).max() ?? 0) + 1
        _ = try await mcp.call("session_save")
        _ = try await mcp.call("session_save", ["snapshotName": "v\(n) \(label)".replacingOccurrences(of: "/", with: "-"), "switchToSnapshot": false])
        step("session_save", "v\(n) · \(label)")
        var preview: String?
        if UserDefaults.standard.object(forKey: "renderPreviews") == nil || UserDefaults.standard.bool(forKey: "renderPreviews") {
            let folder = s.folderURL.appendingPathComponent("Booth previews")
            try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
            if let r = try? await atUnityMaster({ try await self.mcp.dict("session_export", [
                "format": "wav", "sampleFormat": "int16", "folder": folder.path, "name": "v\(n)",
                "startBar": 1, "endBar": s.arrangement.totalBars + 1, "normalize": true, "normalizeTargetDb": -1,
            ]) }) {
                preview = (r["path"] as? String) ?? (r["file"] as? String) ?? folder.appendingPathComponent("v\(n).wav").path
                step("session_export", "preview v\(n)")
            }
        }
        s = song!
        s.versions.append(SongVersion(number: n, label: label, arrangement: s.arrangement, vocal: s.vocal,
                                      levels: Dictionary(uniqueKeysWithValues: s.lanes.map { ($0.role.rawValue, $0.levelDb) }),
                                      mutes: Dictionary(uniqueKeysWithValues: s.lanes.map { ($0.role.rawValue, $0.muted) }),
                                      preview: preview))
        s.currentVersion = n
        song = s
        save()
    }

    /// Rebuilds the session to match an earlier version (MIDI, vocal chain, levels).
    func restore(_ v: SongVersion) {
        perform("Going back to v\(v.number)") {
            self.song?.arrangement = v.arrangement
            self.song?.vocal = v.vocal
            let a = v.arrangement
            try await self.rewrite(.keys, Arranger.keys(a))
            try await self.rewrite(.bass, Arranger.bass(a))
            try await self.rewrite(.drums, Arranger.drums(a))
            if self.song?.lane(.pad) != nil { try await self.rewrite(.pad, Arranger.pad(a)) }
            try await self.setKit(a.kit)
            try await self.applyVocalChain()
            for lane in self.song?.lanes ?? [] {
                if let db = v.levels[lane.role.rawValue] {
                    _ = try await self.mcp.call("track_set_fader_db", ["id": lane.trackId, "db": db])
                    self.setLane(lane.role) { $0.levelDb = db }
                }
                if let m = v.mutes[lane.role.rawValue] {
                    _ = try await self.mcp.call("track_set_mute", ["id": lane.trackId, "value": m])
                    self.setLane(lane.role) { $0.muted = m }
                }
            }
            self.song?.currentVersion = v.number
            self.lastSummary = "Back to v\(v.number) (\(v.label))."
            self.save()
        }
    }

    func undo() {
        guard let s = song, let i = s.versions.firstIndex(where: { $0.number == s.currentVersion }), i > 0 else { return }
        restore(s.versions[i - 1])
    }

    // MARK: - Master & export

    func master() {
        if song?.mastered == true {
            let style = song?.masterStyle ?? "gentle"
            confirm = ConfirmRequest(title: "Master the song again?",
                                     message: "This song is already mastered (\(style)). Mastering again renders the whole song and replaces the exported file. It doesn't use any AI.",
                                     confirmLabel: "Master again") { [weak self] in self?.masterNow() }
            return
        }
        masterNow()
    }

    func masterNow() {
        perform("Mastering") {
            try await self.setMasterBus(self.song?.masterStyle ?? "gentle")
            try await self.exportFinal()
        }
    }

    /// Renders the whole song (24-bit WAV, peaks at −1 dB) plus an M4A, and shows them in Finder.
    func exportFinal() async throws {
        guard let s = song else { return }
        let folder = s.folderURL.appendingPathComponent("Exports")
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        let name = "\(s.title) v\(s.currentVersion)"
        let r = try await atUnityMaster { try await self.mcp.dict("session_export", [
            "format": "wav", "sampleFormat": "int24", "folder": folder.path, "name": name,
            "startBar": 1, "endBar": s.arrangement.totalBars + 1, "normalize": true, "normalizeTargetDb": -1,
        ]) }
        let wav = (r["path"] as? String) ?? folder.appendingPathComponent("\(name).wav").path
        step("session_export", "\(name).wav")
        let m4a = (wav as NSString).deletingPathExtension + ".m4a"
        let p = Process()
        p.executableURL = URL(fileURLWithPath: "/usr/bin/afconvert")
        p.arguments = ["-f", "m4af", "-d", "aac", "-b", "256000", wav, m4a]
        try? p.run(); p.waitUntilExit()
        song?.mastered = true
        save()
        lastSummary = "Mastered and exported \(name).wav and .m4a."
        if ProcessInfo.processInfo.environment["BOOTH_DEV_HOOKS"] != "1" {
            NSWorkspace.shared.activateFileViewerSelecting([URL(fileURLWithPath: wav)])
        }
    }

    func openInArdour() {
        Task {
            _ = try? await mcp.call("session_save")
            engine.showArdour()
        }
    }
}
