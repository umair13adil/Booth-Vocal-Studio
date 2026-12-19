import AppKit
import Foundation

/// Developer hooks, active only when BOOTH_DEV_HOOKS=1. They let scripts/screenshots.swift drive the app
/// (switch screens, open sheets, start a song) and save PNGs of Booth's own windows for the README.
/// Nothing here runs in normal use.
@MainActor
enum DevHooks {
    static let name = Notification.Name("app.booth.dev")

    private static var installed = false

    static func install(studio: Studio) {
        guard ProcessInfo.processInfo.environment["BOOTH_DEV_HOOKS"] == "1", !installed else { return }
        installed = true
        DistributedNotificationCenter.default().addObserver(forName: name, object: nil, queue: .main) { note in
            let command = (note.object as? String) ?? ""
            MainActor.assumeIsolated { handle(command, studio: studio) }
        }
    }

    private static func handle(_ command: String, studio: Studio) {
        let parts = command.split(separator: " ", maxSplits: 1).map(String.init)
        guard let verb = parts.first else { return }
        let arg = parts.count > 1 ? parts[1] : ""
        switch verb {
        case "screen":
            studio.sheet = nil
            studio.screen = arg == "record" ? .record : arg == "studio" ? .studio : arg == "guide" ? .guide : arg == "jam" ? .jam : .start
        case "sheet":
            if arg == "vocal" { studio.sheet = .vocal } else if let r = LaneRole(rawValue: arg) { studio.sheet = .sound(r) } else { studio.sheet = nil }
        case "open":
            if let s = studio.songs.first(where: { $0.title == arg }) { studio.open(s) }
        case "ask":
            studio.lastSummary = arg
        case "snapshot":
            snapshot(to: URL(fileURLWithPath: arg))
        case "start":   // start <title>|<vibe>
            let f = arg.split(separator: "|", maxSplits: 1).map(String.init)
            studio.startSong(title: f[0], vibe: f.count > 1 ? f[1] : "", genre: .lofi,
                             key: MusicalKey(root: 9, minor: true), bpm: Genre.lofi.defaultBPM)
        case "take": studio.startTake()
        case "stop": Task { await studio.stop() }
        case "play": studio.play(fromStart: true)
        case "build": studio.buildBand()
        case "onetap": if let t = OneTap(rawValue: arg) { studio.oneTap(t) }
        case "kit": if let k = DrumKit.allCases.first(where: { "\($0)" == arg }) { Task { try? await studio.setKit(k) } }
        case "master": studio.master()
        case "guide":   // guide <raw|file|overSong> <title>
            let f = arg.split(separator: " ", maxSplits: 1).map(String.init)
            studio.startGuided(title: f.count > 1 ? f[1] : "Guided", vibe: "", genre: .lofi, source: GuideSource(rawValue: f[0]) ?? .raw)
        case "gimport": studio.guideImport(URL(fileURLWithPath: arg), backing: false)
        case "gbacking": studio.guideImport(URL(fileURLWithPath: arg), backing: true)
        case "gdone": studio.guideFinishCapture()
        case "gpreview": studio.guidePreview(arg)
        case "gaccept": studio.guideAccept(arg.isEmpty ? (studio.guideOptions(studio.guide?.step ?? .cleanup).first(where: \.pick)?.id ?? "") : arg)
        case "gskip": studio.guideSkip()
        case "mode": UserDefaults.standard.set(arg, forKey: "startMode")
        case "jamkeep":   // jamkeep <bpm> <bars> <vocal path>|<title>: an offline jam from a vocal file, kept as a song
            let f = arg.split(separator: "|", maxSplits: 1).map(String.init)
            let head = f[0].split(separator: " ", maxSplits: 2).map(String.init)
            guard head.count == 3, let bpm = Int(head[0]), let n = Int(head[1]) else { return }
            var setup = JamSetup(); setup.bpm = bpm
            do {
                let take = try JamSimulator.take(vocal: URL(fileURLWithPath: head[2]), setup: setup)
                let len = min(n, take.bars.count)
                studio.keepJam(take, start: JamReview.bestWindow(take.bars, length: len), length: len, title: f.count > 1 ? f[1] : "Jam")
            } catch { studio.error = error.localizedDescription }
        case "undo": studio.undo()
        case "state":   // state <json path>: what the app is doing, for scripts
            let info: [String: Any] = [
                "screen": "\(studio.screen)", "busy": studio.busy ?? "", "error": studio.error ?? "",
                "steps": studio.steps.map { "\($0.tool) \($0.detail)" },
                "summary": studio.lastSummary ?? "",
                "versions": studio.song?.versions.map(\.label) ?? [],
                "takes": studio.song?.takes.count ?? 0,
                "lanes": studio.song?.lanes.map { "\($0.role.rawValue):\($0.trackId):\($0.sound):\($0.muted ? "muted" : "on")" } ?? [],
                "guide": studio.guide.map { g in [
                    "step": g.step.rawValue, "finished": g.finished, "finding": g.finding ?? "",
                    "marks": g.marks.mapValues(\.rawValue), "applied": g.applied, "regionStart": g.regionStart ?? -1,
                    "options": studio.guideOptions(g.step).map { "\($0.id) | \($0.title) | \($0.detail)\($0.pick ? " *" : "")" },
                ] as [String: Any] } ?? [:],
                "previewing": studio.previewing ?? "",
                "arrangement": studio.song.map { a in "\(a.arrangement.exactBPM) \(a.arrangement.key.longName) bars=\(a.arrangement.totalBars) sections=\(a.arrangement.sections.map { "\($0.name)@\($0.startBar)x\($0.bars)" })" } ?? "",
            ]
            if let d = try? JSONSerialization.data(withJSONObject: info, options: .prettyPrinted) {
                try? d.write(to: URL(fileURLWithPath: arg))
            }
        default:
            break
        }
    }

    /// Writes the frontmost Booth window (or its open sheet) to a PNG at 2x.
    static func snapshot(to url: URL) {
        let windows = NSApp.windows.filter { $0.isVisible && $0.contentView != nil }
        guard let main = windows.first(where: { $0.sheetParent == nil && $0.title == "Booth" }) ?? windows.first else { return }
        let target = main.attachedSheet ?? main
        guard let view = target.contentView?.superview ?? target.contentView else { return }
        let bounds = view.bounds
        guard let rep = view.bitmapImageRepForCachingDisplay(in: bounds) else { return }
        view.cacheDisplay(in: bounds, to: rep)
        guard let data = rep.representation(using: .png, properties: [:]) else { return }
        try? FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        try? data.write(to: url)
    }
}

/// `Booth --render-brand <dir>` writes the logo and icon PNGs used by the README and the app bundle, then quits.
@MainActor
enum BrandRenderer {
    static func runIfAsked() {
        let args = CommandLine.arguments
        guard let i = args.firstIndex(of: "--render-brand"), i + 1 < args.count else { return }
        let dir = URL(fileURLWithPath: args[i + 1])
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        for size in [16, 32, 64, 128, 256, 512, 1024] {
            write(IconArt(size: CGFloat(size)), to: dir.appendingPathComponent("icon_\(size).png"))
        }
        write(Wordmark().padding(40).background(BoothColor.black), to: dir.appendingPathComponent("logo.png"), scale: 2)
        exit(0)
    }

    private static func write<V: View>(_ view: V, to url: URL, scale: CGFloat = 1) {
        let r = ImageRenderer(content: view)
        r.scale = scale
        guard let img = r.nsImage, let tiff = img.tiffRepresentation, let rep = NSBitmapImageRep(data: tiff),
              let png = rep.representation(using: .png, properties: [:]) else { return }
        try? png.write(to: url)
    }
}

import SwiftUI

/// App icon: the Booth mark on a squircle, macOS style.
struct IconArt: View {
    var size: CGFloat
    var body: some View {
        ZStack {
            RoundedRectangle(cornerRadius: size * 0.225, style: .continuous)
                .fill(LinearGradient(colors: [Color(hex: 0x2A2436), BoothColor.black], startPoint: .top, endPoint: .bottom))
                .padding(size * 0.08)
            BoothMark(size: size * 0.6)
        }
        .frame(width: size, height: size)
    }
}

struct Wordmark: View {
    var body: some View {
        HStack(spacing: 18) {
            IconArt(size: 120)
            VStack(alignment: .leading, spacing: 4) {
                Text("Booth").font(BoothFont.display(64)).foregroundStyle(BoothColor.paper)
                Text("Sing it. Booth builds the band.").font(BoothFont.body(20)).foregroundStyle(BoothColor.haze)
            }
        }
    }
}
