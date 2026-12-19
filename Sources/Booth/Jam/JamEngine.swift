import AVFoundation
import Foundation
import QuartzCore

/// The live band: four samplers playing Apple's built-in General MIDI sounds, a bar clock, and the mic.
/// Runs entirely inside Booth so the band can react within a bar (Ardour over MCP and FL Studio can't play live).
final class JamEngine {
    struct Snapshot {
        var bar: JamBar
        var keyLocked: Bool
    }

    let setup: JamSetup
    private let engine = AVAudioEngine()
    private var samplers: [JamPart: AVAudioUnitSampler] = [:]
    private let brain: JamBrain
    private let lock = NSLock()

    private var clock: Thread?
    private var running = false
    private var muted: Set<JamPart> = []
    private(set) var startTime: CFTimeInterval = 0       // CACurrentMediaTime of bar 1, beat 1
    private var queue: [(time: CFTimeInterval, part: JamPart, note: UInt8, velocity: UInt8)] = []   // velocity 0 = off

    // recording
    private var file: AVAudioFile?
    private var firstBufferHost: UInt64?
    private(set) var vocalURL: URL
    private(set) var inputLatency: Double = 0
    private(set) var outputLatency: Double = 0

    var onFrame: ((JamFrame) -> Void)?
    var onBar: ((Snapshot) -> Void)?

    static let soundBank = URL(fileURLWithPath: "/System/Library/Components/CoreAudio.component/Contents/Resources/gs_instruments.dls")

    init(setup: JamSetup, recordTo url: URL) {
        self.setup = setup
        self.brain = JamBrain(setup: setup)
        self.vocalURL = url
        for p in JamPart.allCases {
            let s = AVAudioUnitSampler()
            engine.attach(s)
            engine.connect(s, to: engine.mainMixerNode, format: nil)
            samplers[p] = s
        }
        samplers[.pad]?.volume = 0.55
        samplers[.keys]?.volume = 0.8
        samplers[.bass]?.volume = 0.9
    }

    /// GM programs (0-based) per genre; the drum kit comes from the GS percussion bank.
    static func program(_ p: JamPart, _ g: Genre) -> UInt8 {
        switch p {
        case .keys:
            switch g { case .lofi, .rnb: return 4; case .acoustic: return 24; case .ballad: return 0; case .afrobeats: return 5 }
        case .bass:
            switch g { case .lofi: return 32; case .acoustic, .ballad: return 33; case .rnb, .afrobeats: return 38 }
        case .pad:
            return g == .ballad || g == .acoustic ? 48 : 89
        case .drums:
            switch g { case .acoustic: return 40; case .rnb, .afrobeats: return 25; default: return 0 }
        }
    }

    private func loadSounds() {
        guard FileManager.default.fileExists(atPath: JamEngine.soundBank.path) else { return }
        for (p, s) in samplers {
            let drum = p == .drums
            let msb = UInt8(drum ? kAUSampler_DefaultPercussionBankMSB : kAUSampler_DefaultMelodicBankMSB)
            do {
                try s.loadSoundBankInstrument(at: JamEngine.soundBank, program: JamEngine.program(p, setup.genre),
                                              bankMSB: msb, bankLSB: UInt8(kAUSampler_DefaultBankLSB))
            } catch {
                // the bank may not hold that kit or patch: fall back to the first one
                try? s.loadSoundBankInstrument(at: JamEngine.soundBank, program: 0, bankMSB: msb, bankLSB: UInt8(kAUSampler_DefaultBankLSB))
            }
        }
    }

    // MARK: Start / stop

    func start() throws {
        loadSounds()
        let input = engine.inputNode
        let format = input.outputFormat(forBus: 0)
        guard format.sampleRate > 0 else { throw MCPError(message: "Booth can't hear a microphone. Check Sound settings.") }
        let rate = format.sampleRate
        try? FileManager.default.removeItem(at: vocalURL)
        file = try AVAudioFile(forWriting: vocalURL, settings: format.settings)
        input.installTap(onBus: 0, bufferSize: 2048, format: format) { [weak self] buffer, when in
            guard let self, let ch = buffer.floatChannelData?[0] else { return }
            if self.firstBufferHost == nil { self.firstBufferHost = when.hostTime }
            try? self.file?.write(from: buffer)
            let n = Int(buffer.frameLength)
            let samples = Array(UnsafeBufferPointer(start: ch, count: n))
            let rms = sqrt(samples.reduce(0) { $0 + Double($1 * $1) } / Double(max(n, 1)))
            let f = rms > 0.01 ? PitchDetector.frequency(samples, sampleRate: rate) : nil
            let frame = JamFrame(midi: f.map { 69 + 12 * log2($0 / 440) }, rms: rms)
            self.lock.lock(); self.brain.hear(frame); self.lock.unlock()
            self.onFrame?(frame)
        }
        engine.prepare()
        try engine.start()
        inputLatency = input.presentationLatency
        outputLatency = engine.outputNode.presentationLatency
        startTime = CACurrentMediaTime() + 0.4
        running = true
        let t = Thread { [weak self] in self?.run() }
        t.qualityOfService = .userInteractive
        t.name = "Booth jam clock"
        clock = t
        t.start()
    }

    func stop() {
        lock.lock(); running = false; lock.unlock()
        engine.inputNode.removeTap(onBus: 0)
        for (_, s) in samplers { for n in 0..<128 { s.stopNote(UInt8(n), onChannel: 0) } }
        engine.stop()
        file = nil
    }

    /// Seconds of recorded audio before beat 1 of bar 1, as the singer heard it.
    /// The singer sings to what they hear (output latency) and the mic adds input latency.
    var vocalLead: Double {
        guard let h = firstBufferHost else { return 0 }
        let first = AVAudioTime.seconds(forHostTime: h)
        let beat1 = startTime   // CACurrentMediaTime shares the host clock
        return (beat1 - first) + inputLatency + outputLatency
    }

    var bars: [JamBar] { lock.lock(); defer { lock.unlock() }; return brain.bars }

    // MARK: Controls (any thread)

    func setMuted(_ p: JamPart, _ on: Bool) { lock.lock(); if on { muted.insert(p) } else { muted.remove(p) }; lock.unlock() }
    func setHold(_ on: Bool) { lock.lock(); brain.hold = on; lock.unlock() }
    func build() { lock.lock(); brain.build(); lock.unlock() }
    func drop() { lock.lock(); brain.drop(); lock.unlock() }
    func lockKey() { lock.lock(); brain.lockKey(); lock.unlock() }

    // MARK: The clock

    private func run() {
        let barSec = setup.barSeconds
        let beatSec = barSec / 4
        let lookAhead = 0.12       // decide the next bar this long before its downbeat
        var planned = 0            // bars already planned
        while true {
            lock.lock()
            guard running else { lock.unlock(); break }
            let now = CACurrentMediaTime()
            // plan the next bar shortly before it starts
            let nextStart = startTime + Double(planned) * barSec
            if now >= nextStart - lookAhead {
                let bar = brain.nextBar()
                planned += 1
                for p in JamPart.allCases where !muted.contains(p) {
                    for n in bar.notes(p) {
                        let on = nextStart + (n.beat - 1) * beatSec
                        let off = on + max(0.05, n.length * beatSec * 0.95)
                        queue.append((on, p, UInt8(clamping: n.note), UInt8(clamping: n.velocity)))
                        queue.append((off, p, UInt8(clamping: n.note), 0))
                    }
                }
                queue.sort { $0.time < $1.time }
                let snap = Snapshot(bar: bar, keyLocked: brain.keyLocked)
                let cb = onBar
                lock.unlock()
                cb?(snap)
                continue
            }
            // play what is due
            var due: [(time: CFTimeInterval, part: JamPart, note: UInt8, velocity: UInt8)] = []
            while let first = queue.first, first.time <= now {
                due.append(first); queue.removeFirst()
            }
            lock.unlock()
            for e in due {
                guard let s = samplers[e.part] else { continue }
                if e.velocity > 0 { s.startNote(e.note, withVelocity: e.velocity, onChannel: 0) }
                else { s.stopNote(e.note, onChannel: 0) }
            }
            usleep(1000)
        }
    }
}
