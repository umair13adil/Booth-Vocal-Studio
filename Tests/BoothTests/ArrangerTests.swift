import XCTest
@testable import Booth

final class ArrangerTests: XCTestCase {
    let aMinor = MusicalKey(root: 9, minor: true)

    func arrangement(_ genre: Genre = .lofi) -> Arrangement {
        Arrangement(key: aMinor, bpm: 85, genre: genre, drumStyle: genre.defaultDrums, kit: genre.defaultKit)
    }

    func testDesignChordsInAMinor() {
        var a = arrangement()
        XCTAssertEqual(a.chords(for: a.sections[1]).map { $0.name(in: aMinor) }, ["Am7", "Fmaj7", "Am7", "Em7"])
        a.chorusLift = true
        XCTAssertEqual(a.chords(for: a.sections[2]).map { $0.name(in: aMinor) }, ["C", "G", "Fmaj7", "Am7"])
    }

    func testSongFormIsContiguous() {
        let a = arrangement()
        var bar = 1
        for s in a.sections { XCTAssertEqual(s.startBar, bar); bar = s.endBar }
        XCTAssertEqual(a.totalBars, 40)
        XCTAssertEqual(a.chordPerBar.count, 40)
    }

    func testPartsStayInsideTheSong() {
        for g in Genre.allCases {
            var a = arrangement(g)
            a.strings = true
            for part in [Arranger.keys(a), Arranger.bass(a), Arranger.drums(a), Arranger.pad(a), Arranger.click(a)] {
                XCTAssertFalse(part.isEmpty, "\(g) part is empty")
                for e in part {
                    XCTAssert((1...a.totalBars).contains(e.bar))
                    XCTAssert(e.beat >= 1 && e.beat < 5, "\(g) beat \(e.beat)")
                    XCTAssert((0...127).contains(e.note))
                    XCTAssert(e.velocity > 0 && e.velocity <= 127)
                }
            }
        }
    }

    func testBassFollowsChordRoots() {
        let a = arrangement()
        for e in Arranger.bass(a) where e.beat == 1 {
            XCTAssertEqual(e.note % 12, a.chordPerBar[e.bar - 1].root(in: aMinor))
        }
    }

    func testIntroHasNoBass() {
        let a = arrangement()
        XCTAssertFalse(Arranger.bass(a).contains { $0.bar <= 4 })
    }

    func testSessionTempoAndMCPPatch() {
        let xml = """
        <Session>
          <TempoMap superclocks-per-second="282240000"><Tempos>
            <Tempo npm="120" enpm="120" note-type="4" type="Constant"/>
          </Tempos></TempoMap>
          <ControlProtocols>
            <Devices/>
          </ControlProtocols>
        </Session>
        """
        let tempo = SessionFile.setTempo(xml, bpm: 85)
        XCTAssertTrue(tempo.contains("npm=\"85\" enpm=\"85\""))
        let mcp = SessionFile.addMCP(tempo, port: 4821)
        XCTAssertTrue(mcp.contains("protocol-name=\"MCP\""))
        XCTAssertTrue(mcp.contains("port=\"4821\""))
        XCTAssertEqual(SessionFile.addMCP(mcp), mcp, "patch is idempotent")
    }

    func testPitchInKey() {
        XCTAssertTrue(PitchDetector.isInKey(69, aMinor))   // A
        XCTAssertFalse(PitchDetector.isInKey(70, aMinor))  // Bb
        let rate = 48000.0
        let wave = (0..<2048).map { Float(sin(2 * Double.pi * 220 * Double($0) / rate)) }
        let f = PitchDetector.frequency(wave, sampleRate: rate)
        XCTAssertNotNil(f)
        XCTAssertEqual(f ?? 0, 220, accuracy: 3)
    }

    func testVocalPresetsMapToRealControls() {
        for p in VocalSound.presets {
            for c in Studio.parameters(for: p) {
                XCTAssert((0...3).contains(c.plugin))
            }
        }
    }
}
