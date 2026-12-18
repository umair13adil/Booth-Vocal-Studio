import SwiftUI

struct VocalFXView: View {
    @EnvironmentObject var studio: Studio
    @Environment(\.dismiss) var dismiss
    @State private var sound = VocalSound.presets[0]
    @State private var open = "space"

    private struct FX: Identifiable {
        let id: String, name: String, plugin: String, lo: String, hi: String, about: String
    }
    private let chain: [FX] = [
        FX(id: "tone", name: "Tone", plugin: "ACE EQ", lo: "Dark", hi: "Bright",
           about: "Shapes how bright or full your voice sounds. Booth already tames the low rumble."),
        FX(id: "smooth", name: "Smoothness", plugin: "ACE Compressor", lo: "Dynamic", hi: "Even",
           about: "Evens out loud and quiet words so every line sits forward in the mix."),
        FX(id: "echo", name: "Echo", plugin: "ACE Delay", lo: "Off", hi: "Dreamy",
           about: "Repeats the end of your lines in time with the song (quarter notes)."),
        FX(id: "space", name: "Space", plugin: "ACE Reverb", lo: "Dry", hi: "Cathedral",
           about: "Puts your voice in a room. Small keeps it close and intimate."),
    ]

    private func binding(_ id: String) -> Binding<Double> {
        Binding(get: {
            switch id { case "tone": return sound.tone; case "smooth": return sound.smooth; case "echo": return sound.echo; default: return sound.space }
        }, set: { v in
            switch id { case "tone": sound.tone = v; case "smooth": sound.smooth = v; case "echo": sound.echo = v; default: sound.space = v }
            if !sound.name.hasPrefix("Custom") { sound.name = "Custom · \(sound.name)" }
        })
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 18) {
            HStack {
                VStack(alignment: .leading, spacing: 4) {
                    Text(studio.song?.title ?? "").font(BoothFont.body(13)).foregroundStyle(BoothColor.haze)
                    Text("Your vocal sound").font(BoothFont.display(30))
                }
                Spacer()
                Button { dismiss() } label: { Image(systemName: "xmark") }.buttonStyle(.plain).foregroundStyle(BoothColor.haze)
            }
            VStack(alignment: .leading, spacing: 8) {
                Eyebrow(text: "Start from")
                HStack(spacing: 8) {
                    ForEach(VocalSound.presets, id: \.name) { p in
                        Button(p.name) { sound = p; studio.setVocal(p, commit: false) }
                            .buttonStyle(Pill(fill: sound.name == p.name ? BoothColor.paper : .clear,
                                              text: sound.name == p.name ? BoothColor.black : BoothColor.paper,
                                              stroke: sound.name == p.name ? nil : BoothColor.line2, height: 34))
                    }
                    if sound.name.hasPrefix("Custom") {
                        Text(sound.name).font(BoothFont.body(13)).foregroundStyle(BoothColor.lilac)
                    }
                }
            }
            Text("Your voice flows left to right").font(BoothFont.body(12)).foregroundStyle(BoothColor.haze)
            HStack(spacing: 10) {
                ForEach(chain) { fx in
                    let on = fx.id != "echo" || sound.echo > 0.01
                    Button { open = fx.id } label: {
                        VStack(alignment: .leading, spacing: 10) {
                            HStack {
                                Text(fx.name).font(BoothFont.body(15, .semibold)).foregroundStyle(BoothColor.paper)
                                Spacer()
                                Circle().fill(on ? BoothColor.coral : BoothColor.line2).frame(width: 10, height: 10)
                            }
                            Text(fx.plugin).font(BoothFont.body(12)).foregroundStyle(Color(hex: 0xE4DCFF))
                            BoothSlider(value: binding(fx.id)) { studio.setVocal(sound, commit: false) }
                            HStack {
                                Text(fx.lo); Spacer(); Text(fx.hi)
                            }
                            .font(BoothFont.body(11)).foregroundStyle(BoothColor.haze)
                        }
                        .padding(14)
                        .frame(maxWidth: .infinity)
                        .background(RoundedRectangle(cornerRadius: 14).fill(open == fx.id ? BoothColor.lilacDeep : BoothColor.stage))
                        .overlay(RoundedRectangle(cornerRadius: 14).strokeBorder(open == fx.id ? BoothColor.lilac : .clear, lineWidth: 2))
                        .opacity(on ? 1 : 0.8)
                    }
                    .buttonStyle(.plain)
                    if fx.id != "space" { Image(systemName: "arrow.right").foregroundStyle(BoothColor.line2) }
                }
            }
            if let fx = chain.first(where: { $0.id == open }) {
                Card(fill: BoothColor.stage) {
                    HStack(alignment: .top, spacing: 20) {
                        VStack(alignment: .leading, spacing: 6) {
                            Eyebrow(text: "Advanced")
                            Text("\(fx.name) · \(fx.plugin)").font(BoothFont.body(15, .semibold))
                            Text(fx.about).font(BoothFont.body(13)).foregroundStyle(BoothColor.haze)
                        }
                        Spacer()
                        ForEach(details(fx.id), id: \.0) { d in
                            VStack(spacing: 4) {
                                Text(d.1).font(BoothFont.mono(14))
                                Text(d.0).font(BoothFont.body(11)).foregroundStyle(BoothColor.haze)
                            }
                            .frame(width: 84, height: 60)
                            .background(RoundedRectangle(cornerRadius: 10).fill(BoothColor.raised))
                        }
                    }
                }
            }
            HStack(alignment: .top, spacing: 12) {
                Image(systemName: "sparkle").foregroundStyle(BoothColor.lilac)
                VStack(alignment: .leading, spacing: 4) {
                    Text("Booth's tip").font(BoothFont.body(13, .semibold)).foregroundStyle(BoothColor.lilac)
                    Text(tip).font(BoothFont.body(13)).foregroundStyle(BoothColor.mist)
                }
            }
            .padding(14)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(RoundedRectangle(cornerRadius: 14).fill(BoothColor.lilacDeep))
            Spacer(minLength: 0)
            HStack {
                Text("Pitch correction needs the free x42 Autotune plugin; Booth adds it to this chain once Ardour finds it.")
                    .font(BoothFont.body(12)).foregroundStyle(BoothColor.haze)
                Spacer()
                Button("Done") { studio.setVocal(sound, commit: true); dismiss() }
                    .buttonStyle(PrimaryButton(color: BoothColor.lilac))
            }
        }
        .padding(28)
        .frame(width: 960, height: 640)
        .background(BoothColor.black)
        .onAppear { if let v = studio.song?.vocal { sound = v } }
    }

    private var tip: String {
        if sound.space > 0.6 { return "Lots of space can blur fast lyrics. Try a little echo instead to keep words clear." }
        if sound.smooth < 0.3 { return "Your quiet lines may get lost under the band. A bit more smoothness helps them sit forward." }
        if (studio.song?.arrangement.genre ?? .lofi) == .lofi { return "For lo-fi, a darker tone and a small room keep your voice close and intimate." }
        return "Start from a preset, then nudge one slider at a time and listen."
    }

    private func details(_ id: String) -> [(String, String)] {
        let p = Studio.parameters(for: sound)
        func v(_ plugin: Int, _ control: Int) -> Double { p.first { $0.plugin == plugin && $0.control == control }?.value ?? 0 }
        switch id {
        case "tone": return [("Low shelf", String(format: "%+.1f dB", v(0, 1))), ("Presence", String(format: "%+.1f dB", v(0, 3))), ("Air", String(format: "%+.1f dB", v(0, 15)))]
        case "smooth": return [("Threshold", String(format: "%.0f dB", v(1, 4))), ("Ratio", String(format: "%.1f:1", v(1, 3))), ("Makeup", String(format: "+%.1f dB", v(1, 5)))]
        case "echo": return [("Time", "1/4"), ("Feedback", String(format: "%.0f%%", v(2, 8))), ("Mix", String(format: "%.0f%%", v(2, 7)))]
        default: return [("Room", String(format: "%.2f", v(3, 5))), ("Blend", String(format: "%.0f%%", v(3, 4) * 100))]
        }
    }
}
