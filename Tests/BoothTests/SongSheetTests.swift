import XCTest
@testable import Booth

/// The song sheet from the feature request (written by Gemini), kept verbatim.
let geminiSheet = #"""
Track Specs

* Key: D Minor (Aeolian) | Alternative Capo: 5th fret using Am shapes
* Tempo: 84 BPM (Chill Lo-Fi / Modern Acoustic) or 92 BPM (Mid-Tempo Indie Groove)
* Time Signature: 4/4 (works cleanly with a laid-back 16th-note swing or Keherwa-inspired percussion)
* Rhythm Feel: Kick on Beat 1 & the "and" of Beat 3; Snare/Rimshot on Beats 2 & 4; subtle tabla/shaker ghost notes on 16ths.

Chord Palette

* Dm (i) — somber, grounded home base
* Bb (VI) — warm emotional lift
* Gm (iv) — reflective tension
* C (VII) — forward motion
* A7 (V7) — dramatic turnaround back to Dm

Song Structure & Lyric Placement
[Intro — 8 Bars]
| Dm | Bb | Gm | A7 | (x2)
Instrumentation: Soft electric piano or plucked acoustic guitar + light vinyl/room texture. Bring in bass on bar 5.
[Hook / Matla (Couplet 1) — 8 Bars]
| Dm | Dm | Bb | Bb |
Line 1 ("Dil-e-nadaan..." — start singing on Beat 1, let "kya hai" ring over bar 2)
| Gm | Gm | C | A7 |
Line 2 ("Aakhir is dard..." — build melody slightly higher on "dard ki", resolve on "kya hai" over A7)
[Verse 1 (Couplet 2) — 8 Bars]
| Dm | C | Bb | A7 |
Line 1 ("Hum hain mushtaq...")
| Dm | C | Bb | A7 |
Line 2 ("Ya ilahi...")
Production cue: Strip back hi-hats/percussion on the first 4 bars, drop full beat back in on bar 5.
[Hook / Matla Reprise (Couplet 1) — 4 or 8 Bars]
| Dm | Bb | Gm | A7 |
Repeat Line 1 + Line 2 of Couplet 1 as your main chorus anchor.
[Verse 2 (Couplet 3) — 8 Bars]
| Gm | Dm | Bb | C |
Line 1 ("Main bhi munh mein...")
| Gm | Dm | Bb | A7 |
Line 2 ("Kaash poochho...")
[Bridge / Emotional Peak (Couplet 8) — 8 Bars]
| Bb | C | Dm | Dm |
Line 1 ("Hum ko un se..." — lift vocal register an octave or add harmonies)
| Bb | C | Gm | A7 |
Line 2 ("Jo nahin jaante..." — hold final note before beat drops out on Beat 4 of bar 8)
[Final Chorus / Maqta (Couplet 11) + Matla — 8 Bars]
| Dm | Bb | Gm | A7 |
Sing Couplet 11 ("Main ne maana ke kuchh nahin Ghalib...")
| Dm | Bb | Gm | Dm |
Return one last time to Couplet 1 ("Dil-e-nadaan..."), ending on a sustained Dm chord.
"""#

final class SongSheetTests: XCTestCase {
    func plan() throws -> SheetPlan { try SongSheet.parse(geminiSheet) }

    func testSpecs() throws {
        let p = try plan()
        XCTAssertEqual(p.key, MusicalKey(root: 2, minor: true))
        XCTAssertFalse(p.keyGuessed)
        XCTAssertEqual(p.tempos.map(\.bpm), [84, 92])
        XCTAssertEqual(p.tempos.map(\.genre), [.lofi, .acoustic])
        XCTAssertEqual(p.keysSound, "Electric keys")
        XCTAssertEqual(p.suggestedTitle, "Dil-e-nadaan")
        XCTAssertTrue(p.swing)
        XCTAssertTrue(p.notes.contains { $0.contains("Capo") })
    }

    func testGroove() throws {
        let g = try XCTUnwrap(try plan().groove)
        XCTAssertEqual(g.kicks, [1, 3.5])
        XCTAssertEqual(g.backbeats, [2, 4])
        XCTAssertEqual(g.backbeat, .rimInVerses)
        XCTAssertTrue(g.ghost16)
        XCTAssertEqual(g.percussion, "tabla/shaker")
    }

    func testSectionsAndChords() throws {
        let p = try plan()
        XCTAssertEqual(p.sections.map(\.name), ["Intro", "Hook / Matla", "Verse 1", "Hook / Matla Reprise", "Verse 2",
                                               "Bridge / Emotional Peak", "Final Chorus / Maqta"])
        XCTAssertEqual(p.sections.map(\.kind), [.intro, .chorus, .verse, .chorus, .verse, .bridge, .chorus])
        XCTAssertEqual(p.sections.map(\.bars), [8, 8, 8, 8, 8, 8, 8])
        XCTAssertEqual(p.totalBars, 56)
        XCTAssertEqual(p.chords.count, 56)
        XCTAssertEqual(p.chordLine(p.sections[0]), "Dm Bb Gm A7 Dm Bb Gm A7")
        XCTAssertEqual(p.chordLine(p.sections[1]), "Dm Dm Bb Bb Gm Gm C A7")
        XCTAssertEqual(p.chordLine(p.sections[6]), "Dm Bb Gm A7 Dm Bb Gm Dm")
    }

    func testCues() throws {
        let s = try plan().sections
        XCTAssertEqual(s[0].cues?.bassFromBar, 5)
        XCTAssertEqual(s[2].cues?.sparseDrumBars, 4)
        XCTAssertEqual(s[5].cues?.dropOutBeat, 4)
        XCTAssertEqual(s[5].cues?.lift, true)
        XCTAssertEqual(s[6].cues?.sustainEnd, true)
        let hook = try XCTUnwrap(s[1].cues?.lines)
        XCTAssertEqual(hook.map(\.text), ["Dil-e-nadaan...", "Aakhir is dard..."])
        XCTAssertEqual(hook.map(\.bar), [1, 5])
        XCTAssertEqual(hook[0].hint, "start singing on Beat 1, let \"kya hai\" ring over bar 2")
    }

    func testBandFollowsTheSheet() throws {
        let p = try plan()
        let a = p.arrangement(tempo: p.tempos[0])
        XCTAssertEqual(a.bpm, 84)
        let bass = Arranger.bass(a), drums = Arranger.drums(a), keys = Arranger.keys(a)
        // bass comes in on bar 5 of the intro
        XCTAssertEqual(bass.map(\.bar).min(), 5)
        // verse 1: no hats for 4 bars, full beat from bar 5 (song bars 17 and 21)
        XCTAssertFalse(drums.contains { $0.bar == 17 && $0.note == 42 })
        XCTAssertTrue(drums.contains { $0.bar == 21 && $0.note == 42 })
        // kick on 1 and the "and" of 3, rimshot backbeat in the verse, snare in the hook
        XCTAssertEqual(Set(drums.filter { $0.bar == 17 && $0.note == 36 }.map(\.beat)), [1, 3.5])
        XCTAssertEqual(Set(drums.filter { $0.bar == 17 && $0.note == 37 }.map(\.beat)), [2, 4])
        XCTAssertTrue(drums.contains { $0.bar == 10 && $0.note == 38 && $0.beat == 2 })
        // ghost 16ths are quiet
        XCTAssertTrue(drums.contains { $0.bar == 21 && $0.beat == 1.25 && $0.velocity < 50 })
        // the band drops out on beat 4 of the bridge's last bar (song bar 48)
        for part in [bass, drums, keys] {
            XCTAssertFalse(part.contains { $0.bar == 48 && $0.beat >= 4 })
            XCTAssertFalse(part.contains { $0.bar == 48 && $0.beat + $0.length > 4.01 })
        }
        // the song ends on one sustained Dm chord
        let last = keys.filter { $0.bar == 56 }
        XCTAssertEqual(Set(last.map { $0.note % 12 }), [2, 5, 9])
        XCTAssertTrue(last.allSatisfy { $0.length > 3.5 })
        XCTAssertEqual(bass.filter { $0.bar == 56 }.count, 1)
        for part in [bass, drums, keys] { XCTAssertTrue(part.allSatisfy { $0.bar >= 1 && $0.bar <= 56 && $0.beat >= 1 && $0.beat < 5 }) }
    }

    func testOtherSheetShapes() throws {
        let p = try SongSheet.parse("""
        **Key:** A major
        **Tempo:** 100 bpm, pop ballad
        ### Verse (4 bars)
        A  E  F#m  D
        ### Chorus (8 bars)
        | D | E | C#m7 F#m | % |
        """)
        XCTAssertEqual(p.key, MusicalKey(root: 9, minor: false))
        XCTAssertEqual(p.tempos.first?.bpm, 100)
        XCTAssertEqual(p.tempos.first?.genre, .ballad)
        XCTAssertEqual(p.sections.map(\.bars), [4, 8])
        XCTAssertEqual(p.chordLine(p.sections[1]), "D E C#m7 C#m7 D E C#m7 C#m7")
        XCTAssertNil(p.groove)
    }

    func testChordSymbols() {
        XCTAssertEqual(SongSheet.chord("Bb")?.0, 10)
        XCTAssertEqual(SongSheet.chord("F#m7")?.1, .min7)
        XCTAssertEqual(SongSheet.chord("Cmaj7")?.1, .maj7)
        XCTAssertEqual(SongSheet.chord("Gsus4")?.1, .sus4)
        XCTAssertEqual(SongSheet.chord("Dm/F")?.0, 2)
        XCTAssertNil(SongSheet.chord("Line"))
        XCTAssertNil(SongSheet.chord("Beat"))
    }

    func testNoChordsIsAnError() {
        XCTAssertThrowsError(try SongSheet.parse("Key: D minor\nTempo: 84 BPM\nJust some words."))
    }

    func testKeyFromFirstChordWhenMissing() throws {
        let p = try SongSheet.parse("[Verse - 4 bars]\n| Em | C | G | D |")
        XCTAssertEqual(p.key, MusicalKey(root: 4, minor: true))
        XCTAssertTrue(p.keyGuessed)
    }
}
