import XCTest
@testable import Booth

// Same checks as windows/tests/Booth.Core.Tests/SongNamerTests.cs.
final class SongNamerTests: XCTestCase {
    func testNamesSongsFromVocalFiles() {
        let cases: [(String, String)] = [
            ("dil_e_nadaan-vocal_take3_FINAL.m4a", "Dil e Nadaan"),
            (#"C:\Users\me\Music\Midnight Rain (Acapella).wav"#, "Midnight Rain"),
            ("/Users/me/Desktop/midnightRain_vox_v2.wav", "Midnight Rain"),
            ("01 - Lead Me Home.mp3", "Lead Me Home"),
            ("tum hi ho dry.wav", "Tum Hi Ho"),
            ("SUMMER NIGHTS final mix 2024.wav", "Summer Nights"),
            ("DJ Night.wav", "DJ Night"),
        ]
        for (file, name) in cases { XCTAssertEqual(SongNamer.fromFile(file), name, file) }
    }

    func testGivesUpOnFilesWithNoSongName() {
        for file in ["New Recording 12.m4a", "Audio 3.wav", "vocal.wav", "take_04.wav", "20241220_181530.m4a"] {
            XCTAssertNil(SongNamer.fromFile(file), file)
        }
    }

    func testNamesFromTheVibeOrTheKey() {
        let aMinor = MusicalKey(root: 9, minor: true)
        XCTAssertEqual(SongNamer.fromVibe("Mellow lo-fi for a rainy night. Soft piano, lazy drums.", genre: .lofi, key: aMinor), "Rainy Night")
        XCTAssertEqual(SongNamer.fromVibe("", genre: .lofi, key: aMinor), "Lo-fi in A minor")
        XCTAssertEqual(SongNamer.fromVibe("Soft piano, lazy drums", genre: .lofi, key: aMinor), "Lo-fi in A minor")
    }

    func testProvisionalNamesPerStartMode() {
        XCTAssertEqual(SongNamer.provisional(mode: "file", vibe: "", genre: .lofi, key: nil), "New vocal")
        XCTAssertEqual(SongNamer.provisional(mode: "overSong", vibe: "", genre: .lofi, key: nil), "New cover")
        XCTAssertEqual(SongNamer.provisional(mode: "raw", vibe: "", genre: .lofi, key: nil), "Voice sketch")
        XCTAssertEqual(SongNamer.provisional(mode: "band", vibe: "lo-fi for a rainy night", genre: .lofi,
                                             key: MusicalKey(root: 9, minor: true)), "Rainy Night")
    }

    func testBackingTracksAndDuplicates() {
        XCTAssertEqual(SongNamer.fromBacking("midnight_rain_instrumental.mp3"), "Midnight Rain (my version)")
        XCTAssertEqual(SongNamer.unique("Rainy Night", among: ["rainy night", "Other"]), "Rainy Night 2")
        XCTAssertEqual(SongNamer.unique("Rainy Night", among: ["Rainy Night", "Rainy Night 2"]), "Rainy Night 3")
        XCTAssertEqual(SongNamer.unique("Fresh", among: ["Rainy Night"]), "Fresh")
        XCTAssertNil(SongNamer.clean("   "))
        XCTAssertEqual(SongNamer.clean("  My   new name "), "My new name")
    }

    func testOldSongFilesStillLoad() throws {
        // booth.json written before songs had autoNamed
        let json = #"{"id":"6F9619FF-8B86-D011-B42D-00C04FC964FF","title":"Old","vibe":"","lyrics":"","created":"2026-12-01T10:00:00Z","folder":"/tmp/Old","sessionName":"Old","arrangement":ARR,"vocal":{"name":"Clean","tone":0.5,"smooth":0.4,"echo":0,"space":0.12},"lanes":[],"takes":[],"versions":[],"currentVersion":0,"bandBuilt":false,"mastered":false}"#
        let arr = String(data: try Library.encoder.encode(Arrangement(key: MusicalKey(root: 9, minor: true), bpm: 85, genre: .lofi,
                                                                      drumStyle: Genre.lofi.defaultDrums, kit: Genre.lofi.defaultKit)), encoding: .utf8)!
        let song = try Library.decoder.decode(Song.self, from: Data(json.replacingOccurrences(of: "ARR", with: arr).utf8))
        XCTAssertEqual(song.title, "Old")
        XCTAssertNil(song.autoNamed)
    }
}
