import Foundation

/// Names a song when the singer leaves the name empty: from the vocal (or backing) file they pick, from the
/// vibe they typed, or from the key Booth heard. The Windows port is windows/src/Booth.Core/Model/SongNamer.cs:
/// keep the two in step (the tests check the same names).
enum SongNamer {
    /// Words that describe the recording rather than the song: dropped from either end of a file name.
    static let trailingNoise: Set<String> = [
        "vocal", "vocals", "vox", "voc", "acapella", "acappella", "accapella", "cappella", "dry", "wet", "raw",
        "take", "takes", "final", "finals", "master", "mastered", "mix", "mixed", "mixdown", "demo", "rough",
        "draft", "scratch", "bounce", "bounced", "export", "stem", "stems", "mono", "stereo", "copy", "edit",
        "edited", "recording", "rec", "audio", "track", "voice", "memo", "mic", "untitled", "instrumental",
        "inst", "karaoke", "backing", "beat", "version", "ver", "clean", "full", "song",
        "wav", "mp3", "m4a", "aif", "aiff", "flac", "ogg",
    ]
    static let leadingNoise: Set<String> = [
        "vocal", "vocals", "vox", "voc", "acapella", "acappella", "take", "rec", "recording", "audio", "track",
        "untitled", "demo", "instrumental", "karaoke", "backing", "copy", "of",
    ]
    /// What's left of a phone's "New Recording 12" or "Audio 3": not a song name.
    static let meaningless: Set<String> = [
        "new", "my", "the", "a", "an", "and", "of", "untitled", "audio", "sound", "file", "song", "test",
    ]
    static let smallWords: Set<String> = [
        "a", "an", "the", "and", "or", "of", "in", "on", "at", "to", "for", "by", "with", "e", "ke", "ki", "ka", "de", "la", "el", "le",
    ]
    /// Words that only ever describe a recording, so a title ends before them even mid-name.
    static let strongNoise: Set<String> = ["acapella", "acappella", "accapella", "vocals", "vox", "instrumental", "karaoke", "stems", "mixdown", "bounce"]

    static let vibePhrase = #"\b(?:for|about|on|under|after|before|like)\s+(?:a|an|the|my|our|your|late)?\s*([A-Za-z][A-Za-z' -]{2,40}?)(?=[.,;!?\n]|$| with | and | but )"#

    private static func matches(_ s: String, _ pattern: String) -> Bool {
        s.range(of: pattern, options: [.regularExpression, .caseInsensitive]) != nil
    }
    private static func isNumberLike(_ w: String) -> Bool { matches(w, #"^(v|ver|take|tk|t|mix|demo|rev)?\d+[a-z]?$"#) }
    private static func isPlainNumber(_ w: String) -> Bool { matches(w, #"^\d+(st|nd|rd|th)?$"#) }

    /// A song name from an audio file: "dil_e_nadaan-vocal_take3_FINAL.m4a" → "Dil e Nadaan".
    /// nil when nothing song-like is left (a phone's "New Recording 12", "Audio 3", "vocal.wav").
    static func fromFile(_ path: String) -> String? {
        let last = path.replacingOccurrences(of: "\\", with: "/").split(separator: "/").last.map(String.init) ?? path
        var stem = (last as NSString).deletingPathExtension
        guard !stem.trimmingCharacters(in: .whitespaces).isEmpty else { return nil }
        // midnightRain → midnight Rain
        stem = stem.replacingOccurrences(of: #"(?<=[a-z])(?=[A-Z])"#, with: " ", options: .regularExpression)
        let spaced = String(stem.map { $0.isLetter || $0.isNumber || $0 == "'" ? $0 : " " })
        var words = spaced.split(separator: " ").map(String.init)

        func noise(_ w: String, _ list: Set<String>) -> Bool { list.contains(w.lowercased()) || isNumberLike(w) || isPlainNumber(w) }
        while let w = words.last, noise(w, trailingNoise) { words.removeLast() }
        while let w = words.first, noise(w, leadingNoise) { words.removeFirst() }
        // "(Acapella)" or "- vocals" in the middle often ends the real title: cut from there on.
        if words.count > 1, let cut = words.indices.dropFirst().first(where: { strongNoise.contains(words[$0].lowercased()) }) {
            words = Array(words[..<cut])
        }
        while let w = words.last, noise(w, trailingNoise) { words.removeLast() }

        if words.isEmpty || words.allSatisfy({ meaningless.contains($0.lowercased()) || isPlainNumber($0) }) { return nil }
        guard words.contains(where: { $0.contains(where: \.isLetter) }) else { return nil }
        return tidy(titleCase(Array(words.prefix(7))))
    }

    /// A name from the vibe ("Mellow lo-fi for a rainy night" → "Rainy Night"), else genre and key ("Lo-fi in A minor").
    static func fromVibe(_ vibe: String, genre: Genre, key: MusicalKey?) -> String {
        if let phrase = vibePhraseWords(vibe) { return phrase }
        if let k = key { return "\(genre.rawValue) in \(k.longName)" }
        return "\(genre.rawValue) sketch"
    }

    private static func vibePhraseWords(_ vibe: String) -> String? {
        guard let re = try? NSRegularExpression(pattern: vibePhrase, options: [.caseInsensitive]),
              let m = re.firstMatch(in: vibe, range: NSRange(vibe.startIndex..., in: vibe)),
              let r = Range(m.range(at: 1), in: vibe) else { return nil }
        var words = Array(vibe[r].split(separator: " ").map(String.init).prefix(4))
        while let w = words.last, smallWords.contains(w.lowercased()) { words.removeLast() }
        guard !words.isEmpty, !words.allSatisfy({ meaningless.contains($0.lowercased()) || smallWords.contains($0.lowercased()) }) else { return nil }
        return tidy(titleCase(words))
    }

    /// The name a song gets before Booth knows more. Replaced by a better one (the vocal file's name, the key it
    /// heard) as long as the singer hasn't named it themselves. mode is the Start screen's:
    /// "band", "raw", "file", "overSong", "sheet" or "jam".
    static func provisional(mode: String, vibe: String, genre: Genre, key: MusicalKey?) -> String {
        switch mode {
        case "file": return "New vocal"
        case "overSong": return "New cover"
        case "raw": return vibePhraseWords(vibe) ?? "Voice sketch"
        default: return fromVibe(vibe, genre: genre, key: key)
        }
    }

    /// The name for a song sung over a backing track: "Midnight Rain (my version)".
    static func fromBacking(_ path: String) -> String? { fromFile(path).map { "\($0) (my version)" } }

    /// Adds " 2", " 3"... so two songs in the list never share a name.
    static func unique(_ name: String, among taken: [String]) -> String {
        let set = Set(taken.map { $0.lowercased() })
        guard set.contains(name.lowercased()) else { return name }
        var n = 2
        while set.contains("\(name) \(n)".lowercased()) { n += 1 }
        return "\(name) \(n)"
    }

    /// Cleans a name the singer typed: trimmed, single spaces, at most 80 characters. nil when empty.
    static func clean(_ typed: String?) -> String? {
        guard let typed else { return nil }
        let s = typed.split(whereSeparator: { $0.isWhitespace }).joined(separator: " ")
        guard !s.isEmpty else { return nil }
        return s.count > 80 ? String(s.prefix(80)).trimmingCharacters(in: .whitespaces) : s
    }

    private static func titleCase(_ words: [String]) -> String {
        words.enumerated().map { i, w in
            let mixed = w.dropFirst().contains(where: \.isUppercase) && w.contains(where: \.isLowercase)
            let acronym = (2...3).contains(w.count) && w.allSatisfy(\.isUppercase) && !smallWords.contains(w.lowercased())
            if mixed || acronym { return w }                       // "iPhone", "McCartney", "DJ", "LA": as written
            if i > 0 && smallWords.contains(w.lowercased()) { return w.lowercased() }
            return w.prefix(1).uppercased() + w.dropFirst().lowercased()
        }.joined(separator: " ")
    }

    private static func tidy(_ s: String) -> String {
        s.count > 48 ? String(s.prefix(48)).trimmingCharacters(in: .whitespaces) : s
    }
}
