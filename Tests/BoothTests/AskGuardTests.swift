import XCTest
@testable import Booth

/// Ask Booth's checks before anything is sent to Claude (kept in step with windows/tests/Booth.Core.Tests/TokenTests.cs).
final class AskGuardTests: XCTestCase {
    func song(drumsDb: Double = 0, bassMuted: Bool = false) -> Song {
        let key = MusicalKey(root: 2, minor: true)
        var s = Song(title: "Test", vibe: "", folder: "/tmp/booth-test", sessionName: "test",
                     arrangement: Arrangement(key: key, bpm: 84, genre: .lofi, drumStyle: Genre.lofi.defaultDrums, kit: Genre.lofi.defaultKit),
                     vocal: VocalSound.preset("Clean"))
        s.lanes = [Lane(role: .drums, trackId: "d", sound: "kit", levelDb: drumsDb),
                   Lane(role: .bass, trackId: "b", sound: "bass", muted: bassMuted),
                   Lane(role: .keys, trackId: "k", sound: "keys")]
        s.currentVersion = 2
        return s
    }

    let big = (low: 6_000, high: 20_000)
    let budget = Budget(monthlyTokens: 300_000, confirmAbove: 40_000, hardStop: true)

    func entry(_ s: Song, _ prompt: String, tokens: Int, at: Date = Date(), version: Int? = nil) -> UsageEntry {
        UsageEntry(at: at, songId: s.id, song: s.title, model: BoothAgent.model, prompt: prompt,
                   use: TokenUse(input: tokens, output: 0), calls: 1, cost: nil, songVersion: version ?? s.currentVersion)
    }

    // MARK: Free, handled by Booth itself

    func testTransportAndUndoAreFree() {
        let s = song()
        XCTAssertEqual(AskGuard.local("play", song: s)?.kind, .play)
        XCTAssertEqual(AskGuard.local("Stop!", song: s)?.kind, .stop)
        XCTAssertEqual(AskGuard.local("play it from the top", song: s)?.kind, .fromTop)
        XCTAssertEqual(AskGuard.local("undo that", song: s)?.kind, .undo)
    }

    func testQuestionsAboutTheSongAreAnsweredLocally() {
        let s = song()
        let key = AskGuard.local("What key is this in?", song: s)
        XCTAssertEqual(key?.kind, .answer)
        XCTAssertTrue(key?.say.contains("84 BPM") ?? false)
        XCTAssertEqual(AskGuard.local("how long is the song?", song: s)?.kind, .answer)
        XCTAssertEqual(AskGuard.local("what are the chords?", song: s)?.kind, .answer)
    }

    func testLaneLevelsAndMutes() {
        let s = song(drumsDb: -2)
        let louder = AskGuard.local("drums a bit louder", song: s)
        XCTAssertEqual(louder?.kind, .level)
        XCTAssertEqual(louder?.lane, .drums)
        XCTAssertEqual(louder?.db ?? 0, 0, accuracy: 0.001)
        XCTAssertEqual(AskGuard.local("bass way quieter", song: s)?.db ?? 0, -6, accuracy: 0.001)
        XCTAssertEqual(AskGuard.local("mute the bass", song: s)?.kind, .mute)
        XCTAssertNil(AskGuard.local("unmute the bass", song: s), "already unmuted")
        XCTAssertEqual(AskGuard.local("unmute the bass", song: song(bassMuted: true))?.kind, .unmute)
    }

    func testOneTapPhrases() {
        let s = song()
        XCTAssertEqual(AskGuard.local("make it warmer", song: s)?.tap, .warmer)
        XCTAssertEqual(AskGuard.local("strip it back", song: s)?.tap, .stripped)
        XCTAssertNil(AskGuard.local("don't make it warmer", song: s))
    }

    func testRealChangesGoToClaude() {
        let s = song()
        XCTAssertNil(AskGuard.local("drums lighter in verse 2", song: s))
        XCTAssertNil(AskGuard.local("louder drums and quieter bass", song: s))
        XCTAssertNil(AskGuard.local("strings louder", song: s), "no strings lane")
        XCTAssertEqual(AskGuard.check("drums lighter in verse 2", song: s, ledger: UsageLedger(), budget: budget, estimate: big, price: nil).verdict, .send)
    }

    // MARK: Budget and confirmations

    func testTooShortIsNotSent() {
        XCTAssertEqual(AskGuard.check("?", song: song(), ledger: UsageLedger(), budget: budget, estimate: big, price: nil).verdict, .block)
    }

    func testBudgetUsedUpBlocksOrAsks() {
        let s = song()
        var l = UsageLedger()
        l.add(entry(s, "something", tokens: 301_000))
        XCTAssertEqual(AskGuard.check("drums lighter in verse 2", song: s, ledger: l, budget: budget, estimate: big, price: nil).verdict, .block)
        var soft = budget
        soft.hardStop = false
        XCTAssertEqual(AskGuard.check("drums lighter in verse 2", song: s, ledger: l, budget: soft, estimate: big, price: nil).verdict, .confirm)
        // Free asks still work when the budget is used up.
        XCTAssertEqual(AskGuard.check("play", song: s, ledger: l, budget: budget, estimate: big, price: nil).verdict, .local)
    }

    func testLastMonthDoesNotCount() {
        let s = song()
        var l = UsageLedger()
        l.add(entry(s, "old", tokens: 400_000, at: Calendar.current.date(byAdding: .day, value: -40, to: Date())!))
        XCTAssertEqual(AskGuard.check("drums lighter in verse 2", song: s, ledger: l, budget: budget, estimate: big, price: nil).verdict, .send)
    }

    func testRedoAsksFirst() {
        let c = AskGuard.check("Start over with a whole new band", song: song(), ledger: UsageLedger(), budget: budget, estimate: big, price: nil)
        XCTAssertEqual(c.verdict, .confirm)
        XCTAssertTrue(AskGuard.looksLikeRedo("can you redo it"))
        XCTAssertFalse(AskGuard.looksLikeRedo("drums lighter in verse 2"))
    }

    func testSameAskOnUnchangedSongAsksFirst() {
        let s = song()
        var l = UsageLedger()
        l.add(entry(s, "Drums lighter in verse 2!", tokens: 9_000, at: Date().addingTimeInterval(-600)))
        XCTAssertEqual(AskGuard.check("drums lighter in verse 2", song: s, ledger: l, budget: budget, estimate: big, price: nil).verdict, .confirm)
        var changed = s
        changed.currentVersion = 3
        XCTAssertEqual(AskGuard.check("drums lighter in verse 2", song: changed, ledger: l, budget: budget, estimate: big, price: nil).verdict, .send)
    }

    func testBigAskAndNearBudgetAskFirst() {
        let s = song()
        XCTAssertEqual(AskGuard.check("drums lighter in verse 2", song: s, ledger: UsageLedger(), budget: budget, estimate: (10_000, 60_000), price: nil).verdict, .confirm)
        var l = UsageLedger()
        l.add(entry(s, "x", tokens: 290_000))
        XCTAssertEqual(AskGuard.check("drums lighter in verse 2", song: s, ledger: l, budget: budget, estimate: big, price: nil).verdict, .confirm)
    }

    func testEstimateGrowsWithCalls() {
        let one = AskGuard.estimate(systemChars: 3_500, toolChars: 7_000, stateChars: 3_500, promptChars: 40, maxCalls: 1)
        let eight = AskGuard.estimate(systemChars: 3_500, toolChars: 7_000, stateChars: 3_500, promptChars: 40, maxCalls: 8)
        XCTAssertEqual(one.low, eight.low)
        XCTAssertGreaterThan(eight.high, one.high)
    }

    // MARK: Ledger and prices

    func testLedgerRoundTripsAndSumsTheMonth() throws {
        let s = song()
        var l = UsageLedger()
        l.add(entry(s, "a", tokens: 1_000))
        l.add(entry(s, "b", tokens: 2_500))
        let url = FileManager.default.temporaryDirectory.appendingPathComponent("booth-usage-\(UUID()).json")
        l.save(url)
        let back = UsageLedger.load(url)
        XCTAssertEqual(back.month().total, 3_500)
        XCTAssertEqual(back.monthAsks(), 2)
        XCTAssertEqual(back.forSong(s.id).total, 3_500)
        XCTAssertEqual(back.last(for: s.id)?.prompt, "b")
        try? FileManager.default.removeItem(at: url)
    }

    func testPricesAndShortNumbers() {
        let p = Pricing.price("claude-opus-5-5")
        XCTAssertEqual(p?.input, 4)
        XCTAssertEqual(Pricing.cost(TokenUse(input: 1_000_000, output: 0), p) ?? 0, 4, accuracy: 0.0001)
        XCTAssertNil(Pricing.price("gpt-4o"))
        XCTAssertEqual(TokenUse.short(1_500), "1.5k")
        XCTAssertEqual(TokenUse.short(62_000), "62k")
    }

    func testBandReady() {
        var s = song()
        XCTAssertTrue(s.bandReady)
        s.lanes = []
        XCTAssertFalse(s.bandReady)
        s.bandBuilt = true
        XCTAssertTrue(s.bandReady)
    }
}
