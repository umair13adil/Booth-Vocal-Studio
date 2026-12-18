import AVFoundation
import SwiftUI

struct SongHeader: View {
    @EnvironmentObject var studio: Studio
    var trailing: AnyView = AnyView(EmptyView())
    var body: some View {
        HStack(spacing: 14) {
            Button { studio.screen = .start } label: {
                Image(systemName: "chevron.left").font(.system(size: 16, weight: .semibold)).frame(width: 44, height: 44)
            }
            .buttonStyle(.plain).accessibilityLabel("All songs")
            Text(studio.song?.title ?? "").font(BoothFont.display(22))
            Text("\(studio.song?.arrangement.bpm ?? 0) BPM · \(studio.song?.arrangement.key.name ?? "")")
                .font(BoothFont.mono(13)).foregroundStyle(BoothColor.haze)
            Spacer()
            if let busy = studio.busy {
                HStack(spacing: 8) {
                    ProgressView().controlSize(.small)
                    Text(busy).font(BoothFont.body(13)).foregroundStyle(BoothColor.lilac)
                }
            }
            trailing
        }
        .padding(.horizontal, 24)
        .frame(height: 68)
        .overlay(alignment: .bottom) { Rectangle().fill(BoothColor.line).frame(height: 1) }
    }
}

struct StudioView: View {
    @EnvironmentObject var studio: Studio
    @EnvironmentObject var agent: BoothAgent
    @State private var ask = ""
    @State private var player: AVAudioPlayer?
    @State private var comparing: Int?

    var body: some View {
        VStack(spacing: 0) {
            SongHeader(trailing: AnyView(headerButtons))
            HStack(spacing: 0) {
                ScrollView { main.padding(24) }
                Divider().overlay(BoothColor.line)
                askPanel.frame(width: 360).background(BoothColor.panel)
            }
        }
        .background(BoothColor.black)
        .sheet(item: $studio.sheet) { sheet in
            switch sheet {
            case .sound(let role): SoundPickerView(role: role).environmentObject(studio)
            case .vocal: VocalFXView().environmentObject(studio)
            }
        }
    }

    private var headerButtons: some View {
        HStack(spacing: 10) {
            versionTabs
            Button { studio.openInArdour() } label: { Label("Open in Ardour", systemImage: "arrow.up.right.square") }
                .buttonStyle(Pill(fill: .clear, height: 44))
            Button("Master & export") { studio.master() }
                .buttonStyle(PrimaryButton())
                .disabled(studio.busy != nil)
        }
    }

    private var versionTabs: some View {
        let versions = Array((studio.song?.versions ?? []).suffix(4))
        return HStack(spacing: 4) {
            ForEach(versions) { v in
                let current = v.number == studio.song?.currentVersion
                Button(current ? "v\(v.number) · \(v.label)" : "v\(v.number)") {
                    if !current { studio.restore(v) }
                }
                .buttonStyle(Pill(fill: current ? BoothColor.paper : .clear, text: current ? BoothColor.black : BoothColor.haze,
                                  stroke: nil, height: 32))
                .lineLimit(1)
            }
        }
        .padding(4)
        .background(Capsule().fill(BoothColor.stage))
    }

    // MARK: Main column

    private var main: some View {
        VStack(alignment: .leading, spacing: 18) {
            transport
            lanesCard
            VStack(alignment: .leading, spacing: 10) {
                Eyebrow(text: "One-tap changes")
                FlowRow(spacing: 8) {
                    ForEach(OneTap.allCases) { c in
                        Button(c.rawValue) { studio.oneTap(c) }
                            .buttonStyle(Pill())
                            .disabled(studio.busy != nil)
                    }
                    Button { studio.sheet = .vocal } label: { Label("Vocal sound", systemImage: "slider.horizontal.3") }
                        .buttonStyle(Pill(fill: BoothColor.lilacDeep, stroke: nil))
                }
            }
            if let e = studio.error {
                Text(e).font(BoothFont.body(13)).foregroundStyle(BoothColor.coral)
            }
        }
    }

    private var transport: some View {
        HStack(spacing: 16) {
            Button {
                if studio.rolling { Task { await studio.stop() } } else { studio.play() }
            } label: {
                ZStack {
                    Circle().fill(BoothColor.paper).frame(width: 52, height: 52)
                    Image(systemName: studio.rolling ? "pause.fill" : "play.fill").foregroundStyle(BoothColor.black).font(.system(size: 20))
                }
            }
            .buttonStyle(.plain).accessibilityLabel(studio.rolling ? "Pause" : "Play")
            Button { Task { await studio.stop(); studio.play(fromStart: true) } } label: { Image(systemName: "backward.end.fill") }
                .buttonStyle(.plain).foregroundStyle(BoothColor.mist).accessibilityLabel("Play from the top")
            Text("\(timeString(studio.positionSeconds)) / \(timeString(studio.songSeconds))").font(BoothFont.mono(15))
            Text(studio.song?.arrangement.genre.rawValue ?? "").font(BoothFont.mono(13)).foregroundStyle(BoothColor.haze)
            Spacer()
            let others = (studio.song?.versions ?? []).filter { $0.number != studio.song?.currentVersion && $0.preview != nil }.suffix(3)
            if !others.isEmpty {
                Text("Compare with").font(BoothFont.body(13)).foregroundStyle(BoothColor.haze)
                ForEach(Array(others)) { v in
                    Button(comparing == v.number ? "■ v\(v.number)" : "v\(v.number)") { preview(v) }
                        .buttonStyle(Pill(fill: comparing == v.number ? BoothColor.lilacDeep : .clear, text: BoothColor.mist, height: 36))
                }
            }
        }
    }

    private func preview(_ v: SongVersion) {
        if comparing == v.number { player?.stop(); comparing = nil; return }
        guard let path = v.preview, let p = try? AVAudioPlayer(contentsOf: URL(fileURLWithPath: path)) else { return }
        Task { await studio.stop() }
        p.currentTime = studio.positionSeconds
        p.play()
        player = p
        comparing = v.number
    }

    private var lanesCard: some View {
        let a = studio.song?.arrangement
        let total = Double(a?.totalBars ?? 40)
        return Card {
            VStack(alignment: .leading, spacing: 10) {
                // section header + chords
                HStack(spacing: 12) {
                    Text("Chords").font(BoothFont.body(13)).foregroundStyle(BoothColor.mist).frame(width: 190, alignment: .leading)
                    GeometryReader { geo in
                        HStack(spacing: 4) {
                            ForEach(a?.sections ?? []) { s in
                                let chords = a?.chords(for: s) ?? []
                                VStack(alignment: .leading, spacing: 4) {
                                    Text(s.kind == .chorus && (a?.chorusLift ?? false) ? "\(s.name) · lifted" : s.name)
                                        .font(BoothFont.body(11)).foregroundStyle(s.kind == .chorus ? BoothColor.lilac : BoothColor.haze)
                                        .lineLimit(1)
                                    HStack(spacing: 3) {
                                        ForEach(Array(chords.prefix(s.bars).enumerated()), id: \.offset) { _, c in
                                            Text(c.name(in: a!.key)).font(BoothFont.mono(11)).lineLimit(1).minimumScaleFactor(0.6)
                                                .frame(maxWidth: .infinity).frame(height: 26)
                                                .background(RoundedRectangle(cornerRadius: 6).fill(s.kind == .chorus ? BoothColor.lilacDeep : BoothColor.raised))
                                        }
                                    }
                                }
                                .frame(width: max(0, geo.size.width * Double(s.bars) / total - 4))
                            }
                        }
                    }
                    .frame(height: 46)
                    Spacer().frame(width: 130)
                }
                ForEach((studio.song?.lanes ?? []).filter { $0.role != .click }) { lane in
                    LaneRow(lane: lane, total: total, onSound: { studio.sheet = .sound(lane.role) }, onFX: { studio.sheet = .vocal })
                }
                // playhead legend
                HStack {
                    Spacer().frame(width: 202)
                    GeometryReader { geo in
                        Capsule().fill(BoothColor.paper).frame(width: 2, height: 10)
                            .offset(x: geo.size.width * min(1, studio.positionSeconds / max(studio.songSeconds, 1)))
                    }
                    .frame(height: 10)
                    Spacer().frame(width: 130)
                }
            }
        }
    }

    // MARK: Ask Booth

    private var askPanel: some View {
        VStack(alignment: .leading, spacing: 14) {
            HStack(spacing: 8) {
                Image(systemName: "sparkle").foregroundStyle(BoothColor.lilac)
                Text("Ask Booth").font(BoothFont.body(14, .semibold)).foregroundStyle(BoothColor.lilac)
            }
            ScrollView {
                VStack(alignment: .leading, spacing: 12) {
                    ForEach(Array(agent.transcript.enumerated()), id: \.offset) { _, m in
                        Bubble(text: m.text, mine: m.role == "user")
                    }
                    if let summary = studio.lastSummary, agent.transcript.last?.text != summary {
                        Bubble(text: summary, mine: false)
                    }
                    if !studio.steps.isEmpty {
                        VStack(alignment: .leading, spacing: 6) {
                            Text("Studio steps · last \(min(6, studio.steps.count)) of \(studio.steps.count)")
                                .font(BoothFont.body(12)).foregroundStyle(BoothColor.lilac)
                            ForEach(studio.steps.suffix(6)) { s in
                                Text("\(s.tool) · \(s.detail)").font(BoothFont.mono(11)).foregroundStyle(BoothColor.mist).lineLimit(1)
                            }
                            HStack(spacing: 8) {
                                Button("Keep it") { studio.lastSummary = nil }
                                    .buttonStyle(Pill(fill: BoothColor.lilac, text: BoothColor.black, stroke: nil, height: 34))
                                Button("Undo") { studio.undo() }
                                    .buttonStyle(Pill(fill: .clear, text: Color(hex: 0xE4DCFF), stroke: Color(hex: 0x3E3650), height: 34))
                                    .disabled((studio.song?.versions.count ?? 0) < 2 || studio.busy != nil)
                            }
                            .padding(.top, 4)
                        }
                        .padding(14)
                        .background(RoundedRectangle(cornerRadius: 16).fill(BoothColor.lilacDeep))
                    }
                }
            }
            Spacer(minLength: 0)
            HStack(spacing: 12) {
                VStack(alignment: .leading, spacing: 2) {
                    Text("Master").font(BoothFont.body(13, .medium))
                    Text(studio.song?.mastered == true ? "Glue compressor on · peaks at −1 dB" : "One tap: glue + loud, clean export")
                        .font(BoothFont.body(12)).foregroundStyle(BoothColor.haze)
                }
                Spacer()
                Toggle2(on: studio.song?.mastered == true) { studio.master() }
            }
            .padding(14)
            .background(RoundedRectangle(cornerRadius: 14).fill(BoothColor.stage))
            Text("Tell Booth what to change").font(BoothFont.body(12)).foregroundStyle(BoothColor.haze)
            HStack(spacing: 8) {
                TextField("e.g. drums lighter in verse 2", text: $ask)
                    .textFieldStyle(.plain).font(BoothFont.body(14))
                    .onSubmit(send)
                Button(action: send) {
                    Image(systemName: agent.thinking ? "ellipsis" : "arrow.up").font(.system(size: 14, weight: .bold))
                        .frame(width: 40, height: 40)
                        .background(RoundedRectangle(cornerRadius: 10).fill(ask.isEmpty ? BoothColor.line2 : BoothColor.lilac))
                        .foregroundStyle(BoothColor.black)
                }
                .buttonStyle(.plain).accessibilityLabel("Send to Booth")
                .disabled(ask.isEmpty || studio.busy != nil)
            }
            .padding(EdgeInsets(top: 6, leading: 14, bottom: 6, trailing: 6))
            .background(RoundedRectangle(cornerRadius: 14).fill(BoothColor.raised))
            .overlay(RoundedRectangle(cornerRadius: 14).strokeBorder(BoothColor.line2))
        }
        .padding(20)
    }

    private func send() {
        let text = ask.trimmingCharacters(in: .whitespaces)
        guard !text.isEmpty else { return }
        ask = ""
        studio.ask(text, agent: agent)
    }
}


struct LaneRow: View {
    @EnvironmentObject var studio: Studio
    var lane: Lane
    var total: Double
    var onSound: () -> Void
    var onFX: () -> Void
    @State private var level: Double = 0.7

    var body: some View {
        let a = studio.song?.arrangement
        HStack(spacing: 12) {
            VStack(alignment: .leading, spacing: 5) {
                HStack(spacing: 6) {
                    Text(lane.role.title).font(BoothFont.body(14, .medium))
                    Button { studio.toggleMute(lane.role) } label: {
                        Text("M").font(BoothFont.mono(10)).frame(width: 18, height: 18)
                            .background(RoundedRectangle(cornerRadius: 4).fill(lane.muted ? BoothColor.coral : BoothColor.raised))
                            .foregroundStyle(lane.muted ? BoothColor.black : BoothColor.haze)
                    }
                    .buttonStyle(.plain).accessibilityLabel(lane.muted ? "Unmute \(lane.role.title)" : "Mute \(lane.role.title)")
                }
                HStack(spacing: 6) {
                    Button(action: onSound) {
                        Text("\(lane.sound) ▾").font(BoothFont.body(12)).lineLimit(1)
                            .padding(.horizontal, 8).frame(height: 22)
                            .background(RoundedRectangle(cornerRadius: 6).fill(BoothColor.lilacDeep))
                            .foregroundStyle(Color(hex: 0xE4DCFF))
                    }
                    .buttonStyle(.plain)
                    .disabled(lane.role == .vocal)
                    if lane.role == .vocal {
                        Button(action: onFX) {
                            Text("FX 4").font(BoothFont.body(12)).padding(.horizontal, 7).frame(height: 22)
                                .overlay(RoundedRectangle(cornerRadius: 6).strokeBorder(BoothColor.line2)).foregroundStyle(BoothColor.mist)
                        }
                        .buttonStyle(.plain)
                    }
                }
            }
            .frame(width: 190, alignment: .leading)
            GeometryReader { geo in
                ZStack(alignment: .leading) {
                    RoundedRectangle(cornerRadius: 8).fill(BoothColor.raised)
                    ForEach(activeSpans(a), id: \.0) { span in
                        RoundedRectangle(cornerRadius: 8).fill(BoothColor.lane(lane.role).opacity(lane.muted ? 0.25 : 0.85))
                            .frame(width: geo.size.width * Double(span.1) / total)
                            .offset(x: geo.size.width * Double(span.0 - 1) / total)
                    }
                }
            }
            .frame(height: 32)
            HStack(spacing: 8) {
                BoothSlider(value: $level, tint: BoothColor.mist) {
                    studio.setLevel(lane.role, db: Self.db(level))
                }
                Text(lane.role == .pad && (studio.song?.versions.count ?? 0) <= 1 ? "new" : "\(Int(level * 100))")
                    .font(BoothFont.body(12)).foregroundStyle(BoothColor.haze).frame(width: 28, alignment: .trailing)
            }
            .frame(width: 130)
        }
        .frame(minHeight: 48)
        .onAppear { level = Self.position(lane.levelDb) }
        .onChange(of: lane.levelDb) { _, v in level = Self.position(v) }
    }

    /// Bars where the lane plays, as (startBar, bars) spans.
    private func activeSpans(_ a: Arrangement?) -> [(Int, Int)] {
        guard let a else { return [] }
        switch lane.role {
        case .vocal:
            return (studio.song?.takes.isEmpty ?? true) ? [] : a.sections.filter { $0.kind != .intro && $0.kind != .outro }.map { ($0.startBar, $0.bars) }
        case .bass:
            return a.sections.filter { $0.kind != .intro }.map { ($0.startBar, $0.bars) }
        case .pad:
            return a.strings ? a.sections.filter { $0.kind == .chorus }.map { ($0.startBar, $0.bars) } : []
        default:
            return [(1, a.totalBars)]
        }
    }

    static func position(_ db: Double) -> Double { max(0, min(1, (db + 30) / 36)) }
    static func db(_ position: Double) -> Double { (position * 36 - 30).rounded() }
}

struct Bubble: View {
    var text: String
    var mine: Bool
    var body: some View {
        Text(text).font(BoothFont.body(14)).lineSpacing(3)
            .padding(.horizontal, 14).padding(.vertical, 12)
            .background(RoundedRectangle(cornerRadius: 16).fill(mine ? BoothColor.raised : BoothColor.lilacDeep))
            .frame(maxWidth: 280, alignment: mine ? .trailing : .leading)
            .frame(maxWidth: .infinity, alignment: mine ? .trailing : .leading)
    }
}

/// Wrapping row of chips.
struct FlowRow: Layout {
    var spacing: CGFloat = 8
    func sizeThatFits(proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) -> CGSize {
        let width = proposal.width ?? 800
        var x: CGFloat = 0, y: CGFloat = 0, row: CGFloat = 0
        for v in subviews {
            let s = v.sizeThatFits(.unspecified)
            if x + s.width > width, x > 0 { x = 0; y += row + spacing; row = 0 }
            x += s.width + spacing; row = max(row, s.height)
        }
        return CGSize(width: width, height: y + row)
    }
    func placeSubviews(in bounds: CGRect, proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) {
        var x = bounds.minX, y = bounds.minY, row: CGFloat = 0
        for v in subviews {
            let s = v.sizeThatFits(.unspecified)
            if x + s.width > bounds.maxX, x > bounds.minX { x = bounds.minX; y += row + spacing; row = 0 }
            v.place(at: CGPoint(x: x, y: y), proposal: ProposedViewSize(s))
            x += s.width + spacing; row = max(row, s.height)
        }
    }
}
