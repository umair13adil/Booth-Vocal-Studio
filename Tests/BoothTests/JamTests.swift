import XCTest
@testable import Booth

final class JamTests: XCTestCase {
    let aMinor = MusicalKey(root: 9, minor: true)

    /// Feeds one bar of readings: the given MIDI notes spread over the bar at a level.
    func sing(_ brain: JamBrain, _ notes: [Double?], rms: Double = 0.1, frames: Int = 40) {
        for i in 0..<frames {
            let n = notes.isEmpty ? nil : notes[i * notes.count / frames]
            brain.hear(JamFrame(midi: n, rms: n == nil ? 0.002 : rms))
        }
    }

    func testFindsTheKeyFromSinging() {
        var setup = JamSetup(); setup.bpm = 90
        let brain = JamBrain(setup: setup)
        _ = brain.nextBar()
        // A natural minor melody leaning on A, C, E
        let phrase: [Double?] = [69, 72, 76, 74, 72, 71, 69, 64]
        for _ in 0..<5 { sing(brain, phrase); _ = brain.nextBar() }
        XCTAssertTrue(brain.keyLocked)
        let k = brain.key!
        XCTAssertTrue(k == aMinor || k == MusicalKey(root: 0, minor: false), "heard \(k.longName)")
        XCTAssertEqual(brain.phase, .playing)
        XCTAssertNotNil(brain.bars.last?.chord)
    }

    func testListensBeforeTheKeyIsKnown() {
        let brain = JamBrain(setup: JamSetup())
        let first = brain.nextBar()
        XCTAssertEqual(first.phase, .listening)
        XCTAssertNil(first.chord)
        XCTAssertFalse(first.notes(.drums).isEmpty, "soft hats keep time while listening")
        XCTAssertTrue(first.notes(.bass).isEmpty)
    }

    func testChordFitsWhatWasSung() {
        var setup = JamSetup(); setup.key = aMinor
        let brain = JamBrain(setup: setup)
        _ = brain.nextBar()
        // lean on D, F, A where the genre would play F: the band follows the voice to D minor (iv)
        sing(brain, [62, 65, 69, 62])
        let bar = brain.nextBar()
        XCTAssertEqual(bar.chord?.root(in: aMinor), 2, "chose \(bar.chord!.name(in: aMinor))")
    }

    func testHoldKeepsTheChord() {
        var setup = JamSetup(); setup.key = aMinor
        let brain = JamBrain(setup: setup)
        _ = brain.nextBar()
        sing(brain, [69, 72, 76]); let a = brain.nextBar()
        brain.hold = true
        sing(brain, [65, 69, 72]); let b = brain.nextBar()
        XCTAssertEqual(a.chord, b.chord)
    }

    func testLouderSingingBuildsTheBand() {
        var setup = JamSetup(); setup.key = aMinor
        let brain = JamBrain(setup: setup)
        _ = brain.nextBar()
        for _ in 0..<4 { sing(brain, [69, 72, 76, 72], rms: 0.05); _ = brain.nextBar() }
        let settled = brain.energy
        for _ in 0..<4 { sing(brain, [69, 72, 76, 72], rms: 0.2); _ = brain.nextBar() }
        XCTAssertGreaterThan(brain.energy, settled)
        XCTAssertEqual(brain.energy, 3)
        XCTAssertFalse(brain.bars.last!.notes(.pad).isEmpty, "full band adds the pad")
    }

    func testDropIsImmediateAndBuildClimbs() {
        var setup = JamSetup(); setup.key = aMinor
        let brain = JamBrain(setup: setup)
        brain.build()
        var energies = [brain.nextBar().energy]
        for _ in 0..<2 { sing(brain, [69, 72]); energies.append(brain.nextBar().energy) }
        XCTAssertEqual(energies, [1, 2, 3])
        brain.drop()
        sing(brain, [69, 72])
        XCTAssertEqual(brain.nextBar().energy, 0)
    }

    func testVampsWhenTheSingerStops() {
        var setup = JamSetup(); setup.key = aMinor
        let brain = JamBrain(setup: setup)
        _ = brain.nextBar()
        for _ in 0..<3 { sing(brain, [69, 72, 76]); _ = brain.nextBar() }
        for _ in 0..<3 { sing(brain, []); _ = brain.nextBar() }
        XCTAssertEqual(brain.phase, .vamp)
        XCTAssertNotNil(brain.bars.last?.chord, "the band keeps playing")
        sing(brain, [69, 72, 76]); _ = brain.nextBar()
        XCTAssertEqual(brain.phase, .playing)
    }

    func testBarsStayInsideOneBar() {
        for g in Genre.allCases {
            var setup = JamSetup(); setup.genre = g; setup.key = aMinor; setup.bpm = g.defaultBPM
            for e in 0...3 {
                let parts = JamBrain.play(chord: Chord(degree: 0, quality: .min7), key: aMinor, energy: e, previousEnergy: e, bar: 4, setup: setup)
                XCTAssertFalse(parts[JamPart.keys.rawValue]?.isEmpty ?? true, "\(g) keys at energy \(e)")
                for (_, notes) in parts {
                    for n in notes {
                        XCTAssert(n.beat >= 1 && n.beat < 5, "\(g) e\(e) beat \(n.beat)")
                        XCTAssert((0...127).contains(n.note) && n.velocity > 0)
                    }
                }
                XCTAssertEqual(parts[JamPart.drums.rawValue]?.isEmpty ?? true, e == 0, "\(g) drums at energy \(e)")
            }
        }
    }

    func testCrashOnlyStartsABuild() {
        var setup = JamSetup(); setup.key = aMinor
        let c = Chord(degree: 0, quality: .min)
        let first = JamBrain.play(chord: c, key: aMinor, energy: 3, previousEnergy: 2, bar: 1, setup: setup)
        let second = JamBrain.play(chord: c, key: aMinor, energy: 3, previousEnergy: 3, bar: 2, setup: setup)
        XCTAssertTrue(first[JamPart.drums.rawValue]!.contains { $0.note == 49 })
        XCTAssertFalse(second[JamPart.drums.rawValue]!.contains { $0.note == 49 })
    }

    func testBestWindowAndSections() {
        var bars: [JamBar] = (1...20).map { JamBar(bar: $0, chord: Chord(degree: 0, quality: .min), key: aMinor, energy: $0 > 12 ? 3 : 2, phase: .playing, events: [:]) }
        for i in 8..<16 { bars[i].sung = JamBarStats(voiced: 0.9, level: 0.1, inKey: 0.9) }
        XCTAssertEqual(JamReview.bestWindow(bars, length: 8), 9)
        let secs = JamReview.sections(bars[8..<16])
        XCTAssertEqual(secs.map(\.bars).reduce(0, +), 8)
        XCTAssertEqual(secs.map(\.kind), [.verse, .chorus])
        XCTAssertEqual(secs.first?.startBar, 1)
    }

    func testTakeRenumbersKeptBars() {
        let bars = (1...6).map { b in
            JamBar(bar: b, chord: Chord(degree: 0, quality: .min), key: aMinor, energy: 2, phase: .playing,
                   events: [JamPart.bass.rawValue: [JamNote(NoteEvent(bar: 1, beat: 1, note: 45, velocity: 90, length: 1))]])
        }
        let take = JamTake(setup: JamSetup(), bars: bars, vocalFile: "/dev/null", vocalLead: 0)
        XCTAssertEqual(take.events(.bass, start: 3, length: 2).map(\.bar), [1, 2])
    }

    func testSimulatedJamFromASungMelody() {
        // a synthetic voice singing A minor arpeggios at 90 BPM for 12 bars
        let rate = 12_000.0
        var setup = JamSetup(); setup.bpm = 90
        let bar = setup.barSeconds
        let notes: [Double] = [57, 60, 64, 60, 57, 64, 62, 60]
        var x: [Float] = []
        for i in 0..<Int(12 * bar * rate) {
            let t = Double(i) / rate
            let n = notes[Int(t / (bar / 2)) % notes.count]
            let f = 440 * pow(2, (n - 69) / 12)
            x.append(Float(0.3 * sin(2 * .pi * f * t) + 0.1 * sin(4 * .pi * f * t)))
        }
        let bars = JamSimulator.run(samples: x, rate: rate, setup: setup)
        XCTAssertGreaterThanOrEqual(bars.count, 12)
        let keyed = bars.compactMap(\.key)
        XCTAssertTrue(keyed.last == aMinor || keyed.last == MusicalKey(root: 0, minor: false), "heard \(keyed.last?.longName ?? "nothing")")
        XCTAssertTrue(bars.suffix(4).allSatisfy { $0.chord != nil })
        XCTAssertGreaterThan(bars[5].sung.voiced, 0.5)
    }
}
