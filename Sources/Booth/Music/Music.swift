import Foundation

// MARK: - Basic theory

enum Genre: String, Codable, CaseIterable, Identifiable {
    case lofi = "Lo-fi"
    case acoustic = "Acoustic"
    case rnb = "R&B"
    case ballad = "Pop ballad"
    case afrobeats = "Afrobeats"
    var id: String { rawValue }

    var defaultBPM: Int {
        switch self {
        case .lofi: return 85
        case .acoustic: return 96
        case .rnb: return 78
        case .ballad: return 72
        case .afrobeats: return 104
        }
    }
    var defaultDrums: DrumStyle {
        switch self {
        case .lofi: return .lazy
        case .acoustic, .ballad: return .straight
        case .rnb: return .halftime
        case .afrobeats: return .afro
        }
    }
    var defaultKit: DrumKit {
        switch self {
        case .lofi: return .dusty
        case .rnb, .afrobeats: return .eightOhEight
        case .acoustic: return .brushed
        case .ballad: return .tight
        }
    }
    var keysSound: String {
        switch self {
        case .lofi: return "Felt piano"
        case .acoustic: return "Soft pluck"
        case .rnb: return "Electric keys"
        case .ballad: return "Grand keys"
        case .afrobeats: return "Bright keys"
        }
    }
}

enum DrumStyle: String, Codable, CaseIterable, Identifiable {
    case lazy = "Lazy", straight = "Straight", busy = "Busy", halftime = "Half-time", afro = "Afro"
    var id: String { rawValue }
}

/// Kits of the Booth Drums Lua instrument (its "Kit" control).
enum DrumKit: Int, Codable, CaseIterable, Identifiable {
    case dusty = 0, eightOhEight = 1, tight = 2, brushed = 3
    var id: Int { rawValue }
    var name: String {
        switch self {
        case .dusty: return "Dusty lo-fi kit"
        case .eightOhEight: return "808 kit"
        case .tight: return "Tight pop kit"
        case .brushed: return "Brushed kit"
        }
    }
    var tag: String {
        switch self {
        case .dusty: return "LO-FI"
        case .eightOhEight: return "BEATS"
        case .tight: return "POP"
        case .brushed: return "SOFT"
        }
    }
}

struct MusicalKey: Codable, Hashable {
    var root: Int      // pitch class, 0 = C
    var minor: Bool

    static let names = ["C", "C#", "D", "Eb", "E", "F", "F#", "G", "Ab", "A", "Bb", "B"]
    var name: String { MusicalKey.names[root] + (minor ? "m" : "") }
    var longName: String { MusicalKey.names[root] + (minor ? " minor" : " major") }

    static var all: [MusicalKey] {
        (0..<12).flatMap { [MusicalKey(root: $0, minor: true), MusicalKey(root: $0, minor: false)] }
    }
}

enum Quality: String, Codable {
    case maj, min, maj7, min7, dom7, sus2, sus4, dim
    var intervals: [Int] {
        switch self {
        case .maj: return [0, 4, 7]
        case .min: return [0, 3, 7]
        case .maj7: return [0, 4, 7, 11]
        case .min7: return [0, 3, 7, 10]
        case .dom7: return [0, 4, 7, 10]
        case .sus2: return [0, 2, 7]
        case .sus4: return [0, 5, 7]
        case .dim: return [0, 3, 6]
        }
    }
    var suffix: String {
        switch self {
        case .maj: return ""
        case .min: return "m"
        case .maj7: return "maj7"
        case .min7: return "m7"
        case .dom7: return "7"
        case .sus2: return "sus2"
        case .sus4: return "sus4"
        case .dim: return "dim"
        }
    }
}

struct Chord: Codable, Hashable {
    var degree: Int    // semitones above the key root
    var quality: Quality
    func root(in key: MusicalKey) -> Int { (key.root + degree) % 12 }
    func name(in key: MusicalKey) -> String { MusicalKey.names[root(in: key)] + quality.suffix }
}

enum Progressions {
    static func verse(_ key: MusicalKey, variant: Int) -> [Chord] {
        let sets = key.minor ? minorVerse : majorVerse
        return sets[((variant % sets.count) + sets.count) % sets.count]
    }
    static func chorus(_ key: MusicalKey, variant: Int, lift: Bool) -> [Chord] {
        let sets = key.minor ? (lift ? minorLift : minorChorus) : (lift ? majorLift : majorChorus)
        return sets[((variant % sets.count) + sets.count) % sets.count]
    }
    static let variantCount = 3

    // i7 VImaj7 i7 v7 = Am7 Fmaj7 Am7 Em7 in A minor
    static let minorVerse: [[Chord]] = [
        [Chord(degree: 0, quality: .min7), Chord(degree: 8, quality: .maj7), Chord(degree: 0, quality: .min7), Chord(degree: 7, quality: .min7)],
        [Chord(degree: 0, quality: .min), Chord(degree: 8, quality: .maj), Chord(degree: 3, quality: .maj), Chord(degree: 10, quality: .maj)],
        [Chord(degree: 0, quality: .min7), Chord(degree: 5, quality: .min7), Chord(degree: 10, quality: .dom7), Chord(degree: 3, quality: .maj7)],
    ]
    static let minorChorus: [[Chord]] = [
        [Chord(degree: 8, quality: .maj7), Chord(degree: 10, quality: .maj), Chord(degree: 0, quality: .min7), Chord(degree: 0, quality: .min7)],
        [Chord(degree: 8, quality: .maj), Chord(degree: 3, quality: .maj), Chord(degree: 10, quality: .maj), Chord(degree: 0, quality: .min)],
        [Chord(degree: 5, quality: .min7), Chord(degree: 10, quality: .dom7), Chord(degree: 3, quality: .maj7), Chord(degree: 8, quality: .maj7)],
    ]
    // The design's "chorus lift": C G Fmaj7 Am7 in A minor
    static let minorLift: [[Chord]] = [
        [Chord(degree: 3, quality: .maj), Chord(degree: 10, quality: .maj), Chord(degree: 8, quality: .maj7), Chord(degree: 0, quality: .min7)],
        [Chord(degree: 8, quality: .maj), Chord(degree: 10, quality: .maj), Chord(degree: 3, quality: .maj), Chord(degree: 7, quality: .maj)],
        [Chord(degree: 3, quality: .maj7), Chord(degree: 10, quality: .sus2), Chord(degree: 8, quality: .maj7), Chord(degree: 7, quality: .dom7)],
    ]
    static let majorVerse: [[Chord]] = [
        [Chord(degree: 0, quality: .maj), Chord(degree: 7, quality: .maj), Chord(degree: 9, quality: .min), Chord(degree: 5, quality: .maj)],
        [Chord(degree: 0, quality: .maj7), Chord(degree: 9, quality: .min7), Chord(degree: 2, quality: .min7), Chord(degree: 7, quality: .dom7)],
        [Chord(degree: 0, quality: .maj), Chord(degree: 5, quality: .maj), Chord(degree: 9, quality: .min), Chord(degree: 7, quality: .maj)],
    ]
    static let majorChorus: [[Chord]] = [
        [Chord(degree: 5, quality: .maj), Chord(degree: 0, quality: .maj), Chord(degree: 7, quality: .maj), Chord(degree: 9, quality: .min)],
        [Chord(degree: 5, quality: .maj7), Chord(degree: 7, quality: .maj), Chord(degree: 4, quality: .min7), Chord(degree: 9, quality: .min7)],
        [Chord(degree: 9, quality: .min), Chord(degree: 5, quality: .maj), Chord(degree: 0, quality: .maj), Chord(degree: 7, quality: .maj)],
    ]
    static let majorLift: [[Chord]] = [
        [Chord(degree: 5, quality: .maj), Chord(degree: 7, quality: .maj), Chord(degree: 9, quality: .min7), Chord(degree: 0, quality: .maj)],
        [Chord(degree: 2, quality: .min7), Chord(degree: 7, quality: .sus2), Chord(degree: 5, quality: .maj7), Chord(degree: 0, quality: .maj)],
        [Chord(degree: 9, quality: .min7), Chord(degree: 5, quality: .maj7), Chord(degree: 7, quality: .maj), Chord(degree: 7, quality: .dom7)],
    ]
}

// MARK: - Song form

struct Section: Codable, Hashable, Identifiable {
    var name: String
    var startBar: Int   // 1-based, absolute
    var bars: Int
    var kind: Kind
    /// Production cues and lyric lines from a song sheet (nil for Booth's own song forms).
    var cues: SectionCues? = nil
    var id: String { "\(name)-\(startBar)" }
    enum Kind: String, Codable { case intro, verse, chorus, bridge, outro }
    var endBar: Int { startBar + bars }   // exclusive
    /// Chorus and bridge play with full energy.
    var isBig: Bool { kind == .chorus || kind == .bridge }
}

/// A line the singer sings, placed at a bar of its section.
struct LyricCue: Codable, Hashable {
    var bar: Int          // 1-based within the section
    var text: String
    var hint: String?
}

/// What a song sheet asks of one section, in bars of that section (1-based).
struct SectionCues: Codable, Hashable {
    var bassFromBar: Int?
    var drumsFromBar: Int?
    /// The first N bars keep only kick and snare (no hats or percussion).
    var sparseDrumBars = 0
    /// In the last bar the band stops on this beat (the singer holds the note).
    var dropOutBeat: Double?
    /// The last bar is one held chord.
    var sustainEnd = false
    var lift = false
    var lines: [LyricCue] = []
    var notes: [String] = []
}

/// A drum pattern written out in a song sheet ("kick on 1 and the and of 3, snare on 2 and 4").
struct Groove: Codable, Hashable {
    var kicks: [Double]          // beats in the bar, 1-based
    var backbeats: [Double]
    var backbeat: Backbeat = .snare
    /// Quiet ghost notes on the 16ths (tabla or shaker feel).
    var ghost16 = false
    var percussion: String?
    enum Backbeat: String, Codable { case snare, rim, rimInVerses }

    var summary: String {
        func beats(_ b: [Double]) -> String {
            b.map { $0 == $0.rounded() ? "\(Int($0))" : "\(Int($0))&" }.joined(separator: " ")
        }
        var s = "Kick \(beats(kicks)) · \(backbeat == .snare ? "snare" : backbeat == .rim ? "rimshot" : "rim/snare") \(beats(backbeats))"
        if ghost16 { s += " · \(percussion ?? "ghost") 16ths" }
        return s
    }
}

enum SongForm {
    static func standard() -> [Section] {
        var bar = 1
        var out: [Section] = []
        for (name, len, kind) in [("Intro", 4, Section.Kind.intro), ("Verse", 8, .verse), ("Chorus", 8, .chorus),
                                  ("Verse 2", 8, .verse), ("Chorus 2", 8, .chorus), ("Outro", 4, .outro)] {
            out.append(Section(name: name, startBar: bar, bars: len, kind: kind))
            bar += len
        }
        return out
    }
}

// MARK: - Arrangement state (everything a version needs to be rebuilt)

struct Arrangement: Codable, Equatable {
    var key: MusicalKey
    var bpm: Int
    var genre: Genre
    var sections: [Section] = SongForm.standard()
    var progressionVariant = 0
    var chorusLift = false
    var drumStyle: DrumStyle
    var kit: DrumKit
    var swing = 0.6      // 0...1
    var feel = 0.7       // 0 robot ... 1 human
    var fills = 0.3      // 0...1
    var strings = false
    var stripped = false
    /// Exact tempo when Booth measured it from a vocal (bpm is the rounded value for display).
    var tempo: Double?
    /// Chords chosen bar by bar (vocal-first songs); replaces the section progressions when set.
    var customChords: [Chord]?
    /// A drum pattern from a song sheet; replaces the drum style when set.
    var groove: Groove?

    var totalBars: Int { sections.map(\.bars).reduce(0, +) }
    var exactBPM: Double { tempo ?? Double(bpm) }
    var barSeconds: Double { 240.0 / exactBPM }

    func chords(for section: Section) -> [Chord] {
        if let c = customChords, !c.isEmpty {
            return (section.startBar..<section.endBar).map { c[max(0, min(c.count - 1, $0 - 1))] }
        }
        switch section.kind {
        case .chorus: return Progressions.chorus(key, variant: progressionVariant, lift: chorusLift)
        default: return Progressions.verse(key, variant: progressionVariant)
        }
    }

    /// One chord per bar across the whole song.
    var chordPerBar: [Chord] {
        if let c = customChords, !c.isEmpty {
            return (0..<totalBars).map { c[min(c.count - 1, $0)] }
        }
        return sections.flatMap { s -> [Chord] in
            let prog = chords(for: s)
            return (0..<s.bars).map { prog[$0 % prog.count] }
        }
    }
}

struct NoteEvent: Equatable {
    var bar: Int        // 1-based, relative to region start (= song bar 1)
    var beat: Double    // 1-based
    var note: Int
    var velocity: Int
    var length: Double

    /// Humanised timing never leaves the bar (Ardour wants 1 <= beat < 5 in 4/4).
    init(bar: Int, beat: Double, note: Int, velocity: Int, length: Double) {
        self.bar = bar
        self.beat = min(4.98, max(1, beat))
        self.note = note
        self.velocity = max(1, min(127, velocity))
        self.length = length
    }

    var json: [String: Any] {
        ["bar": bar, "b": (beat * 1000).rounded() / 1000, "n": note, "v": max(1, min(127, velocity)),
         "l": (length * 1000).rounded() / 1000]
    }
}

// MARK: - Part generators (pure functions, unit-tested)

enum Arranger {
    /// A deterministic pseudo-random number so the same arrangement always renders the same notes.
    static func jitter(_ seed: Int, _ amount: Double) -> Double {
        var x = UInt64(truncatingIfNeeded: seed &* 2654435761 &+ 97)
        x ^= x >> 13; x = x &* 0x5bd1e995; x ^= x >> 15
        return (Double(x % 10_000) / 10_000.0 - 0.5) * 2 * amount
    }

    static func voicing(_ chord: Chord, key: MusicalKey, low: Int = 52) -> [Int] {
        let r = chord.root(in: key)
        var base = 48 + r
        while base < low { base += 12 }
        while base >= low + 12 { base -= 12 }
        return chord.quality.intervals.map { base + $0 }
    }

    static func sectionAt(_ bar: Int, _ a: Arrangement) -> Section {
        a.sections.first { bar >= $0.startBar && bar < $0.endBar } ?? a.sections[0]
    }

    static func keys(_ a: Arrangement) -> [NoteEvent] {
        var ev: [NoteEvent] = []
        for (i, chord) in a.chordPerBar.enumerated() {
            let bar = i + 1
            let sec = sectionAt(bar, a)
            let energy = sec.isBig ? 1.0 : (sec.kind == .verse ? 0.75 : 0.6)
            let vel = Int(70 * energy + 20)
            let notes = voicing(chord, key: a.key)
            let human = a.feel * 0.03
            switch a.genre {
            case .lofi, .ballad:
                for (j, n) in notes.enumerated() {
                    ev.append(NoteEvent(bar: bar, beat: 1 + Double(j) * 0.02 + jitter(bar * 31 + j, human), note: n, velocity: vel - j * 4, length: 2.4))
                }
                if sec.kind != .intro && !a.stripped {
                    for (j, n) in notes.prefix(3).enumerated() {
                        ev.append(NoteEvent(bar: bar, beat: 3.5 + Double(j) * 0.02, note: n, velocity: vel - 18, length: 1.3))
                    }
                }
            case .acoustic:
                let pattern = notes + [notes[1] + 12, notes[0] + 12, notes[2], notes[1]]
                for k in 0..<8 {
                    ev.append(NoteEvent(bar: bar, beat: 1 + Double(k) * 0.5 + jitter(bar * 17 + k, human), note: pattern[k % pattern.count], velocity: vel - (k % 2) * 12, length: 0.9))
                }
            case .rnb:
                for (j, n) in notes.enumerated() {
                    ev.append(NoteEvent(bar: bar, beat: 1 + jitter(bar * 7 + j, human), note: n, velocity: vel, length: 1.4))
                    ev.append(NoteEvent(bar: bar, beat: 2.75 + jitter(bar * 9 + j, human), note: n, velocity: vel - 10, length: 1.0))
                    ev.append(NoteEvent(bar: bar, beat: 4 + jitter(bar * 11 + j, human), note: n + (j == 0 ? 12 : 0), velocity: vel - 16, length: 0.9))
                }
            case .afrobeats:
                for pos in [1.0, 1.75, 2.5, 3.5, 4.25] {
                    for (j, n) in notes.enumerated() {
                        ev.append(NoteEvent(bar: bar, beat: pos + jitter(bar * 13 + j + Int(pos * 4), human), note: n + 12, velocity: vel - (pos == 1 ? 0 : 14), length: 0.4))
                    }
                }
            }
        }
        return shape(ev, a, .keys)
    }

    static func bass(_ a: Arrangement) -> [NoteEvent] {
        var ev: [NoteEvent] = []
        for (i, chord) in a.chordPerBar.enumerated() {
            let bar = i + 1
            let sec = sectionAt(bar, a)
            let inSection = bar - sec.startBar + 1
            if let from = sec.cues?.bassFromBar {
                if inSection < from { continue }
            } else if sec.kind == .intro { continue }
            var root = 36 + chord.root(in: a.key)
            if root > 43 { root -= 12 }
            let fifth = root + 7
            let vel = sec.isBig ? 100 : 88
            switch a.genre {
            case .lofi, .ballad:
                ev.append(NoteEvent(bar: bar, beat: 1, note: root, velocity: vel, length: 1.8))
                ev.append(NoteEvent(bar: bar, beat: 3.5, note: a.genre == .lofi ? fifth : root, velocity: vel - 12, length: 1.2))
            case .acoustic:
                ev.append(NoteEvent(bar: bar, beat: 1, note: root, velocity: vel, length: 1.5))
                ev.append(NoteEvent(bar: bar, beat: 3, note: fifth, velocity: vel - 8, length: 1.5))
            case .rnb:
                ev.append(NoteEvent(bar: bar, beat: 1, note: root, velocity: vel, length: 1.6))
                ev.append(NoteEvent(bar: bar, beat: 2.75, note: root, velocity: vel - 10, length: 0.5))
                ev.append(NoteEvent(bar: bar, beat: 3.5, note: root + 12, velocity: vel - 14, length: 0.4))
                ev.append(NoteEvent(bar: bar, beat: 4, note: fifth, velocity: vel - 10, length: 0.9))
            case .afrobeats:
                for (pos, n) in [(1.0, root), (2.5, root), (3.0, fifth), (3.75, root + 12), (4.5, fifth)] {
                    ev.append(NoteEvent(bar: bar, beat: pos, note: n, velocity: vel - (pos == 1 ? 0 : 10), length: 0.45))
                }
            }
        }
        return shape(a.stripped ? ev.filter { $0.beat == 1 } : ev, a, .bass)
    }

    static func drums(_ a: Arrangement) -> [NoteEvent] {
        var ev: [NoteEvent] = []
        let kick = 36, snare = 38, rim = 37, chat = 42, ohat = 46, crash = 49
        let toms = [50, 47, 45, 43]
        let human = a.feel * 6
        func hit(_ bar: Int, _ beat: Double, _ n: Int, _ v: Int) {
            let vv = Int(Double(v) + jitter(bar * 101 + Int(beat * 16) + n, human))
            ev.append(NoteEvent(bar: bar, beat: beat, note: n, velocity: vv, length: 0.1))
        }
        for bar in 1...a.totalBars {
            let sec = sectionAt(bar, a)
            let lastOfSection = bar == sec.endBar - 1
            let chorus = sec.isBig
            let inSection = bar - sec.startBar + 1
            let drumsFrom = sec.cues?.drumsFromBar
            let waiting = drumsFrom.map { inSection < $0 } ?? false
            if waiting || (sec.kind == .intro && drumsFrom == nil) {
                // soft hats so the singer hears the time
                if sec.kind == .intro || !waiting {
                    for k in 0..<4 { hit(bar, 1 + Double(k), chat, 55) }
                    if bar == sec.endBar - 1 { hit(bar, 4, snare, 70); hit(bar, 4.5, snare, 80) }
                }
                continue
            }
            let barStart = ev.count
            if a.stripped && !chorus {
                hit(bar, 1, kick, 80); hit(bar, 3, rim, 60)
                continue
            }
            if bar == sec.startBar && chorus { hit(bar, 1, crash, 100) }
            let swingOffset = 0.5 + 0.17 * a.swing   // swung 8th position
            if let g = a.groove {
                for (i, k) in g.kicks.enumerated() { hit(bar, k, kick, i == 0 ? 104 : 90) }
                let useRim = g.backbeat == .rim || (g.backbeat == .rimInVerses && !chorus)
                for b in g.backbeats { hit(bar, b, useRim ? rim : snare, useRim ? 90 : 100) }
                for k in 0..<8 {
                    hit(bar, 1 + Double(k) * 0.5 + (k % 2 == 1 ? swingOffset - 0.5 : 0), chat, k % 2 == 0 ? 70 : 52)
                }
                if g.ghost16 {
                    // tabla / shaker ghost notes on the "e" and "a" of each beat
                    for k in 0..<4 {
                        hit(bar, 1.25 + Double(k), k % 2 == 0 ? chat : rim, 34)
                        hit(bar, 1.75 + Double(k) + (swingOffset - 0.5) * 0.5, rim, 38)
                    }
                }
            } else {
            switch a.drumStyle {
            case .lazy:
                hit(bar, 1, kick, 100); hit(bar, 2.75, kick, 80); if bar % 2 == 0 { hit(bar, 3.5, kick, 70) }
                hit(bar, 2, snare, 92); hit(bar, 4, snare, 95)
                for k in 0..<4 {
                    hit(bar, 1 + Double(k), chat, 70)
                    hit(bar, Double(k) + 1 + swingOffset, chat, 52)
                }
            case .straight:
                hit(bar, 1, kick, 104); hit(bar, 3, kick, 96)
                hit(bar, 2, snare, 100); hit(bar, 4, snare, 100)
                for k in 0..<8 { hit(bar, 1 + Double(k) * 0.5, k % 2 == 0 ? chat : chat, k % 2 == 0 ? 78 : 58) }
            case .busy:
                hit(bar, 1, kick, 108); hit(bar, 1.75, kick, 84); hit(bar, 3, kick, 100); hit(bar, 3.5, kick, 86)
                hit(bar, 2, snare, 104); hit(bar, 4, snare, 104); hit(bar, 4.75, snare, 45)
                for k in 0..<16 { hit(bar, 1 + Double(k) * 0.25, chat, k % 4 == 0 ? 80 : (k % 2 == 0 ? 64 : 48)) }
            case .halftime:
                hit(bar, 1, kick, 104); hit(bar, 2.75, kick, 78)
                hit(bar, 3, snare, 102)
                for k in 0..<8 { hit(bar, 1 + Double(k) * 0.5 + (k % 2 == 1 ? swingOffset - 0.5 : 0), chat, k % 2 == 0 ? 72 : 54) }
            case .afro:
                hit(bar, 1, kick, 104); hit(bar, 2.75, kick, 86); hit(bar, 3.5, kick, 92)
                hit(bar, 1.75, rim, 76); hit(bar, 2.5, rim, 70); hit(bar, 4, rim, 80)
                hit(bar, 3, snare, 90)
                for k in 0..<8 { hit(bar, 1 + Double(k) * 0.5, k == 7 ? ohat : chat, k % 2 == 0 ? 74 : 60) }
            }
            }
            if chorus && bar % 2 == 0 { hit(bar, 4.5, ohat, 70) }
            if lastOfSection && a.fills > 0.15 && sec.kind != .outro {
                let n = a.fills > 0.6 ? 4 : 2
                for k in 0..<n { hit(bar, 4 + Double(k) * (1.0 / Double(n)), toms[k % toms.count], 90) }
            }
            // "strip back the hats": only kick and snare in the first bars of the section
            if inSection <= (sec.cues?.sparseDrumBars ?? 0) {
                let kept = ev[barStart...].filter { ![chat, 44, ohat].contains($0.note) && !($0.note == rim && $0.velocity < 50) }
                ev.removeSubrange(barStart...)
                ev.append(contentsOf: kept)
            }
        }
        return shape(ev, a, .drums)
    }

    static func pad(_ a: Arrangement) -> [NoteEvent] {
        guard a.strings else { return [] }
        var ev: [NoteEvent] = []
        for (i, chord) in a.chordPerBar.enumerated() {
            let bar = i + 1
            guard sectionAt(bar, a).isBig else { continue }
            for (j, n) in voicing(chord, key: a.key, low: 60).enumerated() {
                ev.append(NoteEvent(bar: bar, beat: 1, note: n, velocity: 62 - j * 3, length: 3.95))
            }
        }
        return shape(ev, a, .pad)
    }

    enum Part { case keys, bass, drums, pad }

    /// Applies song-sheet cues that touch every part: the band dropping out under a held note,
    /// and a last bar that is one sustained chord.
    static func shape(_ ev: [NoteEvent], _ a: Arrangement, _ part: Part) -> [NoteEvent] {
        guard a.sections.contains(where: { $0.cues != nil }) else { return ev }
        var out: [NoteEvent] = []
        for e in ev {
            let sec = sectionAt(e.bar, a)
            guard let c = sec.cues, e.bar == sec.endBar - 1 else { out.append(e); continue }
            if c.sustainEnd { continue }
            if let b = c.dropOutBeat {
                if e.beat >= b - 0.01 { continue }
                var cut = e
                cut.length = min(e.length, b - e.beat)
                out.append(cut)
                continue
            }
            out.append(e)
        }
        let chords = a.chordPerBar
        for sec in a.sections where sec.cues?.sustainEnd == true {
            let bar = sec.endBar - 1
            guard bar >= 1, bar <= chords.count else { continue }
            let chord = chords[bar - 1]
            switch part {
            case .keys:
                for (j, n) in voicing(chord, key: a.key).enumerated() {
                    out.append(NoteEvent(bar: bar, beat: 1 + Double(j) * 0.03, note: n, velocity: 84 - j * 4, length: 3.9))
                }
            case .pad:
                guard a.strings else { break }
                for (j, n) in voicing(chord, key: a.key, low: 60).enumerated() {
                    out.append(NoteEvent(bar: bar, beat: 1, note: n, velocity: 60 - j * 3, length: 3.95))
                }
            case .bass:
                var root = 36 + chord.root(in: a.key)
                if root > 43 { root -= 12 }
                out.append(NoteEvent(bar: bar, beat: 1, note: root, velocity: 92, length: 3.9))
            case .drums:
                out.append(NoteEvent(bar: bar, beat: 1, note: 36, velocity: 100, length: 0.1))
                out.append(NoteEvent(bar: bar, beat: 1, note: 49, velocity: 92, length: 0.1))
            }
        }
        return out
    }

    /// Guide click: rim on every beat, accent on beat 1.
    static func click(_ a: Arrangement) -> [NoteEvent] {
        (1...a.totalBars).flatMap { bar in
            (0..<4).map { k in NoteEvent(bar: bar, beat: 1 + Double(k), note: k == 0 ? 39 : 37, velocity: k == 0 ? 110 : 80, length: 0.1) }
        }
    }
}
