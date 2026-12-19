import Foundation

/// A tempo the sheet offers, with the genre Booth plays it in.
struct TempoOption: Codable, Hashable, Identifiable {
    var bpm: Int
    var label: String
    var genre: Genre
    var id: Int { bpm }
}

/// What Booth understood from a song sheet (the kind Gemini, ChatGPT or Claude writes:
/// key, tempo, rhythm feel, and sections with one chord per bar and lyric cues).
struct SheetPlan: Codable, Equatable {
    var title: String?
    var key: MusicalKey
    var keyGuessed = false
    var tempos: [TempoOption]
    var timeSignature = "4/4"
    var groove: Groove?
    var swing = false
    var sections: [Section]
    var chords: [Chord]          // one per bar, whole song
    var keysSound: String
    /// Things Booth noticed and the singer should know (capo tip, what it can't play yet).
    var notes: [String] = []

    var totalBars: Int { sections.map(\.bars).reduce(0, +) }

    /// The song title to suggest: the sheet's title, or the first lyric line.
    var suggestedTitle: String {
        if let t = title, !t.isEmpty { return t }
        if let first = sections.lazy.compactMap({ $0.cues?.lines.first?.text }).first {
            let cleaned = first.replacingOccurrences(of: "...", with: "").replacingOccurrences(of: "…", with: "")
                .trimmingCharacters(in: .whitespacesAndNewlines.union(.punctuationCharacters))
            if !cleaned.isEmpty, cleaned.count <= 40, !cleaned.lowercased().hasPrefix("repeat") { return cleaned }
        }
        return "From my song sheet"
    }

    func arrangement(tempo: TempoOption) -> Arrangement {
        var a = Arrangement(key: key, bpm: tempo.bpm, genre: tempo.genre,
                            drumStyle: tempo.genre.defaultDrums, kit: tempo.genre.defaultKit)
        a.sections = sections
        a.customChords = chords
        a.groove = groove
        a.swing = swing ? 0.55 : 0.15
        a.fills = 0.35
        return a
    }

    /// The lyric sheet the Record screen shows: section by section, with the sheet's singing tips.
    var lyricsText: String {
        sections.compactMap { s -> String? in
            guard let lines = s.cues?.lines, !lines.isEmpty else { return nil }
            let body = lines.map { l in l.hint.map { "\(l.text)  (\($0))" } ?? l.text }.joined(separator: "\n")
            return "[\(s.name)]\n\(body)"
        }.joined(separator: "\n\n")
    }

    /// One line per section for the preview: "Hook · 8 bars · Dm Dm Bb Bb Gm Gm C A7".
    func chordLine(_ s: Section) -> String {
        let bars = (s.startBar..<s.endBar).compactMap { $0 - 1 < chords.count ? chords[$0 - 1].name(in: key) : nil }
        return bars.joined(separator: " ")
    }
}

enum SheetError: LocalizedError, Equatable {
    case noChords
    var errorDescription: String? {
        "Booth couldn't find any chords in that sheet. Paste the part with the sections and chord rows, like | Dm | Bb | Gm | A7 |."
    }
}

enum SongSheet {
    // MARK: - Entry point

    static func parse(_ raw: String) throws -> SheetPlan {
        var title: String?
        var key: MusicalKey?
        var tempos: [TempoOption] = []
        var timeSig = "4/4"
        var feel = ""
        var swing = false
        var notes: [String] = []

        struct Draft {
            var name: String
            var kind: Section.Kind
            var declared: [Int]
            var barCount = 0
            var lastRowAt = 1
            var cues = SectionCues()
        }
        var drafts: [Draft] = []
        // Chords stay absolute (pitch class, quality; nil = repeat the previous bar) until the key is known.
        var absRows: [Int: [[(Int, Quality)?]]] = [:]

        for rawLine in raw.components(separatedBy: .newlines) {
            let line = clean(rawLine)
            if line.isEmpty { continue }
            let lower = line.lowercased()

            if let h = header(line) {
                drafts.append(Draft(name: h.name, kind: h.kind, declared: h.bars))
                if let note = h.note { applyCue(note, to: &drafts[drafts.count - 1].cues, isLyric: false) }
                continue
            }

            if let row = chordRow(line) {
                if drafts.isEmpty { drafts.append(Draft(name: "Verse", kind: .verse, declared: [])) }
                let i = drafts.count - 1
                var expanded: [(Int, Quality)?] = []
                for _ in 0..<row.repeats { expanded += row.bars }
                absRows[i, default: []].append(expanded)
                drafts[i].lastRowAt = drafts[i].barCount + 1
                drafts[i].barCount += expanded.count
                if row.split { notes.append("Some bars have two chords. Booth plays the first chord of each bar.") }
                continue
            }

            if drafts.isEmpty {
                // Track specs above the first section
                if let v = value(lower, line, labels: ["title", "song title", "song"]) , title == nil {
                    title = v.trimmingCharacters(in: CharacterSet(charactersIn: "\"“”' "))
                }
                if lower.hasPrefix("key") || lower.contains("key:") {
                    key = parseKey(line) ?? key
                    if lower.contains("capo"), let tip = line.components(separatedBy: "|").last?.trimmingCharacters(in: .whitespaces),
                       tip.lowercased().contains("capo") {
                        notes.append("Guitar tip from the sheet: \(tip.replacingOccurrences(of: "Alternative ", with: "")).")
                    }
                }
                if lower.contains("bpm") || lower.hasPrefix("tempo") {
                    tempos += parseTempos(line).filter { t in !tempos.contains { $0.bpm == t.bpm } }
                }
                if lower.hasPrefix("time signature") || lower.hasPrefix("meter") || lower.hasPrefix("time:") {
                    if let m = firstMatch(#"(\d{1,2})\s*/\s*(\d{1,2})"#, line) { timeSig = "\(m[1])/\(m[2])" }
                }
                if lower.contains("swing") { swing = true }
                if lower.hasPrefix("rhythm") || lower.hasPrefix("feel") || lower.hasPrefix("groove") || lower.hasPrefix("drums")
                    || lower.hasPrefix("beat") || lower.hasPrefix("percussion") {
                    feel += " " + line
                }
                continue
            }

            // Inside a section: a production note or a lyric cue.
            let i = drafts.count - 1
            let isNote = ["instrumentation", "production", "cue", "note", "arrangement", "mix", "drums", "texture", "sound", "vibe"]
                .contains { lower.hasPrefix($0) }
            if isNote {
                let text = line.split(separator: ":", maxSplits: 1).last.map(String.init)?.trimmingCharacters(in: .whitespaces) ?? line
                drafts[i].cues.notes.append(text)
                applyCue(text, to: &drafts[i].cues, isLyric: false)
            } else {
                drafts[i].cues.lines.append(lyricCue(line, bar: drafts[i].lastRowAt))
                applyCue(line, to: &drafts[i].cues, isLyric: true)
            }
        }

        guard absRows.values.contains(where: { $0.contains { $0.contains { $0 != nil } } }) else { throw SheetError.noChords }

        // Key: from the sheet, else the first chord of the song.
        var keyGuessed = false
        if key == nil {
            let first = drafts.indices.lazy.compactMap { absRows[$0]?.lazy.flatMap { $0 }.compactMap { $0 }.first }.first
            if let f = first {
                key = MusicalKey(root: f.0, minor: f.1 == .min || f.1 == .min7)
                keyGuessed = true
            }
        }
        let songKey = key ?? MusicalKey(root: 9, minor: true)

        // Sections with their bars and chords.
        var sections: [Section] = []
        var chords: [Chord] = []
        var bar = 1
        var previous = Chord(degree: 0, quality: songKey.minor ? .min : .maj)
        for (i, d) in drafts.enumerated() {
            var sectionChords: [Chord] = []
            for r in absRows[i] ?? [] {
                for c in r {
                    if let c { previous = Chord(degree: ((c.0 - songKey.root) % 12 + 12) % 12, quality: c.1) }
                    sectionChords.append(previous)
                }
            }
            let written = sectionChords.count
            var bars = written
            if let target = targetBars(declared: d.declared, written: written) { bars = target }
            if bars == 0 { continue }
            if sectionChords.isEmpty { sectionChords = [previous] }
            if bars != written && written > 0 && !d.declared.isEmpty && bars < written {
                notes.append("\(d.name) is marked \(d.declared.map(String.init).joined(separator: " or ")) bars but has \(written) bars of chords. Booth plays all \(written).")
                bars = written
            }
            let filled = (0..<bars).map { sectionChords[$0 % sectionChords.count] }
            var cues = d.cues
            cues.lines = cues.lines.map { var l = $0; l.bar = min(max(1, l.bar), bars); return l }
            sections.append(Section(name: d.name, startBar: bar, bars: bars, kind: d.kind, cues: cues))
            chords += filled
            bar += bars
        }
        guard !sections.isEmpty else { throw SheetError.noChords }

        // Tempo and genre.
        if tempos.isEmpty {
            let genre = genreFrom(raw.lowercased()) ?? .lofi
            tempos = [TempoOption(bpm: genre.defaultBPM, label: "Booth's pick for \(genre.rawValue)", genre: genre)]
            notes.append("The sheet has no tempo, so Booth picked \(genre.defaultBPM) BPM.")
        }

        if timeSig != "4/4" {
            notes.append("The sheet is in \(timeSig). Booth plays every song in 4/4 for now.")
        }
        let groove = parseGroove(feel)
        let allText = raw.lowercased()
        if allText.contains("vinyl") || allText.contains("room texture") {
            notes.append("Booth doesn't add vinyl or room texture yet. Your keys and drums carry the intro.")
        }
        if allText.contains("tabla") {
            notes.append("No tabla in Booth's kit yet: the tabla ghost notes are played on soft hats and rimshots.")
        }
        if keyGuessed { notes.append("The sheet doesn't name a key, so Booth took \(songKey.longName) from the first chord.") }

        return SheetPlan(title: title, key: songKey, keyGuessed: keyGuessed, tempos: tempos, timeSignature: timeSig,
                         groove: groove, swing: swing, sections: sections, chords: chords,
                         keysSound: keysSound(raw.lowercased(), genre: tempos[0].genre), notes: unique(notes))
    }

    // MARK: - Lines

    /// Strips Markdown and bullets, and normalises dashes and quotes.
    static func clean(_ s: String) -> String {
        var t = s.replacingOccurrences(of: "**", with: "").replacingOccurrences(of: "__", with: "")
            .replacingOccurrences(of: "&amp;", with: "&").replacingOccurrences(of: "&quot;", with: "\"")
            .replacingOccurrences(of: "&#34;", with: "\"").replacingOccurrences(of: "&#39;", with: "'")
            .replacingOccurrences(of: "“", with: "\"").replacingOccurrences(of: "”", with: "\"")
            .replacingOccurrences(of: "’", with: "'").replacingOccurrences(of: "\t", with: " ")
            .trimmingCharacters(in: .whitespaces)
        while let f = t.first, "#>".contains(f) { t.removeFirst(); t = t.trimmingCharacters(in: .whitespaces) }
        for bullet in ["* ", "- ", "• ", "+ "] where t.hasPrefix(bullet) {
            t = String(t.dropFirst(bullet.count)).trimmingCharacters(in: .whitespaces)
        }
        if t.hasPrefix("*") && !t.hasPrefix("**") { t = String(t.dropFirst()).trimmingCharacters(in: .whitespaces) }
        return t
    }

    struct Header { var name: String; var kind: Section.Kind; var bars: [Int]; var note: String? }

    static let sectionWords = ["intro", "verse", "hook", "chorus", "bridge", "outro", "pre-chorus", "prechorus", "refrain",
                               "matla", "maqta", "antara", "mukhda", "interlude", "breakdown", "drop", "coda", "ending", "instrumental", "solo", "tag"]

    static func header(_ line: String) -> Header? {
        var body: String
        var note: String?
        if line.hasPrefix("[") {
            guard let close = line.firstIndex(of: "]") else { return nil }
            body = String(line[line.index(after: line.startIndex)..<close])
            let rest = line[line.index(after: close)...].trimmingCharacters(in: .whitespaces)
            if !rest.isEmpty { note = rest }
        } else {
            let lower = line.lowercased()
            guard !line.contains("|"), line.count <= 70,
                  sectionWords.contains(where: { lower.hasPrefix($0) || lower.hasPrefix("final " + $0) || lower.hasPrefix("last " + $0) })
            else { return nil }
            // "Verse 1 (8 bars)" or "Chorus: 8 bars" but not "Chorus anchor is ..." prose
            guard firstMatch(#"\d+\s*bars?"#, lower) != nil || line.hasSuffix(":") || line.split(separator: " ").count <= 4 else { return nil }
            body = line.hasSuffix(":") ? String(line.dropLast()) : line
        }
        let lowerBody = body.lowercased()
        var bars: [Int] = []
        if let m = firstMatch(#"(\d+)(?:\s*(?:or|/|-|–|to)\s*(\d+))?\s*bars?"#, lowerBody) {
            bars = [m[1], m[2]].compactMap { Int($0) }
        }
        // Name: drop the bar count, then anything after a dash.
        var name = body
        for sep in [" — ", " – ", " - ", "—", "–"] {
            if let r = name.range(of: sep) { name = String(name[..<r.lowerBound]); break }
        }
        if let r = name.range(of: #"[\(:]?\s*\d+\s*(?:or\s*\d+\s*)?bars?\)?"#, options: [.regularExpression, .caseInsensitive]) {
            name.removeSubrange(r)
        }
        name = name.trimmingCharacters(in: .whitespaces.union(CharacterSet(charactersIn: ":-")))
        if let p = name.range(of: " (") { name = String(name[..<p.lowerBound]) }
        name = name.trimmingCharacters(in: .whitespaces)
        if name.isEmpty { name = "Section" }
        if name.count > 30 { name = String(name.prefix(30)).trimmingCharacters(in: .whitespaces) }
        return Header(name: name, kind: kind(of: lowerBody), bars: bars, note: note)
    }

    static func kind(of name: String) -> Section.Kind {
        let n = name.lowercased()
        if n.contains("intro") { return .intro }
        if n.contains("outro") || n.contains("coda") || n.contains("ending") { return .outro }
        if n.contains("bridge") || n.contains("peak") || n.contains("middle 8") || n.contains("breakdown") { return .bridge }
        if n.contains("pre-chorus") || n.contains("prechorus") || n.contains("pre chorus") { return .verse }
        if ["chorus", "hook", "matla", "maqta", "refrain", "mukhda", "drop"].contains(where: n.contains) { return .chorus }
        return .verse
    }

    struct Row { var bars: [(Int, Quality)?]; var repeats: Int; var split: Bool }

    /// "| Dm | Bb | Gm | A7 | (x2)" or "Dm  Bb  Gm  A7". nil when the line isn't only chords.
    static func chordRow(_ line: String) -> Row? {
        var text = line
        var repeats = 1
        if let m = firstMatch(#"[\(\[]?\s*[x×]\s*(\d+)\s*[\)\]]?\s*$"#, text.lowercased()), let n = Int(m[1]),
           let r = text.range(of: #"[\(\[]?\s*[x×]\s*\d+\s*[\)\]]?\s*$"#, options: [.regularExpression, .caseInsensitive]) {
            repeats = max(1, min(8, n))
            text.removeSubrange(r)
        } else if let m = firstMatch(#"[\(\[]\s*(\d+)\s*[x×]\s*[\)\]]\s*$"#, text.lowercased()), let n = Int(m[1]),
                  let r = text.range(of: #"[\(\[]\s*\d+\s*[x×]\s*[\)\]]\s*$"#, options: .regularExpression) {
            repeats = max(1, min(8, n))
            text.removeSubrange(r)
        }
        let cells: [String]
        if text.contains("|") {
            cells = text.split(separator: "|").map { $0.trimmingCharacters(in: .whitespaces) }.filter { !$0.isEmpty }
        } else {
            cells = text.split(whereSeparator: { $0 == " " || $0 == "," }).map(String.init).filter { !$0.isEmpty }
            guard cells.count >= 2 else { return nil }
        }
        guard !cells.isEmpty else { return nil }
        var bars: [(Int, Quality)?] = []
        var split = false
        for cell in cells {
            let tokens = cell.split(separator: " ").map(String.init).filter { !$0.isEmpty }
            guard let first = tokens.first else { continue }
            if ["%", "-", "/", "//", "n.c.", "nc", "n.c", "~"].contains(first.lowercased()) {
                bars.append(nil)
            } else if let c = chord(first) {
                bars.append(c)
            } else {
                return nil
            }
            if tokens.count > 1 {
                guard tokens.dropFirst().allSatisfy({ chord($0) != nil || ["%", "-", "/"].contains($0) }) else { return nil }
                if text.contains("|") { split = true } else { return nil }
            }
        }
        guard bars.contains(where: { $0 != nil }) else { return nil }
        return Row(bars: bars, repeats: repeats, split: split)
    }

    static let letters: [Character: Int] = ["C": 0, "D": 2, "E": 4, "F": 5, "G": 7, "A": 9, "B": 11]

    /// "Dm", "Bb", "A7", "F#m7", "Cmaj7", "Gsus4", "Dm/F". Returns (pitch class, quality).
    static func chord(_ token: String) -> (Int, Quality)? {
        var t = Substring(token.trimmingCharacters(in: CharacterSet(charactersIn: "()[],.")))
        guard let l = t.first, let base = letters[l] else { return nil }
        t = t.dropFirst()
        var pc = base
        if let a = t.first, "#♯".contains(a) { pc += 1; t = t.dropFirst() }
        else if let a = t.first, "b♭".contains(a) { pc -= 1; t = t.dropFirst() }
        if let slash = t.firstIndex(of: "/") {
            let bass = t[t.index(after: slash)...]
            guard let bl = bass.first, letters[bl] != nil, bass.count <= 2 else { return nil }
            t = t[..<slash]
        }
        let q = String(t)
        let quality: Quality
        switch q {
        case "", "maj", "M", "6", "add9", "add2", "aug", "+", "5", "69", "6/9": quality = .maj
        case "maj7", "M7", "Δ", "Δ7", "maj9", "M9", "ma7", "maj13": quality = .maj7
        case "m", "min", "mi", "-", "m6", "madd9", "m(add9)": quality = .min
        case "m7", "min7", "mi7", "-7", "m9", "m11", "min9", "m7b5", "ø", "ø7": quality = .min7
        case "7", "9", "11", "13", "7b9", "7#9", "dom7", "7sus": quality = .dom7
        case "sus2": quality = .sus2
        case "sus4", "sus", "7sus4": quality = .sus4
        case "dim", "°", "dim7", "°7", "o", "o7": quality = .dim
        default: return nil
        }
        return ((pc % 12 + 12) % 12, quality)
    }

    // MARK: - Specs

    static func value(_ lower: String, _ line: String, labels: [String]) -> String? {
        for l in labels where lower.hasPrefix(l + ":") {
            return String(line.dropFirst(l.count + 1)).trimmingCharacters(in: .whitespaces)
        }
        return nil
    }

    static func parseKey(_ line: String) -> MusicalKey? {
        let afterLabel = line.split(separator: ":", maxSplits: 1).last.map(String.init) ?? line
        let main = afterLabel.components(separatedBy: "|").first ?? afterLabel
        guard let m = firstMatch(#"\b([A-G])\s*([#b♯♭])?\s*(major|minor|maj|min|m\b|aeolian|dorian|phrygian|ionian|lydian|mixolydian)?"#,
                                 main, caseInsensitive: false) else { return nil }
        guard let base = letters[Character(m[1])] else { return nil }
        var pc = base
        if m[2] == "#" || m[2] == "♯" { pc += 1 }
        if m[2] == "b" || m[2] == "♭" { pc -= 1 }
        let lowerMain = main.lowercased()
        let mode = m[3].lowercased()
        let minor = ["minor", "min", "m", "aeolian", "dorian", "phrygian"].contains(mode)
            || (mode.isEmpty && (lowerMain.contains("minor") || lowerMain.contains("aeolian")))
        return MusicalKey(root: (pc % 12 + 12) % 12, minor: minor)
    }

    static func parseTempos(_ line: String) -> [TempoOption] {
        let ns = line as NSString
        let re = try! NSRegularExpression(pattern: #"(\d{2,3})\s*(?:bpm|BPM|Bpm)\s*(?:\(([^)]*)\))?"#)
        return re.matches(in: line, range: NSRange(location: 0, length: ns.length)).compactMap { m in
            guard let bpm = Int(ns.substring(with: m.range(at: 1))), (40...220).contains(bpm) else { return nil }
            let label = m.range(at: 2).location != NSNotFound ? ns.substring(with: m.range(at: 2)) : ""
            let genre = genreFrom(label.lowercased()) ?? genreFrom(line.lowercased()) ?? (bpm < 90 ? .lofi : .acoustic)
            return TempoOption(bpm: bpm, label: label, genre: genre)
        }
    }

    static func genreFrom(_ t: String) -> Genre? {
        if t.contains("lo-fi") || t.contains("lofi") || t.contains("lo fi") || t.contains("chill") { return .lofi }
        if t.contains("afro") { return .afrobeats }
        if t.contains("r&b") || t.contains("rnb") || t.contains("soul") || t.contains("neo") { return .rnb }
        if t.contains("acoustic") || t.contains("indie") || t.contains("folk") || t.contains("groove") { return .acoustic }
        if t.contains("ballad") || t.contains("pop") { return .ballad }
        return nil
    }

    static func keysSound(_ t: String, genre: Genre) -> String {
        let options: [(String, String)] = [("electric piano", "Electric keys"), ("rhodes", "Electric keys"), ("wurli", "Electric keys"),
                                           ("e-piano", "Electric keys"), ("guitar", "Soft pluck"), ("pluck", "Soft pluck"),
                                           ("grand piano", "Grand keys"), ("piano", "Felt piano"), ("synth", "Bright keys")]
        let hits = options.compactMap { o -> (String.Index, String)? in t.range(of: o.0).map { ($0.lowerBound, o.1) } }
        return hits.min { $0.0 < $1.0 }?.1 ?? genre.keysSound
    }

    /// "Kick on Beat 1 & the "and" of Beat 3; Snare/Rimshot on Beats 2 & 4; subtle tabla/shaker ghost notes on 16ths."
    static func parseGroove(_ feel: String) -> Groove? {
        let parts = feel.components(separatedBy: CharacterSet(charactersIn: ";.\n"))
        var kicks: [Double] = []
        var backs: [Double] = []
        var backbeat = Groove.Backbeat.snare
        var ghost = false
        var perc: String?
        for p in parts {
            let l = p.lowercased()
            if l.contains("kick") { kicks += beats(l) }
            if l.contains("snare") || l.contains("rim") || l.contains("clap") {
                backs += beats(l)
                if l.contains("rim") { backbeat = l.contains("snare") ? .rimInVerses : .rim }
            }
            if l.contains("ghost") || l.contains("16th") || l.contains("sixteenth") {
                ghost = true
                let instruments = ["tabla", "shaker", "hi-hat", "hat", "tambourine", "conga", "percussion"].filter(l.contains)
                if !instruments.isEmpty { perc = instruments.filter { $0 != "hat" || !instruments.contains("hi-hat") }.joined(separator: "/") }
            }
        }
        guard !kicks.isEmpty || !backs.isEmpty else { return nil }
        return Groove(kicks: kicks.isEmpty ? [1, 3] : unique(kicks), backbeats: backs.isEmpty ? [2, 4] : unique(backs),
                      backbeat: backbeat, ghost16: ghost, percussion: perc)
    }

    /// "beat 1 & the "and" of beat 3" → [1, 3.5]; "beats 2 & 4" → [2, 4].
    static func beats(_ l: String) -> [Double] {
        let ns = l as NSString
        let re = try! NSRegularExpression(pattern: #"(?:"?(and|&|e|a)"?\s+of\s+)?beats?\s+(\d(?:\s*(?:&|and|,|\+)\s*\d)*)"#)
        var out: [Double] = []
        for m in re.matches(in: l, range: NSRange(location: 0, length: ns.length)) {
            let sub = m.range(at: 1).location != NSNotFound ? ns.substring(with: m.range(at: 1)) : ""
            let offset = sub == "e" ? 0.25 : sub == "a" ? 0.75 : sub.isEmpty ? 0 : 0.5
            for d in ns.substring(with: m.range(at: 2)) where d.isNumber {
                if let n = Double(String(d)), (1...4).contains(n) { out.append(n + offset) }
            }
        }
        return out
    }

    // MARK: - Cues

    static func lyricCue(_ line: String, bar: Int) -> LyricCue {
        var text = line
        var hint: String?
        if let m = firstMatch(#""([^"]+)""#, line) {
            text = m[1]
            // The rest of the brackets after the quote is the singing tip.
            if let q = line.range(of: "\"" + m[1] + "\"") {
                var rest = String(line[q.upperBound...])
                if let close = rest.lastIndex(of: ")") { rest = String(rest[..<close]) }
                rest = rest.trimmingCharacters(in: .whitespaces.union(CharacterSet(charactersIn: "—–-,:;)")))
                if !rest.isEmpty { hint = rest }
            }
            if let lead = line.range(of: "(\"" + m[1]) ?? line.range(of: "\"" + m[1]) {
                let before = line[..<lead.lowerBound].trimmingCharacters(in: .whitespaces)
                if !before.isEmpty && !before.lowercased().hasPrefix("line") {
                    hint = [before, hint].compactMap { $0 }.joined(separator: ": ")
                }
            }
        }
        return LyricCue(bar: bar, text: text.trimmingCharacters(in: .whitespaces), hint: hint)
    }

    static func applyCue(_ text: String, to c: inout SectionCues, isLyric: Bool) {
        let l = text.lowercased()
        if let m = firstMatch(#"bring in (?:the )?bass (?:on|at|from|in) bar (\d+)"#, l), let n = Int(m[1]) { c.bassFromBar = n }
        if let m = firstMatch(#"bass (?:comes in|enters|joins) (?:on|at|from|in) bar (\d+)"#, l), let n = Int(m[1]) { c.bassFromBar = n }
        if let m = firstMatch(#"bring in (?:the )?(?:drums|beat|percussion) (?:on|at|from|in) bar (\d+)"#, l), let n = Int(m[1]) { c.drumsFromBar = n }
        if let m = firstMatch(#"(?:strip|pull) (?:back|out)[^.;]*?first (\d+) bars"#, l), let n = Int(m[1]) { c.sparseDrumBars = n }
        if let m = firstMatch(#"drop (?:the )?(?:full )?(?:beat|drums) back in (?:on|at) bar (\d+)"#, l), let n = Int(m[1]) {
            c.sparseDrumBars = max(c.sparseDrumBars, n - 1)
        }
        if let m = firstMatch(#"(?:drops? out|cuts? out|stops?)\s+(?:on|at)\s+beat (\d)(?: of bar \d+)?"#, l), let n = Double(m[1]) {
            c.dropOutBeat = n
        }
        if l.contains("sustain") && (l.contains("end") || l.contains("final") || l.contains("last")) { c.sustainEnd = true }
        if l.contains("let it ring") && l.contains("end") { c.sustainEnd = true }
        if l.contains("harmon") || l.contains("octave") || l.contains("lift") { c.lift = true }
    }

    // MARK: - Helpers

    static func targetBars(declared: [Int], written: Int) -> Int? {
        guard !declared.isEmpty else { return nil }
        if written == 0 { return declared.max() }
        // "4 or 8 bars" with 4 bars written: play the longer form, so both lyric lines fit.
        return declared.max()
    }

    static func firstMatch(_ pattern: String, _ s: String, caseInsensitive: Bool = true) -> [String]? {
        guard let re = try? NSRegularExpression(pattern: pattern, options: caseInsensitive ? [.caseInsensitive] : []) else { return nil }
        let ns = s as NSString
        guard let m = re.firstMatch(in: s, range: NSRange(location: 0, length: ns.length)) else { return nil }
        return (0..<m.numberOfRanges).map { m.range(at: $0).location == NSNotFound ? "" : ns.substring(with: m.range(at: $0)) }
    }

    static func unique<T: Hashable>(_ a: [T]) -> [T] {
        var seen = Set<T>()
        return a.filter { seen.insert($0).inserted }
    }
}
