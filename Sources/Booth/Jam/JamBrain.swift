import Foundation

// MARK: - Live jamming: the band's ears and decisions (pure logic, unit-tested)
//
// The singer leads. Every bar the brain looks at what was sung in the bar that is ending and decides the next bar:
// which chord, how hard the band plays, and which parts play. Decisions only ever land on a bar line, so the band
// always sounds in time even though it is reacting.

/// The four parts of the live band.
enum JamPart: String, CaseIterable, Codable, Identifiable {
    case drums, bass, keys, pad
    var id: String { rawValue }
    var role: LaneRole {
        switch self {
        case .drums: return .drums
        case .bass: return .bass
        case .keys: return .keys
        case .pad: return .pad
        }
    }
    var title: String { role == .pad ? "Pad" : role.title }
}

/// One pitch reading from the mic (about every 40 ms).
struct JamFrame: Equatable {
    var midi: Double?    // nil when not singing / unvoiced
    var rms: Double
}

/// What the band is doing overall.
enum JamPhase: String, Codable, Equatable {
    case listening   // waiting to hear the key
    case playing     // following the singer
    case vamp        // the singer stopped: loop and invite them back
}

/// What the singer did in one bar.
struct JamBarStats: Codable, Equatable {
    var voiced: Double = 0      // 0...1, share of readings with a pitch
    var level: Double = 0       // mean RMS of the voiced readings
    var inKey: Double = 0       // 0...1, share of voiced readings on the key's scale
    var pitchClasses = [Double](repeating: 0, count: 12)
}

/// One bar the band played: everything needed to rebuild it as a song.
struct JamBar: Codable, Equatable {
    var bar: Int                 // 1-based from the start of the jam
    var chord: Chord?            // nil while listening (drone only)
    var key: MusicalKey?
    var energy: Int              // 0 quiet ... 3 full
    var phase: JamPhase
    var events: [String: [JamNote]]   // part rawValue → notes (bar-relative beats)
    var sung = JamBarStats()     // filled in when the bar is over

    func notes(_ p: JamPart) -> [JamNote] { events[p.rawValue] ?? [] }
}

/// A NoteEvent that can be saved (NoteEvent itself is not Codable).
struct JamNote: Codable, Equatable {
    var beat: Double
    var note: Int
    var velocity: Int
    var length: Double
    init(_ e: NoteEvent) { beat = e.beat; note = e.note; velocity = e.velocity; length = e.length }
    func event(bar: Int) -> NoteEvent { NoteEvent(bar: bar, beat: beat, note: note, velocity: velocity, length: length) }
}

/// Settings the singer picks before (or during) the jam.
struct JamSetup: Codable, Equatable {
    var genre: Genre = .lofi
    var bpm: Int = Genre.lofi.defaultBPM
    var key: MusicalKey?          // nil = Auto (Booth listens for it)
    var drumStyle: DrumStyle { genre.defaultDrums }
    var kit: DrumKit { genre.defaultKit }
    var barSeconds: Double { 240.0 / Double(max(bpm, 30)) }
}

/// Finds the singer's key from a decaying pitch-class histogram.
struct KeyListener {
    private(set) var weights = [Double](repeating: 0, count: 12)
    private(set) var voicedFrames = 0

    mutating func add(_ midi: Double, weight: Double = 1) {
        let pc = ((Int(midi.rounded()) % 12) + 12) % 12
        weights[pc] += weight
        voicedFrames += 1
    }

    /// Best guess and how far ahead of the runner-up it is (correlation units).
    var guess: (key: MusicalKey, margin: Double)? {
        let g = VocalAnalyzer.keyGuesses(weights)
        guard let first = g.first else { return nil }
        // A relative major/minor pair shares every note: only count a different tonic as a rival.
        let rival = g.dropFirst().first { $0.key.root != first.key.root && !JamBrain.relative($0.key, first.key) }
        return (first.key, first.score - (rival?.score ?? 0))
    }

    /// The note the singer keeps coming back to (for the drone before the key is known).
    var tonicGuess: Int? {
        guard voicedFrames > 0 else { return nil }
        return guess?.key.root ?? weights.indices.max { weights[$0] < weights[$1] }
    }
}

/// The band's decision maker. Not thread-safe: the live engine calls it from its clock thread under a lock.
final class JamBrain {
    let setup: JamSetup
    private(set) var key: MusicalKey?
    private(set) var keyLocked: Bool
    private(set) var phase: JamPhase = .listening
    private(set) var energy = 0
    private(set) var bars: [JamBar] = []

    // performance taps
    var hold = false
    private var forced: (energy: Int, bars: Int)?

    private var listener = KeyListener()
    private var frames: [JamFrame] = []        // readings in the bar being played
    private var silentBars = 0
    private var voicedBars = 0
    private var reference: Double?             // the singer's normal level (slow average)
    private var templateStep = 0

    /// Readings per bar it takes to call a bar "sung".
    static let voicedThreshold = 0.15
    /// Bars of singing before Booth commits to a key on its own.
    static let barsToLock = 3

    init(setup: JamSetup) {
        self.setup = setup
        key = setup.key
        keyLocked = setup.key != nil
        if keyLocked { phase = .playing }
    }

    static func relative(_ a: MusicalKey, _ b: MusicalKey) -> Bool {
        guard a.minor != b.minor else { return false }
        let maj = a.minor ? b : a, min = a.minor ? a : b
        return (maj.root + 9) % 12 == min.root
    }

    // MARK: Input

    func hear(_ f: JamFrame) {
        frames.append(f)
        if let m = f.midi, !keyLocked { listener.add(m, weight: max(0.2, min(3, f.rms * 20))) }
    }

    func lockKey() {
        guard !keyLocked else { return }
        if let g = listener.guess?.key ?? key { key = g; keyLocked = true }
    }

    func build() { forced = (3, 4) }
    func drop() { forced = (0, 2) }

    // MARK: The bar line

    /// Closes the bar that is ending (scores what was sung) and decides the next one.
    func nextBar() -> JamBar {
        let stats = closeBar()
        if !bars.isEmpty { bars[bars.count - 1].sung = stats }
        let sung = stats.voiced >= JamBrain.voicedThreshold
        if sung { voicedBars += 1; silentBars = 0 } else if !bars.isEmpty { silentBars += 1 }

        // Key
        if !keyLocked, let g = listener.guess {
            key = g.key
            if voicedBars >= JamBrain.barsToLock && (g.margin > 0.04 || voicedBars >= JamBrain.barsToLock + 2) { keyLocked = true }
        }

        // Phase
        if !keyLocked {
            phase = .listening
        } else if silentBars >= 2 && voicedBars > 0 {
            phase = .vamp
        } else {
            phase = .playing
        }

        // Energy: follow the singer one step per bar; the taps override for a few bars.
        let target: Int
        let tapped = forced != nil
        if let f = forced {
            target = f.energy
            forced = f.bars > 1 ? (f.energy, f.bars - 1) : nil
        } else {
            target = JamBrain.targetEnergy(stats, reference: reference, phase: phase)
        }
        if sung { reference = reference.map { $0 * 0.85 + stats.level * 0.15 } ?? stats.level }
        // builds climb one step a bar; a tapped Drop lands at once
        if target > energy { energy += 1 } else if target < energy { energy = tapped ? target : energy - 1 }

        let n = bars.count + 1
        var bar = JamBar(bar: n, chord: nil, key: key, energy: energy, phase: phase, events: [:])
        if phase == .listening {
            bar.energy = 0
            bar.events = JamBrain.listeningBar(tonic: listener.tonicGuess, sung: voicedBars > 0)
        } else if let k = key {
            let chord = chooseChord(key: k, sung: stats)
            bar.chord = chord
            let previous = bars.last?.energy ?? 0
            bar.events = JamBrain.play(chord: chord, key: k, energy: energy, previousEnergy: previous, bar: n, setup: setup)
        }
        bars.append(bar)
        return bar
    }

    private func closeBar() -> JamBarStats {
        defer { frames.removeAll(keepingCapacity: true) }
        var s = JamBarStats()
        guard !frames.isEmpty else { return s }
        let voiced = frames.filter { $0.midi != nil }
        s.voiced = Double(voiced.count) / Double(frames.count)
        s.level = voiced.isEmpty ? 0 : voiced.map(\.rms).reduce(0, +) / Double(voiced.count)
        var inKey = 0
        for f in voiced {
            guard let m = f.midi else { continue }
            s.pitchClasses[((Int(m.rounded()) % 12) + 12) % 12] += max(0.2, f.rms * 20)
            if let k = key, PitchDetector.isInKey(m, k) { inKey += 1 }
        }
        s.inKey = voiced.isEmpty ? 0 : Double(inKey) / Double(voiced.count)
        return s
    }

    static func targetEnergy(_ s: JamBarStats, reference: Double?, phase: JamPhase) -> Int {
        if phase == .vamp { return 1 }
        guard s.voiced >= voicedThreshold else { return 1 }
        let ref = max(reference ?? s.level, 1e-4)
        let loud = s.level / ref
        // busier singing (more of the bar voiced) also lifts the band
        let drive = loud * (0.7 + 0.6 * min(1, s.voiced))
        if drive > 1.3 { return 3 }
        if drive > 0.95 { return 2 }
        if drive > 0.65 { return 1 }
        return 0
    }

    /// Picks the next chord: what fits the notes just sung, nudged toward the genre's usual next chord.
    func chooseChord(key k: MusicalKey, sung: JamBarStats) -> Chord {
        let template = energy >= 3 ? Progressions.chorus(k, variant: 0, lift: false) : Progressions.verse(k, variant: 0)
        let expected = template[templateStep % template.count]
        let current = bars.last?.chord
        if hold, let c = current { return c }
        if phase == .vamp {
            // two-bar loop on the last two chords, with the V chord as a turnaround every fourth silent bar
            if silentBars % 4 == 0 { return Chord(degree: 7, quality: k.minor ? .min : .dom7) }
            let played = bars.compactMap(\.chord)
            if played.count >= 2 { return played[played.count - 2] }
            return expected
        }
        defer { templateStep += 1 }
        let total = sung.pitchClasses.reduce(0, +)
        guard total > 0 else { return expected }
        var palette = ChordFinder.palette(k, style: .follow)
        if !palette.contains(expected) { palette.append(expected) }
        func score(_ c: Chord) -> Double {
            var s = ChordFinder.fit(sung.pitchClasses, c, key: k)
            if c.root(in: k) == expected.root(in: k) { s += 0.3 }
            if let cur = current, c.root(in: k) == cur.root(in: k) { s -= 0.15 }
            return s
        }
        let best = palette.max { score($0) < score($1) } ?? expected
        // keep the genre's colour (7ths etc.) when the template chord shares the root
        return best.root(in: k) == expected.root(in: k) ? expected : best
    }

    // MARK: Notes for one bar

    /// While listening: soft hats to keep time, and an open fifth on the note the singer keeps returning to.
    static func listeningBar(tonic: Int?, sung: Bool) -> [String: [JamNote]] {
        var out: [String: [JamNote]] = [:]
        out[JamPart.drums.rawValue] = (0..<4).map { JamNote(NoteEvent(bar: 1, beat: 1 + Double($0), note: 42, velocity: 50, length: 0.1)) }
        if let t = tonic, sung {
            let root = 48 + t
            out[JamPart.pad.rawValue] = [root, root + 7, root + 12].map { JamNote(NoteEvent(bar: 1, beat: 1, note: $0, velocity: 52, length: 3.95)) }
        }
        return out
    }

    /// One bar of the band, made by Booth's arranger on a one-bar arrangement.
    static func play(chord: Chord, key: MusicalKey, energy: Int, previousEnergy: Int, bar: Int, setup: JamSetup) -> [String: [JamNote]] {
        let kind: Section.Kind = energy >= 3 ? .chorus : (energy == 0 ? .intro : .verse)
        var a = Arrangement(key: key, bpm: setup.bpm, genre: setup.genre,
                            sections: [Section(name: "Jam", startBar: 1, bars: 1, kind: kind)],
                            drumStyle: setup.drumStyle, kit: setup.kit)
        a.customChords = [chord]
        a.stripped = energy == 1
        a.fills = bar % 4 == 0 && energy >= 2 ? 0.3 : 0     // a one-bar section always "ends": fill only every 4th bar
        func notes(_ e: [NoteEvent]) -> [JamNote] { e.filter { $0.bar == 1 }.map(JamNote.init) }
        var out: [String: [JamNote]] = [:]
        out[JamPart.keys.rawValue] = notes(Arranger.keys(a))
        if energy >= 1 { out[JamPart.bass.rawValue] = notes(Arranger.bass(a)) }
        if energy >= 1 {
            var d = Arranger.drums(a)
            if previousEnergy >= 3 { d.removeAll { $0.note == 49 } }   // crash only on the first bar of a build
            out[JamPart.drums.rawValue] = notes(d)
        }
        if energy == 0 || energy >= 3 {
            let vel = energy >= 3 ? 60 : 48
            out[JamPart.pad.rawValue] = Arranger.voicing(chord, key: key, low: 60).enumerated().map { j, n in
                JamNote(NoteEvent(bar: 1, beat: 1, note: n, velocity: vel - j * 3, length: 3.95))
            }
        }
        return out
    }
}

// MARK: - After the jam

enum JamReview {
    /// How good a bar of singing was: sung, and on the key.
    static func score(_ b: JamBar) -> Double { b.sung.voiced * (0.4 + 0.6 * b.sung.inKey) }

    /// The best run of `length` bars (1-based start), preferring stretches the singer actually sang over.
    static func bestWindow(_ bars: [JamBar], length: Int) -> Int {
        guard bars.count > length else { return 1 }
        var best = 1, bestScore = -1.0
        for start in 1...(bars.count - length + 1) {
            let s = bars[(start - 1)..<(start - 1 + length)].map(score).reduce(0, +)
            if s > bestScore + 1e-9 { bestScore = s; best = start }
        }
        return best
    }

    /// Song sections for kept bars: runs of full-band bars become choruses, the rest verses.
    static func sections(_ bars: ArraySlice<JamBar>) -> [Section] {
        var out: [Section] = []
        var verse = 0, chorus = 0
        var bar = 1
        var i = bars.startIndex
        while i < bars.endIndex {
            let isChorus = bars[i].energy >= 3
            var j = i
            while j < bars.endIndex && (bars[j].energy >= 3) == isChorus && j - i < 8 { j += 1 }
            let len = j - i
            let name: String
            if isChorus { chorus += 1; name = chorus == 1 ? "Chorus" : "Chorus \(chorus)" }
            else { verse += 1; name = verse == 1 ? "Verse" : "Verse \(verse)" }
            out.append(Section(name: name, startBar: bar, bars: len, kind: isChorus ? .chorus : .verse))
            bar += len
            i = j
        }
        return out
    }
}
