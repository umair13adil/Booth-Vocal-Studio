import Foundation

// Ask Booth's token awareness: what a request used, what it cost, the monthly budget, and the checks Booth runs
// before sending anything to Claude. Same rules as windows/src/Booth.Core/Agent/AskGuard.cs and TokenUsage.cs.

/// Tokens one Ask Booth request used, summed over every model call it made.
struct TokenUse: Codable, Equatable {
    var input = 0
    var output = 0
    var cacheRead = 0
    var cacheWrite = 0
    var total: Int { input + output + cacheRead + cacheWrite }
    static let zero = TokenUse()
    static func + (a: TokenUse, b: TokenUse) -> TokenUse {
        TokenUse(input: a.input + b.input, output: a.output + b.output, cacheRead: a.cacheRead + b.cacheRead, cacheWrite: a.cacheWrite + b.cacheWrite)
    }
    /// From a Messages API `usage` object.
    init(usage: [String: Any]?) {
        func n(_ k: String) -> Int { (usage?[k] as? NSNumber)?.intValue ?? 0 }
        self.init(input: n("input_tokens"), output: n("output_tokens"), cacheRead: n("cache_read_input_tokens"), cacheWrite: n("cache_creation_input_tokens"))
    }
    init(input: Int = 0, output: Int = 0, cacheRead: Int = 0, cacheWrite: Int = 0) {
        self.input = input; self.output = output; self.cacheRead = cacheRead; self.cacheWrite = cacheWrite
    }

    /// "12.4k", "830", "1.2M".
    static func short(_ n: Int) -> String {
        switch n {
        case 1_000_000...: return String(format: "%.1fM", Double(n) / 1_000_000).replacingOccurrences(of: ".0M", with: "M")
        case 10_000...: return "\(Int((Double(n) / 1000).rounded()))k"
        case 1_000...: return String(format: "%.1fk", Double(n) / 1000).replacingOccurrences(of: ".0k", with: "k")
        default: return "\(n)"
        }
    }
}

/// US dollars per million tokens.
struct Price { var input: Double; var output: Double; var cacheRead: Double; var cacheWrite: Double }

enum Pricing {
    private static let claude: [(String, Price)] = [
        ("claude-opus-5-5", Price(input: 4, output: 20, cacheRead: 0.20, cacheWrite: 5)),
        ("claude-opus-5", Price(input: 5, output: 25, cacheRead: 0.50, cacheWrite: 6.25)),
        ("claude-opus-4", Price(input: 5, output: 25, cacheRead: 0.50, cacheWrite: 6.25)),
        ("claude-sonnet-5", Price(input: 2, output: 10, cacheRead: 0.10, cacheWrite: 2.5)),
        ("claude-sonnet-4", Price(input: 3, output: 15, cacheRead: 0.30, cacheWrite: 3.75)),
        ("claude-haiku-5", Price(input: 0.10, output: 0.50, cacheRead: 0.01, cacheWrite: 0.125)),
        ("claude-haiku-4", Price(input: 1, output: 5, cacheRead: 0.10, cacheWrite: 1.25)),
        ("claude-fable-5-2", Price(input: 8, output: 40, cacheRead: 0.20, cacheWrite: 10)),
        ("claude-fable-5", Price(input: 10, output: 50, cacheRead: 1, cacheWrite: 12.5)),
    ]
    static func price(_ model: String) -> Price? { claude.first { model.lowercased().hasPrefix($0.0) }?.1 }
    static func cost(_ u: TokenUse, _ p: Price?) -> Double? {
        guard let p else { return nil }
        return (Double(u.input) * p.input + Double(u.output) * p.output + Double(u.cacheRead) * p.cacheRead + Double(u.cacheWrite) * p.cacheWrite) / 1_000_000
    }
    static func money(_ usd: Double?) -> String {
        guard let usd else { return "" }
        return usd < 0.01 ? "<$0.01" : String(format: "$%.2f", usd)
    }
}

/// One Ask Booth request, as kept in the usage log.
struct UsageEntry: Codable, Equatable {
    var at = Date()
    var songId: UUID
    var song: String
    var model: String
    var prompt: String
    var use: TokenUse
    var calls: Int
    var cost: Double?
    /// The song's version before the ask, to spot a repeated question on an unchanged song.
    var songVersion: Int
}

/// How much Ask Booth may spend (Booth › Settings).
struct Budget {
    var monthlyTokens = 300_000
    var confirmAbove = 40_000
    var hardStop = true

    static var current: Budget {
        let d = UserDefaults.standard
        return Budget(monthlyTokens: d.object(forKey: "budgetMonthlyK") == nil ? 300_000 : d.integer(forKey: "budgetMonthlyK") * 1000,
                      confirmAbove: d.object(forKey: "budgetConfirmK") == nil ? 40_000 : d.integer(forKey: "budgetConfirmK") * 1000,
                      hardStop: d.object(forKey: "budgetHardStop") == nil ? true : d.bool(forKey: "budgetHardStop"))
    }
}

/// Every Ask Booth request with the tokens it used, in ~/Library/Application Support/Booth/usage.json.
struct UsageLedger: Codable {
    var entries: [UsageEntry] = []

    static var file: URL {
        let dir = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0].appendingPathComponent("Booth")
        return dir.appendingPathComponent("usage.json")
    }

    static func load(_ url: URL = file) -> UsageLedger {
        guard let d = try? Data(contentsOf: url) else { return UsageLedger() }
        let dec = JSONDecoder()
        dec.dateDecodingStrategy = .iso8601
        return (try? dec.decode(UsageLedger.self, from: d)) ?? UsageLedger()
    }

    func save(_ url: URL = file) {
        try? FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        let enc = JSONEncoder()
        enc.dateEncodingStrategy = .iso8601
        enc.outputFormatting = .prettyPrinted
        try? enc.encode(self).write(to: url, options: .atomic)
    }

    mutating func add(_ e: UsageEntry) {
        entries.append(e)
        let yearAgo = Calendar.current.date(byAdding: .year, value: -1, to: Date()) ?? .distantPast
        entries.removeAll { $0.at < yearAgo }
    }

    private func inMonth(_ now: Date) -> [UsageEntry] {
        let cal = Calendar.current
        return entries.filter { cal.isDate($0.at, equalTo: now, toGranularity: .month) }
    }
    private static func sum(_ es: [UsageEntry]) -> TokenUse { es.reduce(.zero) { $0 + $1.use } }
    private static func money(_ es: [UsageEntry]) -> Double? { es.contains { $0.cost != nil } ? es.reduce(0) { $0 + ($1.cost ?? 0) } : nil }

    func month(_ now: Date = Date()) -> TokenUse { Self.sum(inMonth(now)) }
    func monthCost(_ now: Date = Date()) -> Double? { Self.money(inMonth(now)) }
    func monthAsks(_ now: Date = Date()) -> Int { inMonth(now).count }
    func forSong(_ id: UUID) -> TokenUse { Self.sum(entries.filter { $0.songId == id }) }
    func songCost(_ id: UUID) -> Double? { Self.money(entries.filter { $0.songId == id }) }
    func last(for id: UUID) -> UsageEntry? { entries.last { $0.songId == id } }
    func left(_ b: Budget, _ now: Date = Date()) -> Int { max(0, b.monthlyTokens - month(now).total) }
}

/// Something Booth can do or answer itself, without Claude.
struct LocalAction: Equatable {
    enum Kind: Equatable { case play, stop, fromTop, undo, level, mute, unmute, oneTap, answer }
    var kind: Kind
    var say: String
    var lane: LaneRole? = nil
    var tap: OneTap? = nil
    var db: Double = 0
}

struct AskCheck {
    enum Verdict: Equatable { case send, local, confirm, block }
    var verdict: Verdict
    var title = ""
    var message = ""
    var local: LocalAction? = nil
    var estimate: (low: Int, high: Int) = (0, 0)
}

/// The checks Booth runs before every Ask Booth request, so the singer doesn't spend tokens by accident.
enum AskGuard {
    /// Rough token range: system prompt, tools and song state are sent once per model call; a change usually takes 2 calls.
    static func estimate(systemChars: Int, toolChars: Int, stateChars: Int, promptChars: Int, maxCalls: Int = 4) -> (low: Int, high: Int) {
        let perCall = Int((Double(systemChars + toolChars + stateChars + promptChars) / 3.5).rounded(.up))
        return (2 * perCall + 700, maxCalls * perCall + (maxCalls * (maxCalls - 1) / 2) * 400 + maxCalls * 1500)
    }

    static func normalize(_ s: String) -> String {
        let allowed = CharacterSet.letters.union(.decimalDigits).union(CharacterSet(charactersIn: "' "))
        let cleaned = String(String.UnicodeScalarView(s.lowercased().unicodeScalars.map { allowed.contains($0) ? $0 : " " }))
        return cleaned.split(separator: " ").joined(separator: " ")
    }

    private static func matches(_ pattern: String, _ s: String) -> Bool { s.range(of: pattern, options: .regularExpression) != nil }
    private static let redo = #"\b(redo|re do|start over|start again|from scratch|rebuild|re build|remake|re make|scrap|whole new|completely new|completely different|new song|rewrite (it|everything|the whole)|do it all again|try again from)\b"#
    private static let sectional = #"\b(verse|chorus|intro|outro|bridge|bar|bars|section|hook|ending|beginning|second|third|last|first)\b"#
    private static let compound = #"\b(and|then|but|also|plus|while|except|only)\b"#
    private static let negation = #"\b(less|not|dont|don't|no|never|undo)\b"#

    static func looksLikeRedo(_ prompt: String) -> Bool { matches(redo, normalize(prompt)) }

    private static let laneWords: [(String, LaneRole)] = [
        ("vocals", .vocal), ("vocal", .vocal), ("voice", .vocal), ("singing", .vocal), ("me", .vocal),
        ("keys", .keys), ("piano", .keys), ("keyboard", .keys), ("synth", .keys),
        ("bass", .bass), ("bassline", .bass),
        ("drums", .drums), ("drum", .drums), ("beat", .drums), ("kit", .drums), ("percussion", .drums),
        ("pad", .pad), ("strings", .pad), ("backing", .backing),
    ]
    private static let up: Set<String> = ["louder", "up", "more", "boost", "raise", "increase", "bigger", "higher", "forward", "loud"]
    private static let down: Set<String> = ["quieter", "softer", "down", "lower", "reduce", "decrease", "quiet", "soft", "back", "lighter", "smaller"]

    /// Requests Booth handles itself: transport, undo, a level up or down, mute, one-tap changes, questions about the song.
    static func local(_ prompt: String, song: Song) -> LocalAction? {
        let p = normalize(prompt)
        let words = p.split(separator: " ").map(String.init)
        guard !words.isEmpty else { return nil }
        func has(_ ws: String...) -> Bool { ws.contains { words.contains($0) } }
        func phrase(_ ph: String) -> Bool { " \(p) ".contains(" \(ph) ") }
        let a = song.arrangement

        let question = prompt.trimmingCharacters(in: .whitespaces).hasSuffix("?") || has("what", "whats", "what's", "which", "how", "tell")
        if question {
            if has("key", "scale") { return LocalAction(kind: .answer, say: "Your song is in \(a.key.longName), at \(a.bpm) BPM.") }
            if has("tempo", "bpm", "fast", "speed") { return LocalAction(kind: .answer, say: "\(a.bpm) BPM, \(a.genre.rawValue.lowercased()) feel.") }
            if has("long", "length", "duration", "minutes") {
                let secs = Int(Double(a.totalBars) * a.barSeconds)
                return LocalAction(kind: .answer, say: "About \(secs / 60):\(String(format: "%02d", secs % 60)), \(a.totalBars) bars.")
            }
            if has("chords", "chord", "progression") {
                var seen = Set<String>()
                let lines = a.sections.filter { seen.insert($0.name.trimmingCharacters(in: CharacterSet(charactersIn: " 1234"))).inserted }
                    .map { s -> String in
                        var names: [String] = []
                        for c in a.chords(for: s) { let n = c.name(in: a.key); if !names.contains(n) { names.append(n) } }
                        return "\(s.name): \(names.joined(separator: " "))"
                    }
                return LocalAction(kind: .answer, say: lines.joined(separator: "\n"))
            }
            if has("sections", "structure", "parts", "form", "arrangement") {
                return LocalAction(kind: .answer, say: a.sections.map { "\($0.name) (\($0.bars))" }.joined(separator: " · "))
            }
            return nil
        }

        if words.count > 9 || matches(compound, p) { return nil }

        if ["play", "play it", "play the song", "play song", "listen", "let me hear it", "play it back"].contains(p) { return LocalAction(kind: .play, say: "Playing.") }
        if ["stop", "pause", "stop it", "pause it"].contains(p) { return LocalAction(kind: .stop, say: "Stopped.") }
        if phrase("from the top") || ["restart", "play from the start", "play from start"].contains(p) { return LocalAction(kind: .fromTop, say: "From the top.") }
        if ["undo", "undo that", "go back", "undo it", "take that back", "revert"].contains(p) {
            return LocalAction(kind: .undo, say: "Undone. You're back on the version before.")
        }

        if !matches(negation, p) {
            var tap: OneTap?
            if has("upbeat", "busier", "energetic") || phrase("more energy") || phrase("more groove") { tap = .upbeat }
            else if has("warmer", "warm") { tap = .warmer }
            else if has("stripped", "strip") || phrase("strip it back") || phrase("strip back") { tap = .stripped }
            else if phrase("new chords") || phrase("different chords") || phrase("change the chords") || phrase("change chords") || phrase("other chords") { tap = .newChords }
            else if phrase("chorus lift") || phrase("lift the chorus") || p == "lift" { tap = .lift }
            else if phrase("add strings") || p == "strings" { tap = .strings }
            else if has("radio") { tap = .radio }
            if let tap { return LocalAction(kind: .oneTap, say: "\(tap.rawValue).", tap: tap) }
        }

        if matches(sectional, p) { return nil }
        guard let role = laneWords.first(where: { words.contains($0.0) })?.1, let lane = song.lane(role) else { return nil }
        let name = role.title

        if has("unmute") || phrase("bring back") || phrase("turn on") {
            return lane.muted ? LocalAction(kind: .unmute, say: "\(name) is back.", lane: role) : nil
        }
        if has("mute", "silence", "remove", "kill") || phrase("turn off") || phrase("take out") {
            return LocalAction(kind: .mute, say: "\(name) muted. Say \"unmute \(role.rawValue)\" to bring it back.", lane: role)
        }
        let amount: Double = has("lot", "much", "way", "loads") ? 6 : has("bit", "little", "slightly", "touch", "tad") ? 2 : 3
        let isUp = words.contains { up.contains($0) }
        let isDown = words.contains { down.contains($0) }
        guard isUp != isDown else { return nil }
        let db = max(-40, min(6, lane.levelDb + (isUp ? amount : -amount)))
        return LocalAction(kind: .level, say: "\(name) \(isUp ? "up" : "down") \(Int(amount)) dB.", lane: role, db: db)
    }

    static func check(_ prompt: String, song: Song, ledger: UsageLedger, budget: Budget, estimate: (low: Int, high: Int),
                      price: Price?, now: Date = Date()) -> AskCheck {
        let p = normalize(prompt)
        if p.count < 3 {
            return AskCheck(verdict: .block, title: "Tell Booth a bit more", message: "Say what you'd like to change, for example \"drums lighter in verse 2\".")
        }
        if let l = local(prompt, song: song) { return AskCheck(verdict: .local, local: l) }

        func cost(_ t: Int) -> String {
            guard let price else { return "\(TokenUse.short(t)) tokens" }
            return "\(TokenUse.short(t)) tokens (about \(Pricing.money(Pricing.cost(TokenUse(input: t * 4 / 5, output: t / 5), price))))"
        }
        let range = "\(TokenUse.short(estimate.low))–\(cost(estimate.high))"
        let used = ledger.month(now).total
        let left = max(0, budget.monthlyTokens - used)

        if budget.monthlyTokens > 0 && left <= 0 {
            return budget.hardStop
                ? AskCheck(verdict: .block, title: "Monthly AI budget used up",
                           message: "Ask Booth has used \(TokenUse.short(used)) of your \(TokenUse.short(budget.monthlyTokens)) tokens this month, so Booth won't send more. One-tap changes, sliders and sounds still work and cost nothing. Raise the budget in Settings if you want more.")
                : AskCheck(verdict: .confirm, title: "Over your monthly AI budget",
                           message: "You've used \(TokenUse.short(used)) of \(TokenUse.short(budget.monthlyTokens)) tokens this month. This ask would use about \(range).", estimate: estimate)
        }
        var reasons: [String] = []
        var title = ""
        if budget.monthlyTokens > 0 && estimate.high > left {
            title = "This could go over your budget"
            reasons.append("You have \(TokenUse.short(left)) tokens left this month and this ask could use up to \(cost(estimate.high)).")
        }
        if looksLikeRedo(prompt) {
            if title.isEmpty { title = "Redo the song?" }
            reasons.append("This sounds like redoing the song, which replaces what you have and takes the most tokens. Your current version stays in the version tabs, so you can always go back.")
        }
        if let last = ledger.last(for: song.id), normalize(last.prompt) == p, last.songVersion == song.currentVersion, now.timeIntervalSince(last.at) < 6 * 3600 {
            if title.isEmpty { title = "Ask the same thing again?" }
            let mins = Int(now.timeIntervalSince(last.at) / 60)
            let ago = mins < 1 ? "just now" : mins < 60 ? "\(mins) min ago" : "\(mins / 60) h ago"
            reasons.append("You asked exactly this \(ago) and nothing has changed since. Asking again uses about \(TokenUse.short(last.use.total)) tokens more.")
        }
        if reasons.isEmpty && budget.confirmAbove > 0 && estimate.high > budget.confirmAbove {
            title = "This one looks big"
            reasons.append("Booth expects about \(range) for this ask, above the \(TokenUse.short(budget.confirmAbove)) you set to check first.")
        }
        if !reasons.isEmpty {
            return AskCheck(verdict: .confirm, title: title, message: reasons.joined(separator: "\n\n") + "\n\nEstimate: \(range).", estimate: estimate)
        }
        return AskCheck(verdict: .send, estimate: estimate)
    }
}
