import AppKit
import SwiftUI

@main
struct BoothApp: App {
    @NSApplicationDelegateAdaptor(AppDelegate.self) var delegate
    @StateObject private var engine: Engine
    @StateObject private var studio: Studio
    @StateObject private var agent = BoothAgent()

    init() {
        BrandRenderer.runIfAsked()
        let e = Engine()
        _engine = StateObject(wrappedValue: e)
        _studio = StateObject(wrappedValue: Studio(engine: e))
        AppDelegate.engine = e
    }

    var body: some Scene {
        WindowGroup("Booth") {
            RootView()
                .environmentObject(engine)
                .environmentObject(studio)
                .environmentObject(agent)
                .frame(minWidth: 1180, minHeight: 760)
                .preferredColorScheme(.dark)
                .tint(BoothColor.lilac)
                .task {
                    await engine.refresh()
                    DevHooks.install(studio: studio)
                }
        }
        .windowStyle(.hiddenTitleBar)
        .defaultSize(width: 1280, height: 800)
        .commands {
            CommandGroup(after: .newItem) {
                Button("Open in Ardour") { studio.openInArdour() }
                    .keyboardShortcut("o", modifiers: [.command, .shift])
            }
        }

        Settings {
            SettingsView().environmentObject(engine).environmentObject(studio).preferredColorScheme(.dark)
        }
    }
}

final class AppDelegate: NSObject, NSApplicationDelegate {
    static var engine: Engine?
    func applicationDidFinishLaunching(_ notification: Notification) {
        NSApp.setActivationPolicy(.regular)
        NSApp.activate(ignoringOtherApps: true)
    }
    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { true }
    func applicationWillTerminate(_ notification: Notification) {
        MainActor.assumeIsolated { AppDelegate.engine?.shutdownIfLaunched() }
    }
}

struct RootView: View {
    @EnvironmentObject var studio: Studio
    var body: some View {
        ZStack {
            BoothColor.black.ignoresSafeArea()
            switch studio.screen {
            case .start: StartView()
            case .soundcheck: SoundCheckView()
            case .record: RecordView()
            case .studio: StudioView()
            case .guide: GuideView()
            case .jam: JamView()
            }
        }
        .foregroundStyle(BoothColor.paper)
        .overlay(alignment: .bottom) {
            if studio.screen == .start, let busy = studio.busy {
                Toast(text: busy, spinning: true)
            } else if studio.screen == .start, let e = studio.error {
                Toast(text: e, spinning: false).onTapGesture { studio.error = nil }
            }
        }
    }
}

struct Toast: View {
    var text: String
    var spinning: Bool
    var body: some View {
        HStack(spacing: 10) {
            if spinning { ProgressView().controlSize(.small) }
            Text(text).font(BoothFont.body(14)).foregroundStyle(spinning ? BoothColor.lilac : BoothColor.coral)
        }
        .padding(.horizontal, 18).frame(minHeight: 44)
        .background(Capsule().fill(BoothColor.stage))
        .overlay(Capsule().strokeBorder(BoothColor.line2))
        .padding(.bottom, 24)
    }
}

struct SettingsView: View {
    @EnvironmentObject var engine: Engine
    @EnvironmentObject var studio: Studio
    @AppStorage("budgetMonthlyK") private var budgetK = 300
    @AppStorage("budgetConfirmK") private var confirmK = 40
    @AppStorage("budgetHardStop") private var hardStop = true
    @AppStorage("askEffort") private var effort = "medium"
    @AppStorage("askDeepEdits") private var deepEdits = false
    @State private var clearing = false
    @State private var key = Keychain.read() ?? ""
    @State private var root = ""
    @AppStorage("showArdour") private var showArdour = false
    @AppStorage("renderPreviews") private var renderPreviews = true

    var body: some View {
        Form {
            SwiftUI.Section("Ask Booth (Claude)") {
                SecureField("Anthropic API key", text: $key)
                    .onSubmit { Keychain.write(key) }
                Text("Stored in your login keychain. Booth also reads ANTHROPIC_API_KEY. Ask Booth uses \(BoothAgent.model).")
                    .font(.caption).foregroundStyle(.secondary)
                Button("Save key") { Keychain.write(key) }
            }
            SwiftUI.Section("Ask Booth · token budget") {
                Stepper("Monthly budget: \(budgetK == 0 ? "no limit" : "\(budgetK)k tokens")", value: $budgetK, in: 0...10_000, step: 50)
                Stepper("Ask first above: \(confirmK)k tokens per ask", value: $confirmK, in: 5...500, step: 5)
                Toggle("Stop sending when the monthly budget is used up", isOn: $hardStop)
                Picker("How hard Claude thinks", selection: $effort) {
                    Text("Light (cheapest)").tag("low")
                    Text("Normal").tag("medium")
                    Text("Thorough (uses more)").tag("high")
                }
                Toggle("Let Ask Booth make detailed edits in Ardour (uses more tokens)", isOn: $deepEdits)
                Text(usageLine).font(.caption).foregroundStyle(.secondary)
                Text("Simple asks (play, undo, louder drums, mute bass, what key?) never use tokens. Booth also asks before it re-sends the same request, redoes something, or sends an unusually big ask. Prices: \(priceLine).")
                    .font(.caption).foregroundStyle(.secondary)
                Button("Clear usage history…") { clearing = true }
                    .confirmationDialog("Clear the AI usage history?", isPresented: $clearing) {
                        Button("Clear history", role: .destructive) {
                            studio.usage = UsageLedger()
                            studio.usage.save()
                        }
                    } message: {
                        Text("The monthly meter starts again from zero. Your songs don't change.")
                    }
            }
            SwiftUI.Section("Studio engine") {
                TextField("Ardour build folder", text: $root)
                    .onSubmit { engine.ardourRoot = URL(fileURLWithPath: (root as NSString).expandingTildeInPath) }
                Text(engine.ardourBuildFound ? "Found gtk2_ardour/ardev" : "No Ardour build here (needs gtk2_ardour/ardev)")
                    .font(.caption).foregroundStyle(engine.ardourBuildFound ? Color.secondary : Color.red)
                Toggle("Keep Ardour's window visible", isOn: $showArdour)
                Toggle("Render a preview for every version (for Compare)", isOn: $renderPreviews)
                Text("Songs are saved in \(Library.root.path)").font(.caption).foregroundStyle(.secondary)
            }
        }
        .formStyle(.grouped)
        .frame(width: 520)
        .padding()
        .onAppear { root = engine.ardourRoot.path }
    }

    private var usageLine: String {
        let m = studio.usage.month()
        let cost = Pricing.money(studio.usage.monthCost())
        return "This month: \(TokenUse.short(m.total)) tokens in \(studio.usage.monthAsks()) asks\(cost.isEmpty ? "" : " · about \(cost)")."
    }

    private var priceLine: String {
        guard let p = Pricing.price(BoothAgent.model) else { return "see anthropic.com/pricing" }
        return "\(BoothAgent.model) costs $\(fmt(p.input)) per million tokens in and $\(fmt(p.output)) out"
    }

    private func fmt(_ d: Double) -> String { d == d.rounded() ? String(Int(d)) : String(format: "%.2f", d) }
}
