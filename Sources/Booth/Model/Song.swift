import Foundation

enum LaneRole: String, Codable, CaseIterable {
    case vocal, keys, bass, drums, pad, click, backing

    var title: String {
        switch self {
        case .vocal: return "Your vocal"
        case .keys: return "Keys"
        case .bass: return "Bass"
        case .drums: return "Drums"
        case .pad: return "Strings pad"
        case .click: return "Click"
        case .backing: return "Backing track"
        }
    }
    var trackName: String {
        switch self {
        case .vocal: return "Vocal"
        case .keys: return "Keys"
        case .bass: return "Bass"
        case .drums: return "Drums"
        case .pad: return "Pad"
        case .click: return "Click"
        case .backing: return "Backing"
        }
    }
}

struct Lane: Codable, Identifiable, Equatable {
    var role: LaneRole
    var trackId: String
    var regionId: String?
    var sound: String
    var pluginId: String?
    var levelDb: Double = 0
    var muted = false
    var id: String { role.rawValue }
}

/// The singer-facing sound of the vocal chain. Each macro is 0...1 and maps onto ACE plugin parameters.
struct VocalSound: Codable, Equatable {
    var name: String
    var tone: Double        // Dark ... Bright  (ACE EQ)
    var smooth: Double      // Dynamic ... Even (ACE Compressor)
    var echo: Double        // Off ... Dreamy  (ACE Delay)
    var space: Double       // Dry ... Cathedral (ACE Reverb)

    static let presets: [VocalSound] = [
        VocalSound(name: "Clean", tone: 0.5, smooth: 0.4, echo: 0, space: 0.12),
        VocalSound(name: "Warm", tone: 0.32, smooth: 0.6, echo: 0, space: 0.25),
        VocalSound(name: "Radio", tone: 0.9, smooth: 0.85, echo: 0.08, space: 0.08),
        VocalSound(name: "Big Room", tone: 0.55, smooth: 0.55, echo: 0.25, space: 0.8),
        VocalSound(name: "Pop shine", tone: 0.78, smooth: 0.72, echo: 0.15, space: 0.35),
        VocalSound(name: "Lo-fi intimate", tone: 0.4, smooth: 0.6, echo: 0, space: 0.28),
    ]
    static func preset(_ name: String) -> VocalSound { presets.first { $0.name == name } ?? presets[0] }
}

struct Take: Codable, Identifiable, Equatable {
    var number: Int
    var regionId: String?
    var inKey: Int?          // % of sung frames that landed on a note of the key
    var note: String
    var id: Int { number }
}

struct SongVersion: Codable, Identifiable, Equatable {
    var number: Int
    var label: String
    var arrangement: Arrangement
    var vocal: VocalSound
    var levels: [String: Double]
    var mutes: [String: Bool]
    var preview: String?     // path of the rendered preview WAV
    var id: Int { number }
}

struct Song: Codable, Identifiable, Equatable {
    var id = UUID()
    var title: String
    /// True while Booth chose the name (the singer left it empty). Booth may then improve it, e.g. from the
    /// vocal file's name; renaming the song makes it the singer's and Booth leaves it alone. Optional so
    /// older booth.json files still load.
    var autoNamed: Bool?
    var vibe: String
    var lyrics: String = ""
    var created = Date()
    var folder: String              // absolute path of the song folder (= Ardour session folder)
    var sessionName: String
    var arrangement: Arrangement
    var vocal: VocalSound
    var lanes: [Lane] = []
    var takes: [Take] = []
    var versions: [SongVersion] = []
    var currentVersion = 0
    var bandBuilt = false
    var mastered = false
    var guide: GuideState?
    var masterStyle: String?
    /// The song sheet the band was built from (pasted from Gemini, ChatGPT, Claude...).
    var sheet: String?

    var folderURL: URL { URL(fileURLWithPath: folder) }
    var sessionFile: URL { folderURL.appendingPathComponent("\(sessionName).ardour") }
    var subtitle: String {
        let v = versions.isEmpty ? "sketch" : "v\(currentVersion)"
        return "\(arrangement.bpm) BPM · \(arrangement.key.name) · \(v)"
    }
    func lane(_ role: LaneRole) -> Lane? { lanes.first { $0.role == role } }
}

/// Songs live in ~/Music/Booth/<Song>/ : the Ardour session plus booth.json.
enum Library {
    static var root: URL {
        if let p = UserDefaults.standard.string(forKey: "libraryRoot"), !p.isEmpty {
            return URL(fileURLWithPath: (p as NSString).expandingTildeInPath)
        }
        return FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Music/Booth")
    }

    static func load() -> [Song] {
        let fm = FileManager.default
        guard let dirs = try? fm.contentsOfDirectory(at: root, includingPropertiesForKeys: nil) else { return [] }
        return dirs.compactMap { dir in
            guard let data = try? Data(contentsOf: dir.appendingPathComponent("booth.json")) else { return nil }
            return try? decoder.decode(Song.self, from: data)
        }.sorted { $0.created > $1.created }
    }

    static func save(_ song: Song) {
        guard let data = try? encoder.encode(song) else { return }
        try? data.write(to: song.folderURL.appendingPathComponent("booth.json"), options: .atomic)
    }

    /// File-system safe session name made from the title.
    static func slug(_ title: String) -> String {
        let allowed = CharacterSet.alphanumerics.union(CharacterSet(charactersIn: " -"))
        let cleaned = String(title.unicodeScalars.filter { allowed.contains($0) })
            .trimmingCharacters(in: .whitespaces)
        let base = cleaned.isEmpty ? "Untitled song" : cleaned
        var name = base
        var n = 2
        while FileManager.default.fileExists(atPath: root.appendingPathComponent(name).path) {
            name = "\(base) \(n)"; n += 1
        }
        return name
    }

    static let encoder: JSONEncoder = {
        let e = JSONEncoder(); e.outputFormatting = [.prettyPrinted, .sortedKeys]; e.dateEncodingStrategy = .iso8601; return e
    }()
    static let decoder: JSONDecoder = {
        let d = JSONDecoder(); d.dateDecodingStrategy = .iso8601; return d
    }()
}
