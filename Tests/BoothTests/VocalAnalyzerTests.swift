import XCTest
@testable import Booth

final class VocalAnalyzerTests: XCTestCase {
    /// A "voice": harmonic tones, one note per beat with a soft attack and a small gap, after 1.3 s of silence.
    static func melody(bpm: Double, notes: [Int], lead: Double = 1.3) -> [Float] {
        let sr = VocalAnalyzer.rate
        let beat = 60 / bpm
        var x = [Float](repeating: 0, count: Int((lead + Double(notes.count) * beat + 1) * sr))
        for (i, m) in notes.enumerated() {
            let f = 440 * pow(2, Double(m - 69) / 12)
            let start = Int((lead + Double(i) * beat) * sr)
            let len = Int(beat * 0.8 * sr)
            for n in 0..<len {
                let t = Double(n) / sr
                let env = min(1, t / 0.02) * (n > len - 400 ? Double(len - n) / 400 : 1)
                let v = sin(2 * .pi * f * t) + 0.5 * sin(4 * .pi * f * t) + 0.25 * sin(6 * .pi * f * t)
                x[start + n] += Float(0.3 * env * v)
            }
        }
        return x
    }

    // A natural minor phrase around A3–A4
    static let phrase = [57, 60, 64, 62, 60, 59, 57, 64, 65, 64, 62, 60, 59, 57, 60, 57,
                         57, 60, 64, 67, 65, 64, 62, 64, 60, 59, 57, 52, 57, 60, 59, 57]

    func testFindsTempoAndVoiceStart() {
        let a = VocalAnalyzer.analyze(samples: Self.melody(bpm: 96, notes: Self.phrase))
        XCTAssertEqual(a.voiceStart, 1.3, accuracy: 0.08)
        let bpms = a.tempos.map(\.bpm)
        XCTAssertTrue(bpms.contains { abs($0 - 96) / 96 < 0.03 || abs($0 - 48) / 48 < 0.03 || abs($0 - 192) / 192 < 0.03 },
                      "tempos \(bpms)")
        XCTAssertEqual(a.tempos.first!.bpm, 96, accuracy: 0.5, "best tempo \(bpms)")
        // beat grid lines up with a sung note (onset at 1.3 s + k * 0.625 s)
        let beat = 60 / a.tempos.first!.bpm
        let off = (a.tempos.first!.firstBeat - 1.3).truncatingRemainder(dividingBy: beat)
        XCTAssertLessThan(min(abs(off), abs(beat - abs(off))), 0.03)
    }

    func testFindsKeyAndPitch() {
        let a = VocalAnalyzer.analyze(samples: Self.melody(bpm: 96, notes: Self.phrase))
        let k = a.keys.first!.key
        XCTAssertTrue(k == MusicalKey(root: 9, minor: true) || k == MusicalKey(root: 0, minor: false), "key \(k.longName)")
        XCTAssertGreaterThan(a.inTune, 90)
        let sung = a.pitch.compactMap { $0 }
        XCTAssertTrue(sung.contains { abs($0 - 57) < 0.3 })
    }

    func testChordsFollowMelody() {
        let key = MusicalKey(root: 9, minor: true)
        // bar 1 outlines Am (A C E), bar 2 F (F A C), bar 3 G (G B D), bar 4 Em (E G B)
        func prof(_ pcs: [Int]) -> [Double] { var w = [Double](repeating: 0, count: 12); pcs.forEach { w[$0] += 1 }; return w }
        let profiles = [prof([9, 0, 4, 9]), prof([5, 9, 0, 5]), prof([7, 11, 2, 7]), prof([4, 7, 11, 4])]
        let chords = ChordFinder.chords(profiles, key: key, style: .follow)
        XCTAssertEqual(chords.map { $0.name(in: key) }, ["Am", "F", "G", "Em"])
        let rich = ChordFinder.chords(profiles, key: key, style: .rich)
        XCTAssertEqual(rich.first?.quality, .min7)
        XCTAssertEqual(ChordFinder.chords(profiles, key: key, style: .simple).count, 4)
    }

    func testVocalFormCoversTheSinging() {
        let s = VocalForm.sections(leadBars: 2, lastSungBar: 21)
        XCTAssertEqual(s.first?.bars, 2)
        XCTAssertEqual(s.last?.name, "Outro")
        XCTAssertEqual(s.last?.startBar, 22)
        // contiguous
        for (a, b) in zip(s, s.dropFirst()) { XCTAssertEqual(a.startBar + a.bars, b.startBar) }
    }

    func testCustomChordsDriveArrangement() {
        var a = Arrangement(key: MusicalKey(root: 9, minor: true), bpm: 96, genre: .lofi,
                            sections: VocalForm.sections(leadBars: 1, lastSungBar: 8), drumStyle: .lazy, kit: .dusty)
        a.customChords = (0..<a.totalBars).map { $0 % 2 == 0 ? Chord(degree: 0, quality: .min) : Chord(degree: 8, quality: .maj) }
        XCTAssertEqual(a.chordPerBar.prefix(3).map { $0.name(in: a.key) }, ["Am", "F", "Am"])
        XCTAssertEqual(a.chords(for: a.sections[1]).count, a.sections[1].bars)
        XCTAssertFalse(Arranger.keys(a).isEmpty)
    }
}

final class VocalFileTests: XCTestCase {
    /// Set BOOTH_TEST_VOCAL to an audio file to print what Booth hears in it.
    func testAnalyseFileFromEnvironment() throws {
        guard let path = ProcessInfo.processInfo.environment["BOOTH_TEST_VOCAL"] else { throw XCTSkip("no file") }
        let a = try VocalAnalyzer.analyze(URL(fileURLWithPath: path))
        print("VOCAL", a.summary, a.tempos, a.keys.prefix(2).map { $0.key.longName }, "start", a.voiceStart)
    }
}
