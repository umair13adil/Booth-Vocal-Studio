import SwiftUI

/// Between "build the band" and "record": check the mic level, the headphones and the first note,
/// then go straight to recording.
struct SoundCheckView: View {
    @EnvironmentObject var studio: Studio
    @StateObject var pitch = PitchMonitor()
    @State private var goodMicFrames = 0
    @State private var loudFrames = 0
    @State private var heardBand = false
    @State private var noteFrames = 0
    @State private var clickOn = true

    var micOK: Bool { goodMicFrames >= 12 }
    var noteOK: Bool { noteFrames >= 6 }

    /// The note the song comes home to (the key's root), around the middle of a singing voice.
    var target: Int {
        let n = 48 + (studio.song?.arrangement.key.root ?? 9)
        return n < 52 ? n + 12 : n
    }

    var body: some View {
        VStack(spacing: 0) {
            SongHeader(trailing: AnyView(
                Button("Skip to recording") { studio.screen = .record }.buttonStyle(Pill(height: 36))
            ))
            HStack(spacing: 0) {
                ScrollView { checks.padding(32) }
                Divider().overlay(BoothColor.line)
                ScrollView { summary.padding(24) }.frame(width: 360).background(BoothColor.panel)
            }
        }
        .background(BoothColor.black)
        .onAppear {
            if let k = studio.song?.arrangement.key { pitch.key = k }
            clickOn = !(studio.song?.lane(.click)?.muted ?? false)
            pitch.start()
        }
        .onDisappear { pitch.stop() }
        .onChange(of: pitch.pitches.count) { _, _ in tick() }
    }

    private func tick() {
        let l = pitch.level
        if l > 0.12 && l < 0.85 { goodMicFrames += 1 }
        if l >= 0.95 { loudFrames += 1 }
        if let m = pitch.pitches.last ?? nil {
            let off = (m - Double(target)).truncatingRemainder(dividingBy: 12)
            let cents = abs(off > 6 ? off - 12 : (off < -6 ? off + 12 : off))
            if cents <= 0.5 { noteFrames += 1 }
        }
    }

    // MARK: Checks

    private var checks: some View {
        VStack(alignment: .leading, spacing: 20) {
            VStack(alignment: .leading, spacing: 6) {
                Text("Sound check").font(BoothFont.display(40))
                Text("Your band is ready. Three quick checks, then you go straight into recording.")
                    .font(BoothFont.body(16)).foregroundStyle(BoothColor.haze)
            }

            step(1, "Your mic", done: micOK) {
                VStack(alignment: .leading, spacing: 10) {
                    Text(pitch.denied ? "Mic access is off for Booth (System Settings › Privacy › Microphone)."
                         : "Sing a line of the hook at full voice, the way you'll sing it for real.")
                        .font(BoothFont.body(14)).foregroundStyle(BoothColor.mist)
                    LevelMeter(level: pitch.level).frame(height: 22)
                    Text(micAdvice).font(BoothFont.body(13, .medium))
                        .foregroundStyle(loudFrames > 3 && pitch.level > 0.9 ? BoothColor.coral : (micOK ? BoothColor.mint : BoothColor.haze))
                }
            }

            step(2, "Your headphones", done: heardBand) {
                VStack(alignment: .leading, spacing: 10) {
                    Text("Put headphones on so the band doesn't leak into your mic. Play the band and set your headphone volume so you hear it and yourself clearly.")
                        .font(BoothFont.body(14)).foregroundStyle(BoothColor.mist).fixedSize(horizontal: false, vertical: true)
                    HStack(spacing: 10) {
                        Button {
                            if studio.rolling { Task { await studio.stop() } } else { studio.playForSoundCheck(); heardBand = true }
                        } label: {
                            Label(studio.rolling ? "Stop" : "Play the band", systemImage: studio.rolling ? "stop.fill" : "play.fill")
                        }
                        .buttonStyle(Pill(fill: BoothColor.lilacDeep, height: 40))
                        Button(clickOn ? "Click: on" : "Click: off") {
                            clickOn.toggle(); studio.setClickInHeadphones(clickOn)
                        }
                        .buttonStyle(Pill(height: 40))
                        Text("The click keeps you in time. Turn it off if the drums are enough.")
                            .font(BoothFont.body(12)).foregroundStyle(BoothColor.haze)
                    }
                }
            }

            step(3, "Your first note", done: noteOK) {
                VStack(alignment: .leading, spacing: 10) {
                    Text("Hum or sing \(MusicalKey.names[target % 12]), the home note of \(studio.song?.arrangement.key.longName ?? "the song"). Any octave is fine.")
                        .font(BoothFont.body(14)).foregroundStyle(BoothColor.mist)
                    HStack(spacing: 14) {
                        Text(heardNote).font(BoothFont.display(34)).frame(minWidth: 70, alignment: .leading)
                            .foregroundStyle(noteOK ? BoothColor.mint : BoothColor.paper)
                        Text(noteAdvice).font(BoothFont.body(13)).foregroundStyle(BoothColor.haze)
                    }
                    PitchLane(pitches: pitch.pitches, key: studio.song?.arrangement.key ?? MusicalKey(root: 9, minor: true))
                        .frame(height: 90)
                }
            }

            HStack(spacing: 14) {
                Button { studio.recordFromSoundCheck() } label: { Label("Record now", systemImage: "record.circle") }
                    .buttonStyle(PrimaryButton())
                    .disabled(studio.busy != nil)
                Text(micOK && heardBand && noteOK ? "All set. Booth starts from the top: the intro counts you in."
                     : "You can record any time. The checks just help the first take sound good.")
                    .font(BoothFont.body(13)).foregroundStyle(BoothColor.haze)
            }
        }
        .frame(maxWidth: 820, alignment: .leading)
    }

    private var micAdvice: String {
        if pitch.denied { return "Booth can't hear the mic yet." }
        if loudFrames > 3 && pitch.level > 0.9 { return "Too loud: it may distort. Turn the input gain down or step back a little." }
        if micOK { return "Sounds good. Keep this distance from the mic." }
        if pitch.level < 0.05 { return "Booth can't hear you yet. Check the input in Settings or move closer." }
        if pitch.level < 0.12 { return "A bit quiet. Turn the input gain up or come a little closer." }
        return "Keep singing…"
    }

    private var heardNote: String {
        guard let m = pitch.pitches.last ?? nil else { return "–" }
        return MusicalKey.names[((Int(m.rounded()) % 12) + 12) % 12]
    }

    private var noteAdvice: String {
        if noteOK { return "Right on it. That's where the song lives." }
        guard let m = pitch.pitches.last ?? nil else { return "Waiting for your voice…" }
        var off = (m - Double(target)).truncatingRemainder(dividingBy: 12)
        if off > 6 { off -= 12 } else if off < -6 { off += 12 }
        if abs(off) <= 0.5 { return "Hold it…" }
        return off > 0 ? "A little high. Slide down." : "A little low. Slide up."
    }

    @ViewBuilder
    private func step<C: View>(_ n: Int, _ title: String, done: Bool, @ViewBuilder content: () -> C) -> some View {
        Card {
            HStack(alignment: .top, spacing: 14) {
                ZStack {
                    Circle().fill(done ? BoothColor.mint : BoothColor.raised).frame(width: 30, height: 30)
                    if done { Image(systemName: "checkmark").font(.system(size: 13, weight: .bold)).foregroundStyle(BoothColor.black) }
                    else { Text("\(n)").font(BoothFont.mono(13)) }
                }
                VStack(alignment: .leading, spacing: 10) {
                    Text(title).font(BoothFont.body(17, .semibold))
                    content()
                }
                Spacer(minLength: 0)
            }
        }
    }

    // MARK: Summary

    private var summary: some View {
        let a = studio.song?.arrangement
        return VStack(alignment: .leading, spacing: 14) {
            Eyebrow(text: "Your band", color: BoothColor.lilac)
            Text("\(a?.key.longName ?? "") · \(a?.bpm ?? 0) BPM · \(a?.genre.rawValue ?? "")").font(BoothFont.mono(13))
            if let g = a?.groove { Text(g.summary).font(BoothFont.body(13)).foregroundStyle(BoothColor.mist) }
            ForEach(studio.song?.lanes.filter { $0.role != .vocal && $0.role != .click } ?? []) { lane in
                HStack {
                    Text(lane.role.title).font(BoothFont.body(13, .medium))
                    Spacer()
                    Text(lane.sound).font(BoothFont.body(12)).foregroundStyle(BoothColor.haze)
                }
            }
            Eyebrow(text: "Song map")
            ForEach(a?.sections ?? []) { s in
                VStack(alignment: .leading, spacing: 3) {
                    HStack {
                        Text(s.name).font(BoothFont.body(13, .medium)).foregroundStyle(s.isBig ? BoothColor.lilac : BoothColor.paper)
                        Spacer()
                        Text("bar \(s.startBar) · \(s.bars) bars").font(BoothFont.mono(11)).foregroundStyle(BoothColor.haze)
                    }
                    if let first = s.cues?.lines.first {
                        Text(first.text).font(BoothFont.body(12)).foregroundStyle(BoothColor.haze).lineLimit(1)
                    }
                }
                .padding(10)
                .background(RoundedRectangle(cornerRadius: 10).fill(BoothColor.stage))
            }
        }
    }
}

/// Input level with the "good" zone marked.
struct LevelMeter: View {
    var level: Double   // 0...1
    var body: some View {
        GeometryReader { geo in
            let w = geo.size.width
            ZStack(alignment: .leading) {
                RoundedRectangle(cornerRadius: 6).fill(BoothColor.stage)
                RoundedRectangle(cornerRadius: 6).fill(BoothColor.mint.opacity(0.12))
                    .frame(width: w * 0.73).offset(x: w * 0.12)
                RoundedRectangle(cornerRadius: 6)
                    .fill(level > 0.9 ? BoothColor.coral : (level > 0.12 ? BoothColor.mint : BoothColor.haze))
                    .frame(width: max(4, w * min(1, level)))
                    .animation(.linear(duration: 0.08), value: level)
            }
        }
    }
}
