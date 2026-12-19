import AppKit
import SwiftUI

/// The player, always at the bottom of Record and Studio: play/pause, skip, jump by song part,
/// a map of the song you can click or drag to seek, loop a part, and listening volume.
struct PlayerBar: View {
    @EnvironmentObject var studio: Studio
    @State private var volume: Double = 1
    @State private var keys: Any?

    var body: some View {
        HStack(spacing: 18) {
            controls
            VStack(alignment: .leading, spacing: 6) {
                HStack(spacing: 10) {
                    Text(studio.playerLabel).font(BoothFont.body(13, .medium)).lineLimit(1)
                    Text(studio.partLabel).font(BoothFont.body(12)).foregroundStyle(BoothColor.lilac).lineLimit(1)
                    Spacer()
                    Text("\(timeString(studio.positionSeconds)) / \(timeString(studio.songSeconds))")
                        .font(BoothFont.mono(13)).foregroundStyle(BoothColor.mist)
                }
                SongMap()
                    .frame(height: 30)
            }
            .frame(maxWidth: .infinity)
            loopButton
            volumeControl
        }
        .padding(.horizontal, 24)
        .frame(height: 84)
        .background(BoothColor.panel)
        .overlay(alignment: .top) { Rectangle().fill(BoothColor.line).frame(height: 1) }
        .onAppear {
            volume = studio.volume
            keys = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { e in handle(e) ? nil : e }
        }
        .onDisappear {
            if let keys { NSEvent.removeMonitor(keys) }
            keys = nil
        }
        .onChange(of: studio.volume) { _, v in if abs(v - volume) > 0.001 { volume = v } }
    }

    private var controls: some View {
        HStack(spacing: 6) {
            iconButton("backward.end.fill", "Previous part (Shift ←)") { studio.previousPart() }
            iconButton("gobackward.10", "Back 10 seconds (←)") { studio.skip(-10) }
            Button { studio.playPause() } label: {
                ZStack {
                    Circle().fill(BoothColor.paper).frame(width: 48, height: 48)
                    Image(systemName: studio.rolling ? "pause.fill" : "play.fill")
                        .font(.system(size: 18)).foregroundStyle(BoothColor.black)
                        .offset(x: studio.rolling ? 0 : 2)
                }
            }
            .buttonStyle(.plain)
            .help(studio.rolling ? "Pause (Space)" : "Play (Space)")
            .accessibilityLabel(studio.rolling ? "Pause" : "Play")
            .disabled(studio.recording || studio.song == nil)
            iconButton("goforward.10", "Forward 10 seconds (→)") { studio.skip(10) }
            iconButton("forward.end.fill", "Next part (Shift →)") { studio.nextPart() }
        }
    }

    private func iconButton(_ symbol: String, _ label: String, _ action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Image(systemName: symbol).font(.system(size: 15, weight: .semibold)).frame(width: 36, height: 44)
        }
        .buttonStyle(.plain)
        .foregroundStyle(BoothColor.mist)
        .help(label)
        .accessibilityLabel(label)
        .disabled(studio.recording || studio.song == nil)
    }

    private var loopButton: some View {
        Button { studio.toggleLoop() } label: {
            Label(studio.loopPart.map { "Looping \($0.name)" } ?? "Loop part", systemImage: "repeat")
                .lineLimit(1)
        }
        .buttonStyle(Pill(fill: studio.loopPart != nil ? BoothColor.coral : .clear,
                          text: studio.loopPart != nil ? BoothColor.black : BoothColor.mist, height: 36))
        .help("Loop the part you're in, to practise it (L)")
        .disabled(studio.recording || studio.song == nil)
    }

    private var volumeControl: some View {
        HStack(spacing: 8) {
            Button { studio.toggleOutputMute() } label: {
                Image(systemName: studio.outputMuted || volume < 0.01 ? "speaker.slash.fill" : volume < 0.5 ? "speaker.wave.1.fill" : "speaker.wave.2.fill")
                    .font(.system(size: 14)).frame(width: 28, height: 44)
            }
            .buttonStyle(.plain).foregroundStyle(studio.outputMuted ? BoothColor.coral : BoothColor.mist)
            .help(studio.outputMuted ? "Unmute (M)" : "Mute what you hear (M)")
            .accessibilityLabel(studio.outputMuted ? "Unmute" : "Mute")
            BoothSlider(value: $volume, tint: BoothColor.paper) { studio.setVolume(volume) }
                .frame(width: 96)
                .help("How loud you hear it. Exports aren't affected.")
            Text(studio.outputMuted ? "muted" : "\(Int((volume * 100).rounded()))%")
                .font(BoothFont.mono(11)).foregroundStyle(BoothColor.haze).frame(width: 38, alignment: .leading)
        }
    }

    /// Space play/pause, ←/→ 10 s, Shift ←/→ parts, Home from the top, L loop, M mute, ↑/↓ volume.
    /// Ignored while you're typing in a text field.
    private func handle(_ e: NSEvent) -> Bool {
        guard studio.song != nil, studio.sheet == nil, studio.confirm == nil,
              e.modifierFlags.intersection([.command, .control, .option]).isEmpty else { return false }
        if NSApp.keyWindow?.firstResponder is NSText { return false }
        let shift = e.modifierFlags.contains(.shift)
        switch e.keyCode {
        case 49: studio.playPause()                                   // space
        case 123: shift ? studio.previousPart() : studio.skip(-10)    // ←
        case 124: shift ? studio.nextPart() : studio.skip(10)         // →
        case 115: studio.seek(to: 0)                                  // home
        case 126: studio.setVolume(studio.volume + 0.1)               // ↑
        case 125: studio.setVolume(studio.volume - 0.1)               // ↓
        default:
            switch e.charactersIgnoringModifiers?.lowercased() {
            case "l": studio.toggleLoop()
            case "m": studio.toggleOutputMute()
            default: return false
            }
        }
        return true
    }
}

/// The song as blocks, one per part. Click a part or drag anywhere to move the playhead.
struct SongMap: View {
    @EnvironmentObject var studio: Studio
    @State private var hover: Double?

    var body: some View {
        let a = studio.song?.arrangement
        let total = max(1, Double(a?.totalBars ?? 40))
        let frac = min(1, studio.positionSeconds / max(studio.songSeconds, 1))
        GeometryReader { geo in
            let w = geo.size.width
            ZStack(alignment: .topLeading) {
                ForEach(a?.sections ?? []) { s in
                    let x = w * Double(s.startBar - 1) / total
                    let sw = max(2, w * Double(s.bars) / total - 2)
                    let playedTo = max(0, min(sw, w * frac - x))
                    let looped = studio.loopPart == s
                    ZStack(alignment: .leading) {
                        RoundedRectangle(cornerRadius: 6).fill(s.isBig ? BoothColor.lilacDeep : BoothColor.raised)
                        RoundedRectangle(cornerRadius: 6).fill((s.isBig ? BoothColor.lilac : BoothColor.mist).opacity(0.28))
                            .frame(width: playedTo)
                        Text(s.name).font(BoothFont.body(10.5, .medium)).foregroundStyle(s.isBig ? BoothColor.lilac : BoothColor.mist)
                            .lineLimit(1).padding(.horizontal, 6)
                    }
                    .overlay(RoundedRectangle(cornerRadius: 6)
                        .strokeBorder(looped ? BoothColor.coral : .clear, style: StrokeStyle(lineWidth: 1.5, dash: [4, 3])))
                    .frame(width: sw, height: geo.size.height)
                    .clipShape(RoundedRectangle(cornerRadius: 6))
                    .offset(x: x)
                    .help("\(s.name) · bars \(s.startBar)–\(s.endBar - 1)")
                }
                if let hover {
                    Rectangle().fill(BoothColor.haze).frame(width: 1, height: geo.size.height).offset(x: w * hover)
                    Text(timeString(hover * studio.songSeconds)).font(BoothFont.mono(10)).foregroundStyle(BoothColor.paper)
                        .padding(.horizontal, 4).background(RoundedRectangle(cornerRadius: 3).fill(BoothColor.black.opacity(0.8)))
                        .offset(x: min(max(0, w * hover + 4), w - 36), y: -14)
                }
                Capsule().fill(BoothColor.paper).frame(width: 3, height: geo.size.height + 6)
                    .offset(x: max(0, w * frac - 1.5), y: -3)
            }
            .contentShape(Rectangle())
            .onContinuousHover { phase in
                if case .active(let p) = phase { hover = max(0, min(1, p.x / max(w, 1))) } else { hover = nil }
            }
            .gesture(DragGesture(minimumDistance: 0)
                .onEnded { g in studio.seek(to: max(0, min(1, g.location.x / max(w, 1))) * studio.songSeconds) })
        }
        .accessibilityElement()
        .accessibilityLabel("Song position")
        .accessibilityValue("\(timeString(studio.positionSeconds)) of \(timeString(studio.songSeconds))")
        .accessibilityAdjustableAction { d in studio.skip(d == .increment ? 10 : -10) }
    }
}
