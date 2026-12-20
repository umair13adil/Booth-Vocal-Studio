import AVFoundation
import Foundation

/// The Jam screen's model: runs a JamEngine and publishes what the band is doing.
@MainActor
final class JamSession: ObservableObject {
    @Published var setup = JamSetup()
    @Published var running = false
    @Published var bars: [JamBar] = []           // bars played so far (live), or the whole jam once stopped
    @Published var keyLocked = false
    @Published var pitches: [Double?] = []
    @Published var level: Double = 0
    @Published var muted: Set<JamPart> = []
    @Published var hold = false
    @Published var error: String?
    @Published var denied = false
    /// The kept range after the jam (1-based start bar, length in bars).
    @Published var selection: (start: Int, length: Int) = (1, 8)
    @Published var finished: JamTake?

    private var engine: JamEngine?
    static let pitchCapacity = 160

    var currentBar: JamBar? { bars.last }
    var key: MusicalKey? { bars.last?.key ?? setup.key }

    // MARK: Start / stop

    func start() {
        guard !running else { return }
        switch AVCaptureDevice.authorizationStatus(for: .audio) {
        case .authorized: begin()
        case .notDetermined:
            AVCaptureDevice.requestAccess(for: .audio) { ok in
                Task { @MainActor in if ok { self.begin() } else { self.denied = true } }
            }
        default: denied = true
        }
    }

    private func begin() {
        error = nil; finished = nil; bars = []; pitches = []; hold = false
        let folder = Library.root.appendingPathComponent(".jams", isDirectory: true)
        try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        let stamp = ISO8601DateFormatter().string(from: Date()).replacingOccurrences(of: ":", with: "-")
        let e = JamEngine(setup: setup, recordTo: folder.appendingPathComponent("jam \(stamp).caf"))
        e.onFrame = { [weak self] f in Task { @MainActor in self?.push(f) } }
        e.onBar = { [weak self] snap in Task { @MainActor in self?.bars.append(snap.bar); self?.keyLocked = snap.keyLocked } }
        for p in muted { e.setMuted(p, true) }
        do {
            try e.start()
            engine = e
            running = true
            keyLocked = setup.key != nil
        } catch {
            self.error = error.localizedDescription
        }
    }

    func stop() {
        guard let e = engine, running else { return }
        e.stop()
        running = false
        // the last bar was only planned: keep the bars the singer actually heard to the end
        var played = e.bars
        if played.count > 1 { played.removeLast() }
        bars = played
        engine = nil
        guard played.contains(where: { $0.chord != nil }) else {
            error = "Sing a little longer so Booth can find your key."
            return
        }
        finished = JamTake(setup: setup, bars: played, vocalFile: e.vocalURL.path, vocalLead: e.vocalLead)
        let length = played.count >= 16 ? 16 : max(1, min(8, played.count))
        selection = (JamReview.bestWindow(played, length: length), length)
    }

    private func push(_ f: JamFrame) {
        level = min(1, f.rms * 8)
        pitches.append(f.midi)
        if pitches.count > JamSession.pitchCapacity { pitches.removeFirst(pitches.count - JamSession.pitchCapacity) }
    }

    // MARK: Performance taps

    func toggleMute(_ p: JamPart) {
        if muted.contains(p) { muted.remove(p) } else { muted.insert(p) }
        engine?.setMuted(p, muted.contains(p))
    }
    func toggleHold() { hold.toggle(); engine?.setHold(hold) }
    func build() { engine?.build() }
    func drop() { engine?.drop() }
    func lockKey() { engine?.lockKey(); keyLocked = true }

    func setLength(_ n: Int) {
        guard let t = finished else { return }
        let len = min(n, t.bars.count)
        selection = (JamReview.bestWindow(t.bars, length: len), len)
    }
}

/// A finished jam, ready to keep as a song.
struct JamTake: Equatable {
    var setup: JamSetup
    var bars: [JamBar]
    var vocalFile: String
    var vocalLead: Double     // seconds of audio in the file before bar 1, beat 1

    var key: MusicalKey? { bars.last(where: { $0.chord != nil })?.key }

    /// Notes of one part over a range of bars, renumbered so the range starts at bar 1.
    func events(_ p: JamPart, start: Int, length: Int) -> [NoteEvent] {
        bars.filter { $0.bar >= start && $0.bar < start + length }.flatMap { b in
            b.notes(p).map { $0.event(bar: b.bar - start + 1) }
        }
    }

    /// Writes the vocal for the kept bars to a WAV that starts exactly on bar 1.
    func writeVocal(start: Int, length: Int, to url: URL) throws {
        let src = try AVAudioFile(forReading: URL(fileURLWithPath: vocalFile))
        let fmt = src.processingFormat
        let rate = fmt.sampleRate
        let from = AVAudioFramePosition(max(0, (vocalLead + Double(start - 1) * setup.barSeconds) * rate))
        let frames = AVAudioFrameCount(Double(length) * setup.barSeconds * rate)
        let settings: [String: Any] = [AVFormatIDKey: kAudioFormatLinearPCM, AVSampleRateKey: rate,
                                       AVNumberOfChannelsKey: 1, AVLinearPCMBitDepthKey: 24,
                                       AVLinearPCMIsFloatKey: false, AVLinearPCMIsBigEndianKey: false]
        try? FileManager.default.removeItem(at: url)
        let out = try AVAudioFile(forWriting: url, settings: settings, commonFormat: .pcmFormatFloat32, interleaved: false)
        guard let mono = AVAudioFormat(standardFormatWithSampleRate: rate, channels: 1),
              let buf = AVAudioPCMBuffer(pcmFormat: fmt, frameCapacity: 8192),
              let one = AVAudioPCMBuffer(pcmFormat: mono, frameCapacity: 8192) else { return }
        guard from < src.length else { return }
        src.framePosition = from
        var left = frames
        while left > 0 {
            try src.read(into: buf, frameCount: min(8192, left))
            let n = buf.frameLength
            if n == 0 { break }
            if let s = buf.floatChannelData?[0], let d = one.floatChannelData?[0] {
                for i in 0..<Int(n) { d[i] = s[i] }
            }
            one.frameLength = n
            try out.write(from: one)
            left -= min(left, n)
        }
    }
}

// MARK: - Studio: keep a jam as a song

extension Studio {
    /// The kept bars become a normal Booth song: an Ardour session with the band's exact notes and the vocal.
    func keepJam(_ take: JamTake, start: Int, length: Int, title: String) {
        guard let key = take.key else { return }
        perform("Turning your jam into a song") {
            let setup = take.setup
            let (songTitle, auto) = self.nameFor(title) { "Jam in \(key.longName)" }
            let name = Library.slug(songTitle)
            let folder = Library.root.appendingPathComponent(name)
            let file = try self.engine.createSession(in: folder, name: name, bpm: setup.bpm)
            self.step("session_new", "\(name) · \(setup.bpm) BPM")
            try await self.engine.open(file)

            let kept = take.bars.filter { $0.bar >= start && $0.bar < start + length }
            var a = Arrangement(key: key, bpm: setup.bpm, genre: setup.genre,
                                sections: JamReview.sections(kept[...]),
                                drumStyle: setup.drumStyle, kit: setup.kit)
            a.customChords = kept.map { $0.chord ?? Chord(degree: 0, quality: key.minor ? .min : .maj) }
            a.strings = kept.contains { !$0.notes(.pad).isEmpty }
            var s = Song(title: songTitle, vibe: "Live jam in \(key.longName)", folder: folder.path,
                         sessionName: name, arrangement: a, vocal: VocalSound.preset(setup.genre == .lofi ? "Lo-fi intimate" : "Clean"))
            s.autoNamed = auto
            self.song = s
            self.steps = []
            try await self.addMarkers()

            // the vocal, cut to the kept bars so it starts on bar 1
            let vocalWav = folder.appendingPathComponent("Jam vocal.wav")
            try take.writeVocal(start: start, length: length, to: vocalWav)
            let v = try await self.addTrack(.vocal, audio: true)
            self.song?.lanes.append(Lane(role: .vocal, trackId: v, sound: "Jam take", levelDb: 0))
            let r = try await self.mcp.dict("track_import_audio", ["id": v, "path": vocalWav.path, "positionSample": 0])
            self.step("track_import_audio", "Vocal · Jam vocal.wav")
            self.song?.takes = [Take(number: 1, regionId: r["regionId"] as? String,
                                     inKey: Int((kept.map(\.sung.inKey).reduce(0, +) / Double(max(1, kept.count)) * 100).rounded()),
                                     note: "Live jam")]

            // the band, note for note as it played
            try await self.addMidiLane(.keys, sound: setup.genre.keysSound, events: take.events(.keys, start: start, length: length), drum: false, level: -6)
            try await self.addMidiLane(.bass, sound: "Warm sub", events: take.events(.bass, start: start, length: length), drum: false, level: -7)
            try await self.addMidiLane(.drums, sound: setup.kit.name, events: take.events(.drums, start: start, length: length), drum: true, level: -5)
            let pad = take.events(.pad, start: start, length: length)
            if !pad.isEmpty { try await self.addMidiLane(.pad, sound: "Soft strings", events: pad, drum: false, level: -12) }
            try await self.applyVocalChain()
            self.song?.bandBuilt = true
            try await self.commitVersion(label: "live jam")
            self.lastSummary = "Kept \(length) bars of your jam in \(key.longName): your vocal plus every note the band played."
            self.screen = .studio
            await self.refreshTransport()
        }
    }
}

// MARK: - Offline jam (tests and scripted checks)

enum JamSimulator {
    /// Runs a recorded vocal through the band's brain as if it were sung live, bar by bar.
    /// The vocal is taken to start on bar 1, beat 1.
    static func run(samples x: [Float], rate: Double, setup: JamSetup) -> [JamBar] {
        let brain = JamBrain(setup: setup)
        let window = 1024, hop = Int(rate * 0.04)
        let barFrames = Int(setup.barSeconds * rate)
        var bars: [JamBar] = [brain.nextBar()]
        var pos = 0
        var nextBar = barFrames
        while pos + window <= x.count {
            let chunk = Array(x[pos..<(pos + window)])
            let rms = sqrt(chunk.reduce(0) { $0 + Double($1 * $1) } / Double(window))
            let f = rms > 0.01 ? PitchDetector.frequency(chunk, sampleRate: rate) : nil
            brain.hear(JamFrame(midi: f.map { 69 + 12 * log2($0 / 440) }, rms: rms))
            pos += hop
            if pos >= nextBar { bars.append(brain.nextBar()); nextBar += barFrames }
        }
        _ = brain.nextBar()   // close the last bar's stats
        return Array(brain.bars.prefix(bars.count))
    }

    static func take(vocal url: URL, setup: JamSetup) throws -> JamTake {
        let x = try VocalAnalyzer.load(url)
        let bars = run(samples: x, rate: VocalAnalyzer.rate, setup: setup)
        return JamTake(setup: setup, bars: bars, vocalFile: url.path, vocalLead: 0)
    }
}
