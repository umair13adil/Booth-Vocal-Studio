import SwiftUI

/// Booth's brand: dark like a studio at night. Coral is the tally light ("recording" / "make it"),
/// lilac always marks what Booth's AI is doing.
enum BoothColor {
    static let black = Color(hex: 0x141216)      // ground
    static let stage = Color(hex: 0x1E1B22)      // surfaces
    static let panel = Color(hex: 0x1A171D)
    static let raised = Color(hex: 0x25212A)
    static let line = Color(hex: 0x2E2934)
    static let line2 = Color(hex: 0x3A3440)
    static let paper = Color(hex: 0xF4F1EC)      // text
    static let coral = Color(hex: 0xFF6A3D)      // record, go
    static let lilac = Color(hex: 0xB9A8FF)      // Booth's AI
    static let lilacDeep = Color(hex: 0x2A2436)
    static let haze = Color(hex: 0x9A93A3)       // secondary
    static let mist = Color(hex: 0xC9C3D1)
    static let blue = Color(hex: 0x7FB2FF)
    static let mint = Color(hex: 0x7EE0A8)

    static func lane(_ role: LaneRole) -> Color {
        switch role {
        case .vocal: return coral
        case .keys: return lilac
        case .bass: return blue
        case .drums: return mist
        case .pad: return mint
        case .click: return haze
        case .backing: return Color(hex: 0xE8C27A)
        }
    }
}

extension Color {
    init(hex: UInt32) {
        self.init(.sRGB, red: Double((hex >> 16) & 0xFF) / 255, green: Double((hex >> 8) & 0xFF) / 255,
                  blue: Double(hex & 0xFF) / 255, opacity: 1)
    }
}

enum BoothFont {
    /// Song titles and headings (brand: Bricolage Grotesque; falls back to SF Pro Rounded when not installed).
    static func display(_ size: CGFloat, _ weight: Font.Weight = .bold) -> Font {
        if NSFont(name: "BricolageGrotesque-Bold", size: size) != nil { return .custom("BricolageGrotesque-Bold", size: size) }
        return .system(size: size, weight: weight, design: .rounded)
    }
    static func body(_ size: CGFloat = 14, _ weight: Font.Weight = .regular) -> Font {
        if NSFont(name: "Inter", size: size) != nil { return .custom("Inter", size: size).weight(weight) }
        return .system(size: size, weight: weight)
    }
    /// Tempo, key, time.
    static func mono(_ size: CGFloat = 13) -> Font {
        if NSFont(name: "JetBrainsMono-Medium", size: size) != nil { return .custom("JetBrainsMono-Medium", size: size) }
        return .system(size: size, weight: .medium, design: .monospaced)
    }
}

// MARK: - Reusable pieces

struct Pill: ButtonStyle {
    var fill: Color = BoothColor.stage
    var text: Color = BoothColor.paper
    var stroke: Color? = BoothColor.line2
    var height: CGFloat = 40
    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(BoothFont.body(13, .medium))
            .foregroundStyle(text)
            .padding(.horizontal, 14)
            .frame(minHeight: height)
            .background(Capsule().fill(fill.opacity(configuration.isPressed ? 0.8 : 1)))
            .overlay(Capsule().strokeBorder(stroke ?? .clear, lineWidth: 1))
            .contentShape(Capsule())
    }
}

struct PrimaryButton: ButtonStyle {
    var color: Color = BoothColor.coral
    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(BoothFont.body(15, .semibold))
            .foregroundStyle(BoothColor.black)
            .padding(.horizontal, 22)
            .frame(minHeight: 48)
            .background(Capsule().fill(color.opacity(configuration.isPressed ? 0.85 : 1)))
            .contentShape(Capsule())
    }
}

struct Card<Content: View>: View {
    var fill: Color = BoothColor.panel
    var radius: CGFloat = 18
    @ViewBuilder var content: Content
    var body: some View {
        content
            .padding(16)
            .background(RoundedRectangle(cornerRadius: radius).fill(fill))
            .overlay(RoundedRectangle(cornerRadius: radius).strokeBorder(BoothColor.line, lineWidth: 1))
    }
}

struct Eyebrow: View {
    var text: String
    var color: Color = BoothColor.haze
    var body: some View {
        Text(text.uppercased()).font(BoothFont.body(11, .semibold)).tracking(1.2).foregroundStyle(color)
    }
}

/// A slim slider drawn in Booth's style (drawn shapes, so it also renders in screenshots).
struct BoothSlider: View {
    @Binding var value: Double      // 0...1
    var tint: Color = BoothColor.lilac
    var onCommit: () -> Void = {}
    var body: some View {
        GeometryReader { geo in
            let w = geo.size.width
            ZStack(alignment: .leading) {
                Capsule().fill(BoothColor.line2).frame(height: 4)
                Capsule().fill(tint).frame(width: max(4, w * value), height: 4)
                Circle().fill(BoothColor.paper).frame(width: 16, height: 16)
                    .offset(x: max(0, min(w - 16, w * value - 8)))
            }
            .frame(maxHeight: .infinity)
            .contentShape(Rectangle())
            .gesture(DragGesture(minimumDistance: 0)
                .onChanged { g in value = max(0, min(1, g.location.x / max(w, 1))) }
                .onEnded { _ in onCommit() })
        }
        .frame(height: 24)
    }
}

struct Toggle2: View {
    var on: Bool
    var action: () -> Void
    var body: some View {
        Button(action: action) {
            ZStack(alignment: on ? .trailing : .leading) {
                Capsule().fill(on ? BoothColor.coral : BoothColor.line2).frame(width: 40, height: 24)
                Circle().fill(BoothColor.black).frame(width: 18, height: 18).padding(3)
            }
        }
        .buttonStyle(.plain)
        .accessibilityLabel(on ? "On" : "Off")
    }
}

/// The Booth mark: a coral tally dot inside a rounded booth window, with a lilac sound wave.
struct BoothMark: View {
    var size: CGFloat = 28
    var body: some View {
        ZStack {
            RoundedRectangle(cornerRadius: size * 0.28).fill(BoothColor.stage)
            RoundedRectangle(cornerRadius: size * 0.28).strokeBorder(BoothColor.line2, lineWidth: max(1, size * 0.04))
            HStack(spacing: size * 0.07) {
                ForEach([0.32, 0.6, 0.42], id: \.self) { h in
                    Capsule().fill(BoothColor.lilac).frame(width: size * 0.08, height: size * h)
                }
            }
            .offset(x: -size * 0.1)
            Circle().fill(BoothColor.coral).frame(width: size * 0.22, height: size * 0.22)
                .offset(x: size * 0.23, y: -size * 0.23)
        }
        .frame(width: size, height: size)
    }
}

func timeString(_ s: Double) -> String {
    let t = max(0, Int(s.rounded(.down)))
    return String(format: "%d:%02d", t / 60, t % 60)
}
