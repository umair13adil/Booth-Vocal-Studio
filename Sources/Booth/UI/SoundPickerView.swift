import SwiftUI

struct SoundPickerView: View {
    @EnvironmentObject var studio: Studio
    @Environment(\.dismiss) var dismiss
    var role: LaneRole

    @State private var kit: DrumKit = .dusty
    @State private var style: DrumStyle = .lazy
    @State private var swing = 0.6
    @State private var feel = 0.7
    @State private var fills = 0.3
    @State private var instruments: [[String: Any]] = []
    @State private var pickedPlugin: String?

    var body: some View {
        VStack(alignment: .leading, spacing: 18) {
            HStack {
                VStack(alignment: .leading, spacing: 4) {
                    Text(studio.song?.title ?? "").font(BoothFont.body(13)).foregroundStyle(BoothColor.haze)
                    Text(role == .drums ? "Drum sound" : "\(role.title) sound").font(BoothFont.display(30))
                    Text(role == .drums ? "Tap a kit to hear it on your chorus. Nothing changes until you pick."
                                        : "Instruments Ardour found on this Mac. Pick one to swap it in.")
                        .font(BoothFont.body(14)).foregroundStyle(BoothColor.haze)
                }
                Spacer()
                Button { dismiss() } label: { Image(systemName: "xmark") }.buttonStyle(.plain).foregroundStyle(BoothColor.haze)
            }
            if role == .drums { drums } else { synths }
            HStack {
                Text("From the instruments Ardour found on this Mac.").font(BoothFont.body(12)).foregroundStyle(BoothColor.haze)
                Link("Get more free instruments", destination: URL(string: "https://lsp-plug.in/")!).font(BoothFont.body(12))
                Spacer()
                Button("Cancel") { Task { await studio.stop() }; dismiss() }.buttonStyle(Pill(fill: .clear, height: 44))
                Button(useLabel) { use() }.buttonStyle(PrimaryButton(color: BoothColor.lilac))
            }
        }
        .padding(28)
        .frame(width: 860, height: role == .drums ? 640 : 520)
        .background(BoothColor.black)
        .onAppear {
            if let a = studio.song?.arrangement {
                kit = a.kit; style = a.drumStyle; swing = a.swing; feel = a.feel; fills = a.fills
            }
            if role != .drums { Task { instruments = await studio.instruments() } }
        }
    }

    private var useLabel: String {
        if role == .drums { return "Use \(kit.name)" }
        let name = instruments.first { ($0["pluginId"] as? String) == pickedPlugin }?["name"] as? String
        return name.map { "Use \($0)" } ?? "Use this sound"
    }

    private func use() {
        Task { await studio.stop() }
        if role == .drums {
            studio.applyDrums(kit: kit, style: style, swing: swing, feel: feel, fills: fills)
        } else if let p = pickedPlugin,
                  let name = instruments.first(where: { ($0["pluginId"] as? String) == p })?["name"] as? String {
            studio.swapInstrument(role, pluginId: p, name: name)
        }
        dismiss()
    }

    private var drums: some View {
        VStack(alignment: .leading, spacing: 16) {
            LazyVGrid(columns: Array(repeating: GridItem(.flexible(), spacing: 12), count: 4), spacing: 12) {
                ForEach(DrumKit.allCases) { k in
                    Button {
                        kit = k
                        studio.audition(k)
                    } label: {
                        VStack(alignment: .leading, spacing: 8) {
                            HStack {
                                Text(k == studio.song?.arrangement.kit ? "NOW" : k.tag).font(BoothFont.body(10, .semibold)).tracking(1)
                                    .padding(.horizontal, 7).frame(height: 20)
                                    .background(Capsule().fill(BoothColor.line2)).foregroundStyle(BoothColor.mist)
                                Spacer()
                                Image(systemName: "play.fill").font(.system(size: 11)).foregroundStyle(BoothColor.lilac)
                            }
                            Text(k.name).font(BoothFont.body(15, .semibold)).foregroundStyle(BoothColor.paper)
                            Text("Booth Drums (Lua, built in)").font(BoothFont.body(12)).foregroundStyle(BoothColor.haze)
                        }
                        .padding(14)
                        .frame(maxWidth: .infinity, minHeight: 110, alignment: .topLeading)
                        .background(RoundedRectangle(cornerRadius: 14).fill(kit == k ? BoothColor.lilacDeep : BoothColor.raised))
                        .overlay(RoundedRectangle(cornerRadius: 14).strokeBorder(kit == k ? BoothColor.lilac : .clear, lineWidth: 2))
                    }
                    .buttonStyle(.plain)
                }
            }
            Card(fill: BoothColor.stage) {
                VStack(alignment: .leading, spacing: 14) {
                    Eyebrow(text: "Advanced · shape how the drummer plays")
                    HStack(spacing: 8) {
                        Text("Pattern").font(BoothFont.body(13)).frame(width: 70, alignment: .leading)
                        ForEach(DrumStyle.allCases) { s in
                            Button(s.rawValue) { style = s }
                                .buttonStyle(Pill(fill: style == s ? BoothColor.paper : .clear, text: style == s ? BoothColor.black : BoothColor.paper,
                                                  stroke: style == s ? nil : BoothColor.line2, height: 32))
                        }
                    }
                    macro("Swing", "Tight", "Loose", $swing)
                    macro("Feel", "Robot", "Human", $feel)
                    macro("Fills", "None", "Lots", $fills)
                }
            }
        }
    }

    private func macro(_ name: String, _ lo: String, _ hi: String, _ v: Binding<Double>) -> some View {
        HStack(spacing: 12) {
            Text(name).font(BoothFont.body(13)).frame(width: 70, alignment: .leading)
            Text(lo).font(BoothFont.body(12)).foregroundStyle(BoothColor.haze).frame(width: 44, alignment: .trailing)
            BoothSlider(value: v)
            Text(hi).font(BoothFont.body(12)).foregroundStyle(BoothColor.haze).frame(width: 44, alignment: .leading)
        }
    }

    private var synths: some View {
        ScrollView {
            LazyVGrid(columns: Array(repeating: GridItem(.flexible(), spacing: 12), count: 3), spacing: 12) {
                ForEach(instruments.indices, id: \.self) { i in
                    let p = instruments[i]
                    let id = p["pluginId"] as? String ?? ""
                    let current = studio.song?.lane(role)?.pluginId == id
                    Button { pickedPlugin = id } label: {
                        VStack(alignment: .leading, spacing: 6) {
                            if current { Text("NOW").font(BoothFont.body(10, .semibold)).foregroundStyle(BoothColor.lilac) }
                            Text(p["name"] as? String ?? "").font(BoothFont.body(15, .semibold)).foregroundStyle(BoothColor.paper)
                            Text("\(p["creator"] as? String ?? "") · \(p["typeLabel"] as? String ?? "")")
                                .font(BoothFont.body(12)).foregroundStyle(BoothColor.haze)
                        }
                        .padding(14)
                        .frame(maxWidth: .infinity, minHeight: 84, alignment: .topLeading)
                        .background(RoundedRectangle(cornerRadius: 14).fill(pickedPlugin == id ? BoothColor.lilacDeep : BoothColor.raised))
                        .overlay(RoundedRectangle(cornerRadius: 14).strokeBorder(pickedPlugin == id ? BoothColor.lilac : .clear, lineWidth: 2))
                    }
                    .buttonStyle(.plain)
                }
            }
        }
    }
}
