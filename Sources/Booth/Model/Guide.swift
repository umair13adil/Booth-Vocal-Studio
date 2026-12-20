import AppKit
import AVFoundation
import Foundation

// MARK: - The guided, vocal-first session

/// How the singer brings their voice in.
enum GuideSource: String, Codable {
    case raw        // sing freely, no click, no chords
    case file       // a vocal they already have
    case overSong   // sing over a backing track they drop in
}

/// Each step is one of Booth's roles taking a turn. The singer previews options, then accepts or skips.
enum GuideStep: String, Codable, CaseIterable, Identifiable {
    case capture, cleanup, sound, tempo, chords, band, mix, master
    var id: String { rawValue }

    var role: String {
        switch self {
        case .capture: return "Recording engineer"
        case .cleanup: return "Audio specialist"
        case .sound: return "Mix engineer"
        case .tempo: return "Music producer"
        case .chords: return "Music composer"
        case .band: return "Music producer"
        case .mix: return "Mix engineer"
        case .master: return "Master engineer"
        }
    }
    var title: String {
        switch self {
        case .capture: return "Your raw take"
        case .cleanup: return "Clean up the take"
        case .sound: return "Your vocal sound"
        case .tempo: return "Find the tempo"
        case .chords: return "Chords for your melody"
        case .band: return "Build the band"
        case .mix: return "Balance the mix"
        case .master: return "Master the track"
        }
    }
    /// What the finished track needs from this step, as shown in the checklist.
    var need: String {
        switch self {
        case .capture: return "A vocal take"
        case .cleanup: return "Clean, even level"
        case .sound: return "Vocal effects"
        case .tempo: return "Tempo and beat grid"
        case .chords: return "Key and chords"
        case .band: return "Band parts"
        case .mix: return "Balanced mix"
        case .master: return "Mastered track"
        }
    }
    var skippable: Bool { self != .capture }
    var next: GuideStep? {
        let all = GuideStep.allCases
        let i = all.firstIndex(of: self)!
        return i + 1 < all.count ? all[i + 1] : nil
    }
}

enum GuideMark: String, Codable { case todo, accepted, skipped }

struct GuideOption: Identifiable, Equatable {
    var id: String
    var title: String
    var detail: String
    var pick = false      // Booth's recommendation
}

struct GuideState: Codable, Equatable {
    var source: GuideSource
    var step: GuideStep = .capture
    var marks: [String: GuideMark] = [:]
    var applied: [String: String] = [:]     // step → option id currently in the session
    var finished = false
    var vocalFile: String?                  // the file Booth analysed for pitch
    var backingFile: String?
    var backingSeconds: Double?
    var regionStart: Double?                // seconds: where the vocal region starts in the session
    var leadBars: Int?                      // bars before the singing starts
    var analysis: VocalAnalysis?            // tempo/key guesses (pitch frames are kept in memory only)
    var finding: String?

    func mark(_ s: GuideStep) -> GuideMark { marks[s.rawValue] ?? .todo }
}

extension VocalAnalysis {
    enum CodingKeys: String, CodingKey { case duration, voiceStart, voiceEnd, peak, tempos, keys, inTune, frameSeconds }
    init(from d: Decoder) throws {
        let c = try d.container(keyedBy: CodingKeys.self)
        self.init(duration: try c.decode(Double.self, forKey: .duration), voiceStart: try c.decode(Double.self, forKey: .voiceStart),
                  voiceEnd: try c.decode(Double.self, forKey: .voiceEnd), peak: try c.decode(Double.self, forKey: .peak),
                  tempos: try c.decode([TempoGuess].self, forKey: .tempos), keys: try c.decode([KeyGuess].self, forKey: .keys),
                  inTune: try c.decode(Int.self, forKey: .inTune), frameSeconds: try c.decode(Double.self, forKey: .frameSeconds),
                  pitch: [], energy: [])
    }
    func encode(to e: Encoder) throws {
        var c = e.container(keyedBy: CodingKeys.self)
        try c.encode(duration, forKey: .duration); try c.encode(voiceStart, forKey: .voiceStart)
        try c.encode(voiceEnd, forKey: .voiceEnd); try c.encode(peak, forKey: .peak)
        try c.encode(tempos, forKey: .tempos); try c.encode(keys, forKey: .keys)
        try c.encode(inTune, forKey: .inTune); try c.encode(frameSeconds, forKey: .frameSeconds)
    }
}

/// Song form for a vocal that came first: an intro up to the first sung bar, 8-bar verse/chorus blocks, a short outro.
enum VocalForm {
    static func sections(leadBars: Int, lastSungBar: Int) -> [Section] {
        var out = [Section(name: "Intro", startBar: 1, bars: max(1, leadBars), kind: .intro)]
        var bar = max(1, leadBars) + 1
        let names: [(String, Section.Kind)] = [("Verse", .verse), ("Chorus", .chorus), ("Verse 2", .verse), ("Chorus 2", .chorus),
                                               ("Bridge", .verse), ("Chorus 3", .chorus), ("Verse 3", .verse), ("Chorus 4", .chorus)]
        var i = 0
        while bar <= lastSungBar {
            let left = lastSungBar - bar + 1
            var len = min(8, left)
            if (1..<4).contains(left - len) { len = left }   // fold a short tail into this block
            let (name, kind) = i < names.count ? names[i] : ("Part \(i + 1)", i % 2 == 0 ? .verse : .chorus)
            out.append(Section(name: name, startBar: bar, bars: len, kind: kind))
            bar += len; i += 1
        }
        out.append(Section(name: "Outro", startBar: bar, bars: 2, kind: .outro))
        return out
    }
}

// MARK: - Studio: guided session

extension Studio {
    var guide: GuideState? { song?.guide }

    private func setGuide(_ change: (inout GuideState) -> Void) {
        guard song?.guide != nil else { return }
        change(&song!.guide!)
    }

    /// Start screen → an empty session with just a vocal track (and a backing track when singing over a song).
    func startGuided(title: String, vibe: String, genre: Genre, source: GuideSource) {
        perform("Setting up a quiet booth") {
            let mode = source == .file ? "file" : source == .overSong ? "overSong" : "raw"
            let (songTitle, auto) = self.nameFor(title) { SongNamer.provisional(mode: mode, vibe: vibe, genre: genre, key: nil) }
            let name = Library.slug(songTitle)
            let folder = Library.root.appendingPathComponent(name)
            let file = try self.engine.createSession(in: folder, name: name, bpm: 120)
            self.step("session_new", "\(name) · no click yet")
            try await self.engine.open(file)
            let arrangement = Arrangement(key: MusicalKey(root: 9, minor: true), bpm: 120, genre: genre,
                                          sections: [Section(name: "Take", startBar: 1, bars: 64, kind: .verse)],
                                          drumStyle: genre.defaultDrums, kit: genre.defaultKit)
            var s = Song(title: songTitle, vibe: vibe, folder: folder.path, sessionName: name,
                         arrangement: arrangement, vocal: VocalSound.preset("Clean"))
            s.autoNamed = auto
            s.guide = GuideState(source: source)
            self.song = s
            self.steps = []
            if source == .overSong {
                let b = try await self.addTrack(.backing, audio: true, channels: 2)
                self.song?.lanes.append(Lane(role: .backing, trackId: b, sound: "Your backing track", levelDb: -3))
            }
            let v = try await self.addTrack(.vocal, audio: true)
            self.song?.lanes.append(Lane(role: .vocal, trackId: v, sound: source == .file ? "Your vocal file" : "Mic take", levelDb: 0))
            _ = try await self.mcp.call("session_save")
            self.save()
            self.screen = .guide
            await self.refreshTransport()
        }
    }

    // MARK: Capture

    /// Brings a file in: the singer's vocal, or the backing track they will sing over.
    func guideImport(_ url: URL, backing: Bool) {
        perform(backing ? "Bringing in your backing track" : "Bringing in your vocal") {
            guard let lane = self.song?.lane(backing ? .backing : .vocal) else { return }
            let r = try await self.mcp.dict("track_import_audio", ["id": lane.trackId, "path": url.path, "positionSample": 0])
            self.step("track_import_audio", "\(lane.role.trackName) · \(url.lastPathComponent)")
            let rid = r["regionId"] as? String
            if backing {
                self.setGuide { $0.backingFile = url.path }
                self.setLane(.backing) { $0.regionId = rid }
            } else {
                self.setGuide { $0.vocalFile = url.path }
                var takes = self.song?.takes ?? []
                takes.append(Take(number: takes.count + 1, regionId: rid, inKey: nil, note: url.lastPathComponent))
                self.song?.takes = takes
            }
            _ = try await self.mcp.call("session_save")
            self.save()
            // Left unnamed: the song takes the file's name ("dil_e_nadaan_vocal.m4a" → "Dil e Nadaan").
            self.improveName(backing ? SongNamer.fromBacking(url.path) : SongNamer.fromFile(url.path))
        }
    }

    /// The latest take on the vocal track: region id and its start/end in samples.
    func vocalRegion() async throws -> (id: String, start: Int, end: Int) {
        guard let rid = song?.takes.last?.regionId else { throw MCPError(message: "Record or bring in a vocal first") }
        let info = try await mcp.dict("region_get_info", ["regionId": rid])
        let start = (info["startSample"] as? Int) ?? Int((info["startSample"] as? Double) ?? 0)
        let end = (info["endSample"] as? Int) ?? Int((info["endSample"] as? Double) ?? 0)
        return (rid, start, end)
    }

    /// Listens to the take: renders it dry, then finds where the singing is, the tempo, the key and how in tune it is.
    func guideFinishCapture() {
        perform("Booth is listening to your take") {
            if self.song?.takes.isEmpty ?? true { await self.collectTakes() }
            guard var g = self.guide else { return }
            let region = try await self.vocalRegion()
            let folder = self.song!.folderURL.appendingPathComponent("Booth previews")
            try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)

            // What to analyse: a vocal file as-is, or the recorded take rendered on its own.
            var vocalURL: URL
            if let f = g.vocalFile, self.song?.takes.last?.note == URL(fileURLWithPath: f).lastPathComponent {
                vocalURL = URL(fileURLWithPath: f)
            } else {
                if let b = self.song?.lane(.backing) { _ = try await self.mcp.call("track_set_mute", ["id": b.trackId, "value": true]) }
                let r = try await self.atUnityMaster { try await self.mcp.dict("session_export", [
                    "format": "wav", "sampleFormat": "int16", "folder": folder.path, "name": "take",
                    "startSample": region.start, "endSample": region.end, "normalize": false,
                ]) }
                if let b = self.song?.lane(.backing) { _ = try await self.mcp.call("track_set_mute", ["id": b.trackId, "value": false]) }
                vocalURL = URL(fileURLWithPath: (r["path"] as? String) ?? folder.appendingPathComponent("take.wav").path)
                g.vocalFile = vocalURL.path
            }
            let rate = self.sampleRate
            var a = try await Task.detached { try VocalAnalyzer.analyze(vocalURL) }.value
            // Over a song, the backing track has the steadier beat.
            if let b = g.backingFile {
                let beat = try await Task.detached { try VocalAnalyzer.analyze(URL(fileURLWithPath: b)) }.value
                if !beat.tempos.isEmpty { a.tempos = beat.tempos }
                if !beat.keys.isEmpty { a.keys = beat.keys }   // the song's harmony decides the key
                g.backingSeconds = beat.duration
            }
            self.guideAnalysis = a
            g.analysis = a
            g.regionStart = Double(region.start) / max(rate, 1)
            g.finding = "I heard \(a.summary) About \(a.inTune)% of your notes land on the key."
            g.marks[GuideStep.capture.rawValue] = .accepted
            g.step = .cleanup
            self.song?.guide = g
            if let k = a.keys.first?.key {
                self.song?.arrangement.key = k
                // Sung raw with no name: "Voice sketch" becomes "Voice sketch in D minor" once Booth knows the key.
                if g.source == .raw, self.song?.title.hasPrefix("Voice sketch") == true { self.improveName("Voice sketch in \(k.longName)") }
            }
            self.song?.takes = (self.song?.takes ?? []).map { t in var t = t; if t.inKey == nil { t.inKey = a.inTune }; return t }
            self.step("analyse", a.summary)
            self.save()
        }
    }

    // MARK: Options per step

    func guideOptions(_ step: GuideStep) -> [GuideOption] {
        guard let s = song else { return [] }
        let a = guide?.analysis
        switch step {
        case .capture:
            return []
        case .cleanup:
            let quiet = (a?.peak ?? 1) < 0.3
            return [
                GuideOption(id: "raw", title: "Keep it raw", detail: "Exactly as you sang it."),
                GuideOption(id: "level", title: "Even out the level", detail: quiet ? "Your take is quiet. I'd bring it up to a healthy level." : "Brings the whole take to a healthy level.", pick: quiet),
                GuideOption(id: "rumble", title: "Level + cut the rumble", detail: "Also filters out low hum and mic thumps below 90 Hz.", pick: !quiet),
            ]
        case .sound:
            let pickName: String = {
                switch s.arrangement.genre {
                case .lofi: return "Lo-fi intimate"
                case .ballad: return "Big Room"
                case .rnb, .afrobeats: return "Pop shine"
                case .acoustic: return "Warm"
                }
            }()
            return VocalSound.presets.map { p in
                GuideOption(id: p.name, title: p.name, detail: VocalSound.blurb(p.name), pick: p.name == pickName)
            } + [GuideOption(id: "dry", title: "No effects", detail: "Your dry voice, nothing added.")]
        case .tempo:
            var out: [GuideOption] = []
            for (i, t) in (a?.tempos ?? []).enumerated() where i == 0 || t.confidence > 0.08 {
                out.append(GuideOption(id: "t:\(t.bpm)", title: "\(Int(t.bpm.rounded())) BPM",
                                       detail: i == 0 ? "Best match for how you phrase. Listen with the click." : "Another feel that fits (\(Int(t.confidence * 100))% as strong).",
                                       pick: i == 0))
            }
            if let best = a?.tempos.first {
                if best.bpm < 80, !out.contains(where: { abs((Double($0.id.dropFirst(2)) ?? 0) - best.bpm * 2) < 3 }) {
                    out.append(GuideOption(id: "t:\(best.bpm * 2)", title: "\(Int((best.bpm * 2).rounded())) BPM", detail: "Double time: twice as many beats."))
                }
                if best.bpm > 130, !out.contains(where: { abs((Double($0.id.dropFirst(2)) ?? 0) - best.bpm / 2) < 3 }) {
                    out.append(GuideOption(id: "t:\(best.bpm / 2)", title: "\(Int((best.bpm / 2).rounded())) BPM", detail: "Half time: a slower, wider feel."))
                }
            }
            if out.isEmpty {
                out.append(GuideOption(id: "t:\(Double(s.arrangement.genre.defaultBPM))", title: "\(s.arrangement.genre.defaultBPM) BPM",
                                       detail: "I couldn't hear a steady beat, so this is a \(s.arrangement.genre.rawValue.lowercased()) default.", pick: true))
            }
            return out
        case .chords:
            guard let a, let first = a.keys.first?.key else { return [] }
            var out: [GuideOption] = []
            let second = a.keys.dropFirst().first?.key
            for (k, style, pick) in [(first, ChordFinder.Style.follow, true), (first, .simple, false), (first, .rich, false)]
                + (second.map { [($0, ChordFinder.Style.follow, false)] } ?? []) {
                let chords = suggestedChords(key: k, style: style)
                let names = compactNames(chords, key: k)
                let label: String
                switch style {
                case .follow: label = k == first ? "Follows your melody" : "Follows your melody in \(k.longName)"
                case .simple: label = "Simple and open"
                case .rich: label = "Richer, with 7ths"
                }
                out.append(GuideOption(id: "c:\(k.root):\(k.minor ? 1 : 0):\(style.rawValue)", title: label,
                                       detail: "\(k.longName) · \(names)", pick: pick))
            }
            return out
        case .band:
            var out = [GuideOption(id: "keys", title: "Just keys", detail: "Piano chords under your voice. Nothing else.")]
            for g in Genre.allCases {
                out.append(GuideOption(id: "g:\(g.rawValue)", title: "\(g.rawValue) band",
                                       detail: "\(g.keysSound), bass and a \(g.defaultKit.name.lowercased()) (\(g.defaultDrums.rawValue.lowercased())).",
                                       pick: g == s.arrangement.genre))
            }
            out.append(GuideOption(id: "full", title: "Full band + strings", detail: "Your genre's band with a string pad on the choruses."))
            return out
        case .mix:
            return [
                GuideOption(id: "forward", title: "Vocal up front", detail: "Your voice clearly on top, band a step back.", pick: true),
                GuideOption(id: "balanced", title: "Balanced", detail: "Voice and band at equal weight."),
                GuideOption(id: "tucked", title: "Tucked in", detail: "Voice sits inside the band, like a lo-fi record."),
            ]
        case .master:
            return [
                GuideOption(id: "gentle", title: "Gentle polish", detail: "Light glue, peaks at −1 dB. Keeps your dynamics.", pick: true),
                GuideOption(id: "loud", title: "Loud and punchy", detail: "Firmer compression for streaming playlists."),
                GuideOption(id: "warm", title: "Soft and warm", detail: "Barely touched, a little quieter, very natural."),
            ]
        }
    }

    private func compactNames(_ chords: [Chord], key: MusicalKey) -> String {
        var names: [String] = []
        for c in chords.prefix(48) {
            let n = c.name(in: key)
            if names.last != n { names.append(n) }
            if names.count == 6 { break }
        }
        return names.joined(separator: " → ")
    }

    // MARK: Grid

    /// Bars per chord fit: where each song bar starts in the analysed file.
    func suggestedChords(key: MusicalKey, style: ChordFinder.Style) -> [Chord] {
        guard let a = guideAnalysis ?? guide?.analysis, let s = song else { return [] }
        let bar = s.arrangement.barSeconds
        let offset = guide?.regionStart ?? 0
        let profiles = ChordFinder.barProfiles(a, bars: s.arrangement.totalBars, barStart: { Double($0) * bar - offset }, barSeconds: bar)
        return ChordFinder.chords(profiles, key: key, style: style)
    }

    /// Sets the tempo and slides the take so a sung beat lands on a bar line, with at least one bar of lead-in.
    func alignTake(bpm: Double) async throws {
        guard var g = guide, let a = guideAnalysis ?? g.analysis else { return }
        let guess = a.tempos.min { abs($0.bpm - bpm) < abs($1.bpm - bpm) }
        let beat = 60 / bpm
        let barLen = 4 * beat
        // a beat of the grid near where the singing starts (in file seconds)
        var phase = guess?.firstBeat ?? a.voiceStart
        if let gb = guess?.bpm, abs(gb - bpm) / bpm > 0.05 { phase = a.voiceStart }   // half/double time: anchor on the voice
        let k = ((a.voiceStart - phase) / beat).rounded()   // the grid beat nearest the first sung note
        let firstBeat = max(0, phase + k * beat)
        // a free vocal gets at least one bar of lead-in; over a backing track keep the song where it is
        let minBars: Double = g.source == .overSong ? 0 : 1
        let target = barLen * max(minBars, (firstBeat / barLen).rounded(.up))
        let newStart = target - firstBeat
        let sr = max(sampleRate, 1)

        _ = try await mcp.call("session_set_tempo", ["bpm": bpm])
        step("session_set_tempo", String(format: "%.1f BPM", bpm))
        let region = try await vocalRegion()
        _ = try await mcp.call("region_move_to_sample", ["regionId": region.id, "sample": Int(newStart * sr)])
        if let b = song?.lane(.backing)?.regionId {
            _ = try await mcp.call("region_move_to_sample", ["regionId": b, "sample": Int(newStart * sr)])
        }
        step("region_move", "Vocal · first sung beat on a bar line")
        g.regionStart = newStart
        let lead = max(1, Int((target / barLen).rounded()))
        g.leadBars = lead
        let end = max(a.voiceEnd, g.backingSeconds ?? 0)    // over a song, the song sets the length
        let lastSung = Int(((newStart + end) / barLen).rounded(.up))
        song?.guide = g
        song?.arrangement.tempo = bpm
        song?.arrangement.bpm = Int(bpm.rounded())
        song?.arrangement.sections = VocalForm.sections(leadBars: lead, lastSungBar: max(lead + 1, lastSung))
        try await replaceLane(.click, Arranger.click(song!.arrangement), drum: true, sound: "Click", level: -8)
    }

    /// A MIDI lane whose region must match a new song length: drop its region and write a fresh one.
    func replaceLane(_ role: LaneRole, _ events: [NoteEvent], drum: Bool, sound: String, level: Double) async throws {
        guard let a = song?.arrangement else { return }
        if let lane = song?.lane(role) {
            if let rid = lane.regionId { _ = try? await mcp.call("region_remove", ["regionId": rid]) }
            let rid = try await newRegion(trackId: lane.trackId, name: role.trackName, events: events, bars: a.totalBars, drum: drum)
            setLane(role) { $0.regionId = rid }
            step("midi_note_import", "\(role.trackName) · \(events.count) notes")
        } else {
            try await addMidiLane(role, sound: sound, events: events, drum: drum, level: level)
        }
    }

    func setMute(_ role: LaneRole, _ muted: Bool) async throws {
        guard let lane = song?.lane(role), lane.muted != muted else { return }
        _ = try await mcp.call("track_set_mute", ["id": lane.trackId, "value": muted])
        setLane(role) { $0.muted = muted }
    }

    // MARK: Apply an option

    func guideApply(_ st: GuideStep, _ option: String) async throws {
        switch st {
        case .capture:
            break
        case .cleanup:
            let region = try await vocalRegion()
            if option == "raw" {
                _ = try await mcp.call("region_set_gain_db", ["regionId": region.id, "db": 0])
            } else {
                _ = try await mcp.call("region_normalize", ["regionId": region.id, "targetDb": -3])
                step("region_normalize", "Vocal · −3 dB peak")
            }
            try await setRumbleFilter(option == "rumble")
        case .sound:
            if option == "dry" {
                try await setVocalChainEnabled(false)
            } else {
                song?.vocal = VocalSound.preset(option)
                try await applyVocalChain()
            }
        case .tempo:
            if let bpm = Double(option.dropFirst(2)) {
                try await alignTake(bpm: bpm)
                try await setMute(.click, false)
            }
        case .chords:
            let parts = option.split(separator: ":")
            guard parts.count == 4, let root = Int(parts[1]), let style = ChordFinder.Style(rawValue: String(parts[3])) else { return }
            let key = MusicalKey(root: root, minor: parts[2] == "1")
            song?.arrangement.key = key
            song?.arrangement.customChords = suggestedChords(key: key, style: style)
            try await replaceLane(.keys, Arranger.keys(song!.arrangement), drum: false, sound: song!.arrangement.genre.keysSound, level: -6)
            try await setMute(.keys, false)
            try await setMute(.click, true)
        case .band:
            var a = song!.arrangement
            if option.hasPrefix("g:"), let g = Genre(rawValue: String(option.dropFirst(2))) {
                a.genre = g; a.drumStyle = g.defaultDrums; a.kit = g.defaultKit; a.strings = false
            } else if option == "full" {
                a.strings = true
            } else if option == "keys" {
                a.strings = false
            }
            song?.arrangement = a
            let band = option != "keys"
            if band {
                try await replaceLane(.bass, Arranger.bass(a), drum: false, sound: "Warm sub", level: -7)
                try await replaceLane(.drums, Arranger.drums(a), drum: true, sound: a.kit.name, level: -5)
                try await setKit(a.kit)
            }
            try await replaceLane(.keys, Arranger.keys(a), drum: false, sound: a.genre.keysSound, level: -6)
            if a.strings { try await replaceLane(.pad, Arranger.pad(a), drum: false, sound: "Soft strings", level: -12) }
            try await setMute(.bass, !band)
            try await setMute(.drums, !band)
            try await setMute(.pad, !a.strings)
            try await setMute(.click, true)
        case .mix:
            let levels: [LaneRole: Double]
            switch option {
            case "balanced": levels = [.vocal: 0, .keys: -6, .bass: -7, .drums: -5, .pad: -12, .backing: -3]
            case "tucked": levels = [.vocal: -3, .keys: -5, .bass: -6, .drums: -6, .pad: -11, .backing: -2]
            default: levels = [.vocal: 1, .keys: -8, .bass: -9, .drums: -7, .pad: -14, .backing: -5]
            }
            for (role, db) in levels { if song?.lane(role) != nil { setLevel(role, db: db) } }
            step("track_set_fader", "Mix · \(option)")
        case .master:
            try await setMasterBus(option)
        }
        setGuide { $0.applied[st.rawValue] = option }
    }

    /// The default when a step is skipped: leave that part of the track out.
    func guideSkipDefault(_ st: GuideStep) async throws {
        switch st {
        case .cleanup: try await guideApply(.cleanup, "raw")
        case .sound: try await guideApply(.sound, "dry")
        case .chords: try await setMute(.keys, true)
        case .band:
            for r in [LaneRole.bass, .drums, .pad] { try await setMute(r, true) }
        case .mix: try await guideApply(.mix, "balanced")
        case .master: try await setMasterBus("none")
        default: break
        }
    }

    // MARK: Plugins the guide manages

    static let rumbleFilter = "ACE High/Low Pass Filter"

    func vocalPlugins() async throws -> [String] {
        guard let v = song?.lane(.vocal) else { return [] }
        let info = try await mcp.dict("track_get_info", ["id": v.trackId])
        return ((info["plugins"] as? [[String: Any]]) ?? []).compactMap { $0["name"] as? String }
    }

    func setRumbleFilter(_ on: Bool) async throws {
        guard let v = song?.lane(.vocal) else { return }
        let has = try await vocalPlugins().first == Studio.rumbleFilter
        if on, !has {
            let r = try await mcp.dict("plugin_list_available", ["search": "High/Low Pass"])
            guard let id = ((r["plugins"] as? [[String: Any]]) ?? []).first(where: { ($0["name"] as? String) == Studio.rumbleFilter })?["pluginId"] as? String else { return }
            _ = try await mcp.call("plugin_add_by_plugin_id", ["id": v.trackId, "pluginId": id, "position": 0])
            for (c, val) in [(0, 1.0), (1, 90.0), (3, 0.0)] {
                _ = try await mcp.call("plugin_set_parameter_by_control_value", ["id": v.trackId, "pluginIndex": 0, "controlId": c, "value": val])
            }
            step("plugin_add", "Vocal · rumble filter at 90 Hz")
        } else if !on, has {
            _ = try await mcp.call("plugin_remove", ["id": v.trackId, "pluginIndex": 0])
        }
    }

    func setVocalChainEnabled(_ on: Bool) async throws {
        guard let v = song?.lane(.vocal) else { return }
        try await ensureVocalChain(v.trackId)
        let offset = try await vocalChainOffset()
        for i in 0..<4 { _ = try await mcp.call("plugin_set_enabled", ["id": v.trackId, "pluginIndex": i + offset, "enabled": on]) }
        step("plugin_set_enabled", on ? "Vocal effects on" : "Vocal effects off (dry)")
    }

    func setMasterBus(_ option: String) async throws {
        let tracks = try await mcp.dict("tracks_list")
        guard let master = ((tracks["tracks"] as? [[String: Any]]) ?? []).first(where: { ($0["name"] as? String) == "Master" })?["id"] as? String else { return }
        let info = try await mcp.dict("track_get_info", ["id": master])
        let has = ((info["plugins"] as? [[String: Any]]) ?? []).contains { ($0["name"] as? String)?.hasPrefix("ACE Compressor") == true }
        if option == "none" {
            if has { _ = try await mcp.call("plugin_set_enabled", ["id": master, "pluginIndex": 0, "enabled": false]) }
            return
        }
        if !has {
            _ = try await mcp.call("plugin_add_by_plugin_id", ["id": master, "pluginId": "lv2:urn:ardour:a-comp#stereo", "position": 0])
        }
        _ = try await mcp.call("plugin_set_enabled", ["id": master, "pluginIndex": 0, "enabled": true])
        let settings: [(Int, Double)]
        switch option {
        case "loud": settings = [(0, 10), (1, 120), (3, 4), (4, -22), (5, 7)]
        case "warm": settings = [(0, 30), (1, 300), (3, 1.5), (4, -12), (5, 1.5)]
        default: settings = [(0, 20), (1, 200), (3, 2), (4, -16), (5, 3)]
        }
        for (c, v) in settings {
            _ = try await mcp.call("plugin_set_parameter_by_control_value", ["id": master, "pluginIndex": 0, "controlId": c, "value": v])
        }
        song?.masterStyle = option
        step("plugin_set_parameter", "Master · \(option)")
    }

    // MARK: Preview, accept, skip

    /// About 20 seconds around where the singing starts, rendered with everything applied so far.
    private func previewRange() -> (Int, Int) {
        let sr = max(sampleRate, 1)
        let a = guide?.analysis
        let start = max(0, (guide?.regionStart ?? 0) + (a?.voiceStart ?? 0) - 2)
        let end = start + 22
        return (Int(start * sr), Int(end * sr))
    }

    func guidePreview(_ option: String) {
        guard let g = guide else { return }
        let st = g.step
        perform("Rendering a preview") {
            try await self.guideApply(st, option)
            let folder = self.song!.folderURL.appendingPathComponent("Booth previews/guide")
            try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
            let (s, e) = self.previewRange()
            let name = "\(st.rawValue)-\(option)".replacingOccurrences(of: "[^A-Za-z0-9.-]", with: "_", options: .regularExpression)
            let r = try await self.atUnityMaster { try await self.mcp.dict("session_export", [
                "format": "wav", "sampleFormat": "int16", "folder": folder.path, "name": name,
                "startSample": s, "endSample": e, "normalize": st != .master, "normalizeTargetDb": -1,
            ]) }
            let path = (r["path"] as? String) ?? folder.appendingPathComponent("\(name).wav").path
            let title = self.guideOptions(st).first { $0.id == option }?.title ?? option
            self.step("session_export", "preview · \(title)")
            self.playPreview(URL(fileURLWithPath: path), id: option)
            self.save()
        }
    }

    func playPreview(_ url: URL, id: String) {
        previewPlayer?.stop()
        previewPlayer = try? AVAudioPlayer(contentsOf: url)
        previewPlayer?.play()
        previewing = id
        let length = previewPlayer?.duration ?? 0
        Task { [weak self] in
            try? await Task.sleep(nanoseconds: UInt64((length + 0.2) * 1_000_000_000))
            if self?.previewing == id, self?.previewPlayer?.isPlaying == false { self?.previewing = nil }
        }
    }

    func stopPreview() {
        previewPlayer?.stop()
        previewing = nil
    }

    func guideAccept(_ option: String) {
        guard let g = guide else { return }
        let st = g.step
        stopPreview()
        perform("Locking it in") {
            if self.guide?.applied[st.rawValue] != option { try await self.guideApply(st, option) }
            self.setGuide { $0.marks[st.rawValue] = .accepted }
            try await self.afterStep(st)
        }
    }

    func guideSkip() {
        guard let g = guide, g.step.skippable else { return }
        let st = g.step
        stopPreview()
        perform("Skipping \(st.title.lowercased())") {
            try await self.guideSkipDefault(st)
            self.setGuide { $0.marks[st.rawValue] = .skipped; $0.applied[st.rawValue] = "skip" }
            if st == .tempo {
                // no grid: no chords or band either, it stays a vocal-only track
                self.setGuide { $0.marks[GuideStep.chords.rawValue] = .skipped; $0.marks[GuideStep.band.rawValue] = .skipped }
                // just a voice: nothing to balance it against
                if self.guide?.source != .overSong { self.setGuide { $0.marks[GuideStep.mix.rawValue] = .skipped } }
            }
            try await self.afterStep(st)
        }
    }

    private func afterStep(_ st: GuideStep) async throws {
        switch st {
        case .tempo:
            try await setMute(.click, true)
            if guide?.mark(.tempo) == .accepted {
                if let a = song?.arrangement {
                    for s in a.sections { _ = try? await mcp.call("markers_add", ["name": s.name, "type": "section", "bar": s.startBar, "beat": 1]) }
                    step("markers_add", a.sections.map(\.name).joined(separator: " · "))
                }
            }
        case .band:
            song?.bandBuilt = true
            try await commitVersion(label: "first band")
        case .master:
            try await finishGuide()
            return
        default:
            break
        }
        // next step that isn't already settled
        var next = st.next
        while let n = next, guide?.mark(n) != .todo { next = n.next }
        if let n = next { setGuide { $0.step = n } } else { try await finishGuide() }
        _ = try await mcp.call("session_save")
        save()
    }

    /// Every requirement is met (accepted or skipped): export the final track and open the studio.
    private func finishGuide() async throws {
        setGuide { $0.finished = true }
        if song?.guide?.mark(.tempo) == .skipped, let g = guide, let a = g.analysis {
            // no grid: export exactly the take
            let bar = song!.arrangement.barSeconds
            let bars = Int((((g.regionStart ?? 0) + max(a.duration, g.backingSeconds ?? 0)) / bar).rounded(.up)) + 1
            song?.arrangement.sections = [Section(name: "Take", startBar: 1, bars: bars, kind: .verse)]
        }
        song?.bandBuilt = true
        try await commitVersion(label: "finished")
        try await exportFinal()
        screen = .studio
    }
}

extension VocalSound {
    static func blurb(_ name: String) -> String {
        switch name {
        case "Clean": return "Natural and clear, a light touch."
        case "Warm": return "Rounder and closer, softer highs."
        case "Radio": return "Bright and squeezed, cuts through."
        case "Big Room": return "A long, lush reverb for ballads."
        case "Pop shine": return "Polished and airy with a quarter-note echo."
        case "Lo-fi intimate": return "Dark and close, a small room."
        default: return ""
        }
    }
}
