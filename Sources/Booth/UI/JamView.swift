import SwiftUI

/// Live jamming: sing, and Booth's band follows you. Coral = go; lilac = what the band (Booth) is doing.
struct JamView: View {
    @EnvironmentObject var studio: Studio
    @EnvironmentObject var engine: Engine
    @StateObject var jam = JamSession()
    @State private var title = ""   // empty: Booth names it "Jam in <key>"
    @State private var taps: [Date] = []

    var body: some View {
        VStack(spacing: 0) {
            header
            HStack(spacing: 0) {
                ScrollView { center.padding(32) }
                Divider().overlay(BoothColor.line)
                side.frame(width: 340).padding(24).background(BoothColor.panel)
            }
        }
        .background(BoothColor.black)
        .onDisappear { jam.stop() }
    }

    // MARK: Header

    private var header: some View {
        HStack(spacing: 14) {
            Button { jam.stop(); studio.screen = .start } label: { Image(systemName: "chevron.left") }
                .buttonStyle(Pill(height: 34))
                .disabled(jam.running)
            BoothMark(size: 26)
            Text("Jam").font(BoothFont.display(22))
            Text("Sing. Booth's band follows you.").font(BoothFont.body(14)).foregroundStyle(BoothColor.haze)
            Spacer()
            Label("Headphones on · \(InputDevice.name)", systemImage: "headphones")
                .font(BoothFont.body(13)).foregroundStyle(BoothColor.haze)
        }
        .padding(.horizontal, 24).frame(height: 64)
        .background(BoothColor.panel)
        .overlay(alignment: .bottom) { Rectangle().fill(BoothColor.line).frame(height: 1) }
    }

    // MARK: Center

    private var center: some View {
        VStack(alignment: .leading, spacing: 22) {
            if !jam.running && jam.finished == nil { setupStrip }
            nowPlaying
            chordStrip
            Card {
                VStack(alignment: .leading, spacing: 10) {
                    HStack {
                        Text("Your voice").font(BoothFont.body(13, .medium))
                        Spacer()
                        Text(jam.denied ? "Mic access is off for Booth (System Settings › Privacy › Microphone)" :
                                (jam.key.map { "Coral = your voice · lilac lines = notes of \($0.longName)" } ?? "Coral = your voice"))
                            .font(BoothFont.body(12)).foregroundStyle(jam.denied ? BoothColor.coral : BoothColor.haze)
                    }
                    PitchLane(pitches: jam.pitches, key: jam.key ?? MusicalKey(root: 0, minor: false), capacity: JamSession.pitchCapacity)
                        .frame(height: 150)
                }
            }
            if let take = jam.finished { review(take) } else { controls }
            if let e = jam.error {
                Text(e).font(BoothFont.body(13)).foregroundStyle(BoothColor.coral)
            }
        }
        .frame(maxWidth: 900, alignment: .leading)
    }

    private var setupStrip: some View {
        VStack(alignment: .leading, spacing: 10) {
            Eyebrow(text: "Before you start")
            HStack(spacing: 8) {
                ForEach(Genre.allCases) { g in
                    Button(g.rawValue) { jam.setup.genre = g; jam.setup.bpm = g.defaultBPM }
                        .buttonStyle(Pill(fill: jam.setup.genre == g ? BoothColor.paper : BoothColor.stage,
                                          text: jam.setup.genre == g ? BoothColor.black : BoothColor.paper,
                                          stroke: jam.setup.genre == g ? nil : BoothColor.line2, height: 36))
                }
                Spacer()
            }
            HStack(spacing: 8) {
                Menu {
                    Button("Key: Auto (Booth listens)") { jam.setup.key = nil }
                    ForEach(MusicalKey.all, id: \.self) { k in Button("Key: \(k.longName)") { jam.setup.key = k } }
                } label: {
                    Text("Key: \(jam.setup.key?.longName ?? "Auto")").font(BoothFont.mono(13))
                }
                .menuStyle(.borderlessButton).fixedSize()
                .padding(.horizontal, 12).frame(height: 36)
                .background(Capsule().strokeBorder(BoothColor.line2))
                HStack(spacing: 4) {
                    Button { jam.setup.bpm = max(50, jam.setup.bpm - 1) } label: { Image(systemName: "minus") }.buttonStyle(.plain)
                    Text("\(jam.setup.bpm) BPM").font(BoothFont.mono(13)).frame(width: 70)
                    Button { jam.setup.bpm = min(180, jam.setup.bpm + 1) } label: { Image(systemName: "plus") }.buttonStyle(.plain)
                }
                .padding(.horizontal, 12).frame(height: 36)
                .background(Capsule().strokeBorder(BoothColor.line2))
                Button("Tap tempo") { tapTempo() }.buttonStyle(Pill(height: 36))
                Spacer()
            }
        }
    }

    private var nowPlaying: some View {
        let bar = jam.currentBar
        return HStack(alignment: .firstTextBaseline, spacing: 18) {
            VStack(alignment: .leading, spacing: 6) {
                Eyebrow(text: jam.running ? "Booth's band" : (jam.finished != nil ? "Your jam" : "Ready when you are"),
                        color: jam.running ? BoothColor.lilac : BoothColor.haze)
                Text(chordLabel(bar)).font(BoothFont.display(64)).foregroundStyle(jam.running ? BoothColor.lilac : BoothColor.paper)
            }
            VStack(alignment: .leading, spacing: 6) {
                keyChip
                if jam.running, let b = bar {
                    Text("Bar \(b.bar) · \(JamView.energyName(b.energy, b.phase))")
                        .font(BoothFont.mono(14)).foregroundStyle(BoothColor.haze)
                }
            }
            Spacer()
        }
    }

    private var keyChip: some View {
        let text: String
        if let k = jam.key { text = jam.keyLocked ? "Key: \(k.longName)" : "Hearing \(k.longName)…" }
        else { text = jam.running ? "Listening for your key…" : "Key: Auto" }
        return Text(text).font(BoothFont.mono(13)).foregroundStyle(BoothColor.lilac)
            .padding(.horizontal, 12).frame(height: 28).background(Capsule().fill(BoothColor.lilacDeep))
    }

    private func chordLabel(_ b: JamBar?) -> String {
        guard let b else { return "Sing anything" }
        guard let c = b.chord, let k = b.key else { return "Listening" }
        return c.name(in: k)
    }

    static func energyName(_ e: Int, _ p: JamPhase) -> String {
        if p == .listening { return "finding your key" }
        if p == .vamp { return "vamping, come back in" }
        return ["quiet", "groove", "band", "full band"][max(0, min(3, e))]
    }

    private var chordStrip: some View {
        let recent = Array(jam.bars.suffix(jam.finished == nil ? 12 : 0))
        return HStack(spacing: 6) {
            ForEach(recent, id: \.bar) { b in
                let now = b.bar == jam.currentBar?.bar && jam.running
                VStack(spacing: 4) {
                    Text(b.chord.flatMap { c in b.key.map { c.name(in: $0) } } ?? "·")
                        .font(BoothFont.body(14, .semibold)).lineLimit(1).minimumScaleFactor(0.6)
                    Text("\(b.bar)").font(BoothFont.mono(10)).foregroundStyle(BoothColor.haze)
                }
                .frame(maxWidth: .infinity, minHeight: 52)
                .background(RoundedRectangle(cornerRadius: 10).fill(now ? BoothColor.lilacDeep : BoothColor.stage))
                .overlay(RoundedRectangle(cornerRadius: 10).strokeBorder(now ? BoothColor.lilac : BoothColor.line))
                .foregroundStyle(now ? BoothColor.lilac : BoothColor.paper)
            }
            if recent.isEmpty && jam.finished == nil {
                Text("The chords Booth plays show up here, bar by bar.")
                    .font(BoothFont.body(13)).foregroundStyle(BoothColor.haze)
                    .frame(maxWidth: .infinity, minHeight: 52, alignment: .leading)
            }
        }
    }

    // MARK: Live controls

    private var controls: some View {
        HStack(spacing: 10) {
            Button {
                if jam.running { jam.stop() } else { jam.start() }
            } label: {
                Label(jam.running ? "Stop" : "Jam", systemImage: jam.running ? "stop.fill" : "mic.fill")
                    .frame(minWidth: 120)
            }
            .buttonStyle(PrimaryButton())
            if jam.running {
                Button(jam.hold ? "Holding chord" : "Hold") { jam.toggleHold() }
                    .buttonStyle(Pill(fill: jam.hold ? BoothColor.lilacDeep : BoothColor.stage, text: jam.hold ? BoothColor.lilac : BoothColor.paper))
                Button("Build") { jam.build() }.buttonStyle(Pill())
                Button("Drop") { jam.drop() }.buttonStyle(Pill())
                if !jam.keyLocked { Button("Lock key") { jam.lockKey() }.buttonStyle(Pill()) }
            } else {
                Text("Start singing whenever you like. The band comes in once it hears your key.")
                    .font(BoothFont.body(13)).foregroundStyle(BoothColor.haze)
            }
            Spacer()
        }
    }

    // MARK: After the jam

    private func review(_ take: JamTake) -> some View {
        VStack(alignment: .leading, spacing: 14) {
            Eyebrow(text: "Pick the part to keep")
            JamTimeline(bars: take.bars, selection: jam.selection) { start in
                jam.selection.start = max(1, min(take.bars.count - jam.selection.length + 1, start))
            }
            .frame(height: 90)
            HStack(spacing: 8) {
                ForEach([8, 16, 32], id: \.self) { n in
                    Button("\(n) bars") { jam.setLength(n) }
                        .buttonStyle(Pill(fill: jam.selection.length == min(n, take.bars.count) ? BoothColor.paper : BoothColor.stage,
                                          text: jam.selection.length == min(n, take.bars.count) ? BoothColor.black : BoothColor.paper, height: 34))
                        .disabled(n > take.bars.count && n != 8)
                }
                Text("Bars \(jam.selection.start)–\(jam.selection.start + jam.selection.length - 1) · Booth marked your strongest stretch")
                    .font(BoothFont.body(12)).foregroundStyle(BoothColor.lilac)
                Spacer()
            }
            HStack(spacing: 10) {
                TextField("Song name (or Booth names it)", text: $title)
                    .textFieldStyle(.plain).font(BoothFont.body(15, .medium))
                    .padding(.horizontal, 14).frame(height: 44)
                    .background(RoundedRectangle(cornerRadius: 12).fill(BoothColor.stage))
                    .overlay(RoundedRectangle(cornerRadius: 12).strokeBorder(BoothColor.line2))
                    .frame(maxWidth: 280)
                Button { studio.keepJam(take, start: jam.selection.start, length: jam.selection.length, title: title) } label: {
                    Label("Keep this jam", systemImage: "checkmark")
                }
                .buttonStyle(PrimaryButton())
                .disabled(studio.busy != nil || !engine.ardourBuildFound)
                Button("Jam again") { jam.finished = nil; jam.start() }.buttonStyle(Pill(height: 44))
                Spacer()
            }
            if let busy = studio.busy {
                HStack(spacing: 8) { ProgressView().controlSize(.small); Text(busy).font(BoothFont.body(13)).foregroundStyle(BoothColor.lilac) }
            } else if let e = studio.error {
                Text(e).font(BoothFont.body(13)).foregroundStyle(BoothColor.coral)
            } else if !engine.ardourBuildFound {
                Text("Keeping a jam needs the Ardour build. Set its folder in Settings.").font(BoothFont.body(13)).foregroundStyle(BoothColor.coral)
            }
        }
    }

    // MARK: Side: the band

    private var side: some View {
        VStack(alignment: .leading, spacing: 14) {
            Eyebrow(text: "The band")
            ForEach(JamPart.allCases) { p in
                let notes = jam.running ? (jam.currentBar?.notes(p).count ?? 0) : 0
                HStack(spacing: 12) {
                    Circle().fill(BoothColor.lane(p.role)).frame(width: 10, height: 10)
                        .opacity(jam.muted.contains(p) ? 0.3 : 1)
                    Text(p.title).font(BoothFont.body(14, .medium))
                    Spacer()
                    // activity meter: how much this part plays in the current bar
                    HStack(spacing: 3) {
                        ForEach(0..<6, id: \.self) { i in
                            Capsule().fill(i < min(6, (notes + 2) / 3) && !jam.muted.contains(p) ? BoothColor.lane(p.role) : BoothColor.line2)
                                .frame(width: 4, height: 14)
                        }
                    }
                    Button(jam.muted.contains(p) ? "Muted" : "Mute") { jam.toggleMute(p) }
                        .buttonStyle(Pill(fill: jam.muted.contains(p) ? BoothColor.raised : BoothColor.stage, height: 30))
                }
                .padding(.horizontal, 14).frame(height: 54)
                .background(RoundedRectangle(cornerRadius: 14).fill(BoothColor.stage))
                .overlay(RoundedRectangle(cornerRadius: 14).strokeBorder(BoothColor.line))
            }
            Divider().overlay(BoothColor.line).padding(.vertical, 6)
            Eyebrow(text: "How the band follows you", color: BoothColor.lilac)
            VStack(alignment: .leading, spacing: 8) {
                tip("Finds your key in the first few bars you sing")
                tip("Picks each next chord to fit what you just sang")
                tip("Sing louder or busier and it builds; softer and it strips back")
                tip("Stop singing and it vamps until you come back in")
            }
            Spacer()
        }
    }

    private func tip(_ s: String) -> some View {
        HStack(alignment: .top, spacing: 8) {
            Circle().fill(BoothColor.lilac).frame(width: 5, height: 5).padding(.top, 6)
            Text(s).font(BoothFont.body(13)).foregroundStyle(BoothColor.mist).fixedSize(horizontal: false, vertical: true)
        }
    }

    private func tapTempo() {
        let now = Date()
        taps = taps.filter { now.timeIntervalSince($0) < 3 } + [now]
        guard taps.count >= 3 else { return }
        let gaps = zip(taps.dropFirst(), taps).map { $0.timeIntervalSince($1) }
        let bpm = 60 / (gaps.reduce(0, +) / Double(gaps.count))
        jam.setup.bpm = max(50, min(180, Int(bpm.rounded())))
    }
}

/// The whole jam as bars: height = how well you sang that bar, lilac = the bars being kept. Tap to move the window.
struct JamTimeline: View {
    var bars: [JamBar]
    var selection: (start: Int, length: Int)
    var onPick: (Int) -> Void
    var body: some View {
        GeometryReader { geo in
            let w = geo.size.width / Double(max(bars.count, 1))
            HStack(alignment: .bottom, spacing: 0) {
                ForEach(bars, id: \.bar) { b in
                    let kept = b.bar >= selection.start && b.bar < selection.start + selection.length
                    RoundedRectangle(cornerRadius: 2)
                        .fill(kept ? BoothColor.lilac : BoothColor.line2)
                        .frame(width: max(2, w - 2), height: max(6, geo.size.height * JamReview.score(b)))
                        .frame(width: w, height: geo.size.height, alignment: .bottom)
                }
            }
            .contentShape(Rectangle())
            .gesture(DragGesture(minimumDistance: 0).onChanged { g in
                onPick(Int(g.location.x / max(w, 1)) + 1 - selection.length / 2)
            })
        }
        .padding(10)
        .background(RoundedRectangle(cornerRadius: 14).fill(BoothColor.stage))
        .overlay(RoundedRectangle(cornerRadius: 14).strokeBorder(BoothColor.line))
    }
}
