import SwiftUI

struct RecordView: View {
    @EnvironmentObject var studio: Studio
    @StateObject var pitch = PitchMonitor()
    @State private var lyrics = ""

    var body: some View {
        VStack(spacing: 0) {
            SongHeader(trailing: AnyView(
                HStack(spacing: 12) {
                    Text("Headphones on · \(InputDevice.name)").font(BoothFont.body(13)).foregroundStyle(BoothColor.haze)
                    if studio.song?.sheet != nil {
                        Button("Sound check") { studio.screen = .soundcheck }.buttonStyle(Pill(height: 36)).disabled(studio.rolling)
                    }
                }
            ))
            HStack(spacing: 0) {
                center.padding(32)
                Divider().overlay(BoothColor.line)
                side.frame(width: 340).padding(24).background(BoothColor.panel)
            }
            PlayerBar()
        }
        .background(BoothColor.black)
        .confirmSheet()
        .onAppear {
            lyrics = studio.song?.lyrics ?? ""
            if let k = studio.song?.arrangement.key { pitch.key = k }
            pitch.start()
        }
        .onDisappear { pitch.stop() }
        .onChange(of: studio.recording) { _, rec in
            if rec { pitch.pitches = [] } else { studio.lastTakeScore = pitch.score }
        }
    }

    private var center: some View {
        VStack(alignment: .leading, spacing: 22) {
            HStack(spacing: 10) {
                Circle().fill(studio.recording ? BoothColor.coral : BoothColor.line2).frame(width: 12, height: 12)
                Eyebrow(text: studio.recording ? "Recording take \((studio.song?.takes.count ?? 0) + 1)" :
                            (studio.rolling ? "Playing" : "Ready when you are"),
                        color: studio.recording ? BoothColor.coral : BoothColor.haze)
                Spacer()
                Text("Pitch assist: gentle").font(BoothFont.body(12)).foregroundStyle(BoothColor.lilac)
                    .padding(.horizontal, 10).frame(height: 26).background(Capsule().fill(BoothColor.lilacDeep))
            }
            HStack(alignment: .firstTextBaseline, spacing: 14) {
                Text("Bar \(studio.currentBar) of \(studio.song?.arrangement.totalBars ?? 40)").font(BoothFont.display(44))
                Text(timeString(studio.positionSeconds)).font(BoothFont.mono(20)).foregroundStyle(BoothColor.haze)
                if let sec = studio.currentSection {
                    Text(sec.name).font(BoothFont.body(14, .medium)).foregroundStyle(BoothColor.lilac)
                }
            }
            sectionStrip
            if let cue = cueNow {
                CueCard(cue: cue)
            }
            Card {
                VStack(alignment: .leading, spacing: 10) {
                    HStack {
                        Text("Your pitch").font(BoothFont.body(13, .medium))
                        Spacer()
                        Text(pitch.denied ? "Mic access is off for Booth (System Settings › Privacy › Microphone)" :
                                "Coral = your voice · lilac lines = notes of \(studio.song?.arrangement.key.longName ?? "")")
                            .font(BoothFont.body(12)).foregroundStyle(BoothColor.haze)
                    }
                    PitchLane(pitches: pitch.pitches, key: studio.song?.arrangement.key ?? MusicalKey(root: 9, minor: true))
                        .frame(height: 170)
                }
            }
            HStack(spacing: 14) {
                Button {
                    if studio.rolling { Task { await studio.stop() } } else { studio.startTake() }
                } label: {
                    ZStack {
                        Circle().fill(BoothColor.coral).frame(width: 76, height: 76)
                        if studio.rolling {
                            RoundedRectangle(cornerRadius: 6).fill(BoothColor.black).frame(width: 26, height: 26)
                        } else {
                            Circle().fill(BoothColor.black).frame(width: 26, height: 26)
                        }
                    }
                }
                .buttonStyle(.plain)
                .accessibilityLabel(studio.rolling ? "Stop" : "Record a take")
                VStack(alignment: .leading, spacing: 4) {
                    Text(studio.rolling ? "Sing through to the end" : "Press to record from the top")
                        .font(BoothFont.body(16, .semibold))
                    Text("The intro gives you four bars of click and chords. Each take is kept; mistakes are fine.")
                        .font(BoothFont.body(13)).foregroundStyle(BoothColor.haze)
                }
                Spacer()
                Button { studio.play(fromStart: true) } label: { Label("Listen back", systemImage: "play.fill") }
                    .buttonStyle(Pill(height: 44))
                    .disabled(studio.rolling)
                Button { studio.buildBand() } label: {
                    Label(studio.song?.bandReady == true ? "Mix it in the studio" : "Build my band",
                          systemImage: studio.song?.bandReady == true ? "slider.horizontal.3" : "sparkles")
                }
                    .help(studio.song?.bandReady == true ? "Your band is already built. This opens the studio; nothing is rebuilt and no AI is used."
                                                         : "Booth writes drums, bass and keys around your take. No AI tokens.")
                    .buttonStyle(PrimaryButton(color: BoothColor.lilac))
                    .disabled(studio.busy != nil || studio.rolling)
            }
            Spacer(minLength: 0)
        }
    }

    /// What to sing now (and what's next), from the song sheet's lyric cues.
    private var cueNow: SingCue? {
        guard let a = studio.song?.arrangement, a.sections.contains(where: { !($0.cues?.lines.isEmpty ?? true) }) else { return nil }
        let bar = studio.currentBar
        var all: [(bar: Int, section: String, line: LyricCue)] = []
        for s in a.sections { for l in s.cues?.lines ?? [] { all.append((s.startBar + l.bar - 1, s.name, l)) } }
        let now = all.last { $0.bar <= bar }
        let next = all.first { $0.bar > bar }
        if let now, let sec = a.sections.first(where: { now.bar >= $0.startBar && now.bar < $0.endBar }), bar < sec.endBar {
            return SingCue(title: "Sing now · \(now.section)", line: now.line, next: next.map { ($0.line.text, $0.bar - bar) })
        }
        if let next {
            return SingCue(title: "Coming up · \(next.section)", line: next.line, next: nil, inBars: next.bar - bar)
        }
        return nil
    }

    private var sectionStrip: some View {
        let a = studio.song?.arrangement
        let total = Double(a?.totalBars ?? 40)
        return GeometryReader { geo in
            ZStack(alignment: .leading) {
                HStack(spacing: 3) {
                    ForEach(a?.sections ?? []) { s in
                        Text(s.name).font(BoothFont.body(11, .medium)).foregroundStyle(BoothColor.mist)
                            .frame(width: max(0, geo.size.width * Double(s.bars) / total - 3), height: 26)
                            .background(RoundedRectangle(cornerRadius: 6).fill(s.kind == .chorus ? BoothColor.lilacDeep : BoothColor.raised))
                    }
                }
                Rectangle().fill(studio.recording ? BoothColor.coral : BoothColor.paper).frame(width: 2, height: 34)
                    .offset(x: geo.size.width * min(1, studio.positionSeconds / max(studio.songSeconds, 1)))
            }
        }
        .frame(height: 34)
    }

    private var side: some View {
        VStack(alignment: .leading, spacing: 16) {
            Eyebrow(text: "Lyrics")
            TextEditor(text: $lyrics)
                .font(BoothFont.body(16)).lineSpacing(6)
                .scrollContentBackground(.hidden)
                .padding(10)
                .background(RoundedRectangle(cornerRadius: 12).fill(BoothColor.stage))
                .frame(minHeight: 200)
                .onChange(of: lyrics) { _, v in studio.song?.lyrics = v }
            Eyebrow(text: "Takes")
            VStack(spacing: 8) {
                if (studio.song?.takes ?? []).isEmpty && !studio.recording {
                    Text("No takes yet.").font(BoothFont.body(13)).foregroundStyle(BoothColor.haze)
                        .frame(maxWidth: .infinity, alignment: .leading)
                }
                ForEach(studio.song?.takes ?? []) { t in
                    TakeRow(label: "T\(t.number)", note: t == studio.song?.takes.last ? "Latest · plays on top" : "Kept underneath",
                            score: t.inKey, live: false)
                }
                if studio.recording {
                    TakeRow(label: "T\((studio.song?.takes.count ?? 0) + 1)", note: "Recording…", score: pitch.score, live: true)
                }
            }
            Text("Ardour keeps every take stacked on the vocal track, newest on top. Open in Ardour to comp lines by hand.")
                .font(BoothFont.body(12)).foregroundStyle(BoothColor.haze)
            Spacer(minLength: 0)
        }
    }
}

struct TakeRow: View {
    var label: String
    var note: String
    var score: Int?
    var live: Bool
    var body: some View {
        HStack(spacing: 12) {
            Text(label).font(BoothFont.mono(13)).frame(width: 34, height: 34)
                .background(RoundedRectangle(cornerRadius: 8).fill(live ? BoothColor.coral : BoothColor.raised))
                .foregroundStyle(live ? BoothColor.black : BoothColor.paper)
            Text(note).font(BoothFont.body(13))
            Spacer()
            if let score {
                Text("\(score)% in key").font(BoothFont.mono(12)).foregroundStyle(score >= 80 ? BoothColor.mint : BoothColor.haze)
            }
        }
        .padding(8)
        .background(RoundedRectangle(cornerRadius: 12).fill(BoothColor.stage))
    }
}

/// Live pitch lane: coral bars are the sung pitch, lilac lines the notes of the key.
struct PitchLane: View {
    var pitches: [Double?]
    var key: MusicalKey
    var capacity = PitchMonitor.capacity
    var body: some View {
        Canvas { ctx, size in
            let lo = 45.0, hi = 81.0
            let scale = key.minor ? [0, 2, 3, 5, 7, 8, 10] : [0, 2, 4, 5, 7, 9, 11]
            for n in Int(lo)...Int(hi) where scale.contains(((n - key.root) % 12 + 12) % 12) {
                let y = size.height * (1 - (Double(n) - lo) / (hi - lo))
                var p = Path(); p.move(to: CGPoint(x: 0, y: y)); p.addLine(to: CGPoint(x: size.width, y: y))
                ctx.stroke(p, with: .color(BoothColor.lilac.opacity(((n - key.root) % 12 + 12) % 12 == 0 ? 0.35 : 0.12)), lineWidth: 1)
            }
            let w = size.width / Double(capacity)
            for (i, pitch) in pitches.enumerated() {
                guard let m = pitch, m > lo, m < hi else { continue }
                let y = size.height * (1 - (m - lo) / (hi - lo))
                let x = Double(capacity - pitches.count + i) * w
                ctx.fill(Path(roundedRect: CGRect(x: x, y: y - 3, width: max(2, w - 1.5), height: 6), cornerRadius: 3),
                         with: .color(BoothColor.coral))
            }
        }
    }
}

enum InputDevice {
    static var name: String {
        AVCaptureDeviceName.defaultInput ?? "Mac mic"
    }
}

import AVFoundation
enum AVCaptureDeviceName {
    static var defaultInput: String? { AVCaptureDevice.default(for: .audio)?.localizedName }
}


struct SingCue {
    var title: String
    var line: LyricCue
    var next: (text: String, inBars: Int)?
    var inBars: Int?
}

/// The lyric line to sing now, with the sheet's tip, and what's next.
struct CueCard: View {
    var cue: SingCue
    var body: some View {
        Card(fill: BoothColor.lilacDeep) {
            VStack(alignment: .leading, spacing: 6) {
                HStack {
                    Eyebrow(text: cue.title, color: BoothColor.lilac)
                    Spacer()
                    if let n = cue.inBars { Text("in \(n) bar\(n == 1 ? "" : "s")").font(BoothFont.mono(12)).foregroundStyle(BoothColor.lilac) }
                }
                Text(cue.line.text).font(BoothFont.display(24, .semibold))
                if let h = cue.line.hint { Text(h).font(BoothFont.body(13)).foregroundStyle(BoothColor.mist) }
                if let next = cue.next {
                    Text("Next in \(next.inBars) bar\(next.inBars == 1 ? "" : "s"): \(next.text)").font(BoothFont.body(12)).foregroundStyle(BoothColor.haze)
                }
            }
            .frame(maxWidth: .infinity, alignment: .leading)
        }
    }
}
