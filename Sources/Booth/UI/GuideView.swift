import SwiftUI
import UniformTypeIdentifiers

/// The vocal-first session: one role at a time offers options, each with a preview, until the track is finished.
struct GuideView: View {
    @EnvironmentObject var studio: Studio
    @StateObject var pitch = PitchMonitor()
    @State private var chosen: String?

    private var g: GuideState? { studio.guide }

    var body: some View {
        VStack(spacing: 0) {
            SongHeader(trailing: AnyView(
                Button { studio.openInArdour() } label: { Label("Open in Ardour", systemImage: "arrow.up.forward.square") }
                    .buttonStyle(Pill(height: 36))
            ))
            HStack(spacing: 0) {
                ScrollView { main.padding(32) }
                Divider().overlay(BoothColor.line)
                checklist.frame(width: 320).padding(24).background(BoothColor.panel)
            }
        }
        .background(BoothColor.black)
        .onAppear { pitch.start() }
        .onDisappear { pitch.stop(); studio.stopPreview() }
        .onChange(of: g?.step) { _, _ in chosen = nil }
    }

    // MARK: Main column

    @ViewBuilder private var main: some View {
        if let g {
            VStack(alignment: .leading, spacing: 22) {
                HStack(spacing: 10) {
                    RoleBadge(role: g.step.role)
                    Text("Step \(GuideStep.allCases.firstIndex(of: g.step)! + 1) of \(GuideStep.allCases.count)")
                        .font(BoothFont.mono(12)).foregroundStyle(BoothColor.haze)
                }
                Text(g.step.title).font(BoothFont.display(38))
                if let e = studio.error {
                    Text(e).font(BoothFont.body(13)).foregroundStyle(BoothColor.coral)
                        .onTapGesture { studio.error = nil }
                }
                if g.step == .capture {
                    capture(g)
                } else {
                    if let f = g.finding, g.step == .cleanup || g.step == .tempo || g.step == .chords {
                        Bubble2(text: f)
                    }
                    Text(intro(g.step)).font(BoothFont.body(15)).foregroundStyle(BoothColor.haze)
                        .fixedSize(horizontal: false, vertical: true)
                    options(g)
                    actions(g)
                }
            }
            .frame(maxWidth: 820, alignment: .leading)
        }
    }

    private func intro(_ s: GuideStep) -> String {
        switch s {
        case .capture: return ""
        case .cleanup: return "Before anything else I tidy the raw take. Preview each option, then keep the one that sounds right."
        case .sound: return "Pick how your voice should sound. Every preview is your own take with that sound on it."
        case .tempo: return "I listened for where your phrases land. Each option sets the song's tempo and slides your take onto the beat. Preview it with a click."
        case .chords: return "Chords chosen bar by bar from the notes you sang. Preview them on piano under your voice."
        case .band: return "Now the producer builds the band around your voice and your chords."
        case .mix: return "How loud should your voice sit against the band?"
        case .master: return "Last step. I master the song and export a WAV and an M4A."
        }
    }

    private func capture(_ g: GuideState) -> some View {
        VStack(alignment: .leading, spacing: 18) {
            Text(captureIntro(g.source)).font(BoothFont.body(15)).foregroundStyle(BoothColor.haze)
                .fixedSize(horizontal: false, vertical: true)
            if g.source == .overSong {
                HStack(spacing: 12) {
                    Button { pick(backing: true) } label: {
                        Label(g.backingFile == nil ? "Choose the backing track" : "Backing: \(URL(fileURLWithPath: g.backingFile!).lastPathComponent)",
                              systemImage: "music.note.list")
                    }
                    .buttonStyle(Pill(fill: g.backingFile == nil ? BoothColor.lilacDeep : BoothColor.stage, height: 44))
                    .disabled(studio.busy != nil)
                }
            }
            if g.source == .file {
                Button { pick(backing: false) } label: {
                    Label((studio.song?.takes ?? []).isEmpty ? "Choose your vocal file" : "Use a different file", systemImage: "waveform")
                }
                .buttonStyle(PrimaryButton(color: BoothColor.coral))
                .disabled(studio.busy != nil)
                if let t = studio.song?.takes.last { TakeRow(label: "V", note: t.note, score: nil, live: false) }
            } else {
                Card {
                    VStack(alignment: .leading, spacing: 10) {
                        HStack {
                            Text("Your pitch").font(BoothFont.body(13, .medium))
                            Spacer()
                            Text(studio.recording ? "Recording · \(timeString(studio.positionSeconds))" : "No click, no chords. Just you.")
                                .font(BoothFont.body(12)).foregroundStyle(studio.recording ? BoothColor.coral : BoothColor.haze)
                        }
                        PitchLane(pitches: pitch.pitches, key: studio.song?.arrangement.key ?? MusicalKey(root: 9, minor: true))
                            .frame(height: 150)
                    }
                }
                HStack(spacing: 14) {
                    Button {
                        if studio.rolling { Task { await studio.stop() } } else { pitch.pitches = []; studio.startTake() }
                    } label: {
                        ZStack {
                            Circle().fill(BoothColor.coral).frame(width: 72, height: 72)
                            if studio.rolling { RoundedRectangle(cornerRadius: 6).fill(BoothColor.black).frame(width: 24, height: 24) }
                            else { Circle().fill(BoothColor.black).frame(width: 24, height: 24) }
                        }
                    }
                    .buttonStyle(.plain)
                    .disabled(g.source == .overSong && g.backingFile == nil)
                    .accessibilityLabel(studio.rolling ? "Stop" : "Record")
                    VStack(alignment: .leading, spacing: 4) {
                        Text(studio.rolling ? "Sing it your way, then press stop" : "Press to record")
                            .font(BoothFont.body(16, .semibold))
                        Text("Every take is kept. I'll work from the latest one.")
                            .font(BoothFont.body(13)).foregroundStyle(BoothColor.haze)
                    }
                    Spacer()
                    if !(studio.song?.takes ?? []).isEmpty {
                        Button { studio.play(fromStart: true) } label: { Label("Listen back", systemImage: "play.fill") }
                            .buttonStyle(Pill(height: 44)).disabled(studio.rolling)
                    }
                }
                ForEach(studio.song?.takes ?? []) { t in
                    TakeRow(label: "T\(t.number)", note: t == studio.song?.takes.last ? "Latest · Booth uses this one" : "Kept underneath",
                            score: t.inKey, live: false)
                }
            }
            HStack {
                Spacer()
                Button { studio.guideFinishCapture() } label: { Label("I'm happy with this take", systemImage: "checkmark") }
                    .buttonStyle(PrimaryButton(color: BoothColor.lilac))
                    .disabled((studio.song?.takes ?? []).isEmpty || studio.rolling || studio.busy != nil)
            }
        }
    }

    private func captureIntro(_ s: GuideSource) -> String {
        switch s {
        case .raw: return "Sing the song the way you hear it in your head: any tempo, any key, no click. Booth's engineers and composer work out the rest from your voice."
        case .file: return "Bring in a vocal you already have: a voice memo, WAV, M4A or MP3. Booth listens to it and builds from there."
        case .overSong: return "Drop in the song you want to sing over, then record your vocal on top. Booth takes the tempo from the backing track."
        }
    }

    private func pick(backing: Bool) {
        let p = NSOpenPanel()
        p.allowedContentTypes = [.audio]
        p.allowsMultipleSelection = false
        p.message = backing ? "Choose the song to sing over" : "Choose your vocal"
        if p.runModal() == .OK, let url = p.url { studio.guideImport(url, backing: backing) }
    }

    // MARK: Options

    private func options(_ g: GuideState) -> some View {
        let opts = studio.guideOptions(g.step)
        let current = chosen ?? g.applied[g.step.rawValue] ?? opts.first(where: \.pick)?.id
        return LazyVGrid(columns: [GridItem(.adaptive(minimum: 240), spacing: 12)], spacing: 12) {
            ForEach(opts) { o in
                let selected = current == o.id
                VStack(alignment: .leading, spacing: 8) {
                    HStack {
                        Text(o.title).font(BoothFont.body(16, .semibold))
                        Spacer()
                        if o.pick { Text("Booth's pick").font(BoothFont.body(11, .medium)).foregroundStyle(BoothColor.lilac) }
                    }
                    Text(o.detail).font(BoothFont.body(13)).foregroundStyle(BoothColor.haze)
                        .fixedSize(horizontal: false, vertical: true)
                    Spacer(minLength: 0)
                    HStack {
                        Button {
                            chosen = o.id
                            if studio.previewing == o.id { studio.stopPreview() } else { studio.guidePreview(o.id) }
                        } label: {
                            Label(studio.previewing == o.id ? "Stop" : "Preview", systemImage: studio.previewing == o.id ? "stop.fill" : "play.fill")
                        }
                        .buttonStyle(Pill(fill: studio.previewing == o.id ? BoothColor.coral : BoothColor.raised,
                                          text: studio.previewing == o.id ? BoothColor.black : BoothColor.paper, height: 32))
                        .disabled(studio.busy != nil)
                        if g.applied[g.step.rawValue] == o.id {
                            Text("In the song now").font(BoothFont.body(11)).foregroundStyle(BoothColor.mint)
                        }
                    }
                }
                .frame(maxWidth: .infinity, minHeight: 130, alignment: .topLeading)
                .padding(16)
                .background(RoundedRectangle(cornerRadius: 14).fill(selected ? Color(hex: 0x2A1F1C) : BoothColor.stage))
                .overlay(RoundedRectangle(cornerRadius: 14).strokeBorder(selected ? BoothColor.coral : BoothColor.line, lineWidth: selected ? 2 : 1))
                .contentShape(Rectangle())
                .onTapGesture { chosen = o.id }
            }
        }
    }

    private func actions(_ g: GuideState) -> some View {
        let opts = studio.guideOptions(g.step)
        let current = chosen ?? g.applied[g.step.rawValue] ?? opts.first(where: \.pick)?.id
        let name = opts.first { $0.id == current }?.title ?? ""
        return HStack(spacing: 12) {
            if g.step.skippable {
                Button { studio.guideSkip() } label: { Text(skipLabel(g.step)) }
                    .buttonStyle(Pill(height: 44))
                    .disabled(studio.busy != nil)
            }
            Spacer()
            Button {
                if let c = current { studio.guideAccept(c) }
            } label: {
                Label(g.step == .master ? "Master and finish" : "Keep \u{201C}\(name)\u{201D} and continue", systemImage: "checkmark")
            }
            .buttonStyle(PrimaryButton(color: BoothColor.lilac))
            .disabled(current == nil || studio.busy != nil)
        }
    }

    private func skipLabel(_ s: GuideStep) -> String {
        switch s {
        case .tempo: return "Skip: keep it free-time (no band)"
        case .chords: return "Skip chords"
        case .band: return "Skip: no band"
        case .master: return "Skip mastering, just export"
        default: return "Skip this step"
        }
    }

    // MARK: Checklist

    private var checklist: some View {
        VStack(alignment: .leading, spacing: 14) {
            Eyebrow(text: "What the track needs")
            ForEach(GuideStep.allCases) { s in
                let mark = g?.mark(s) ?? .todo
                let now = g?.step == s && !(g?.finished ?? false)
                HStack(alignment: .top, spacing: 10) {
                    Image(systemName: mark == .accepted ? "checkmark.circle.fill" : mark == .skipped ? "arrow.uturn.forward.circle" : now ? "circle.dotted" : "circle")
                        .foregroundStyle(mark == .accepted ? BoothColor.mint : now ? BoothColor.coral : BoothColor.haze)
                        .font(.system(size: 16))
                    VStack(alignment: .leading, spacing: 2) {
                        Text(s.need).font(BoothFont.body(14, now ? .semibold : .regular))
                            .foregroundStyle(mark == .todo && !now ? BoothColor.haze : BoothColor.paper)
                        Text(mark == .skipped ? "Skipped" : detail(s) ?? s.role)
                            .font(BoothFont.body(12)).foregroundStyle(BoothColor.haze).lineLimit(2)
                    }
                }
            }
            Spacer(minLength: 0)
            if !studio.steps.isEmpty {
                Eyebrow(text: "Last studio step")
                Text("\(studio.steps.last!.tool) · \(studio.steps.last!.detail)").font(BoothFont.mono(11)).foregroundStyle(BoothColor.haze)
                    .lineLimit(3)
            }
        }
    }

    private func detail(_ s: GuideStep) -> String? {
        guard let g, g.mark(s) == .accepted else { return nil }
        let a = studio.song?.arrangement
        switch s {
        case .capture: return g.analysis.map { "\(timeString($0.voiceEnd - $0.voiceStart)) of singing" }
        case .tempo: return a.map { String(format: "%.1f BPM · %d bars", $0.exactBPM, $0.totalBars) }
        case .chords: return a.map { "\($0.key.longName)" }
        default:
            let id = g.applied[s.rawValue] ?? ""
            return studio.guideOptions(s).first { $0.id == id }?.title
        }
    }
}

struct RoleBadge: View {
    var role: String
    var body: some View {
        HStack(spacing: 6) {
            Image(systemName: icon).font(.system(size: 12))
            Text(role).font(BoothFont.body(12, .medium))
        }
        .padding(.horizontal, 10).frame(height: 26)
        .background(Capsule().fill(BoothColor.lilacDeep))
        .foregroundStyle(Color(hex: 0xE4DCFF))
    }
    private var icon: String {
        switch role {
        case "Audio specialist": return "waveform.badge.magnifyingglass"
        case "Mix engineer": return "slider.horizontal.3"
        case "Music producer": return "music.quarternote.3"
        case "Music composer": return "pianokeys"
        case "Master engineer": return "dial.medium"
        default: return "mic"
        }
    }
}

struct Bubble2: View {
    var text: String
    var body: some View {
        HStack(alignment: .top, spacing: 10) {
            BoothMark(size: 22)
            Text(text).font(BoothFont.body(14)).fixedSize(horizontal: false, vertical: true)
        }
        .padding(14)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(RoundedRectangle(cornerRadius: 14).fill(BoothColor.raised))
    }
}
