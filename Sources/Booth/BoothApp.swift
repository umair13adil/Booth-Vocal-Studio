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
        MainActor.assumeIsolated {
            AppDelegate.engine?.shutdownIfLaunched()
            LocalAIStore.shared.runtime.shutdown()
        }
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
    @AppStorage("aiMode") private var aiMode = "cloud"
    @State private var clearing = false
    @State private var key = Keychain.read() ?? ""
    @State private var root = ""
    @AppStorage("showArdour") private var showArdour = false
    @AppStorage("renderPreviews") private var renderPreviews = true

    var body: some View {
        Form {
            SwiftUI.Section("Ask Booth · where the AI runs") {
                Picker("Ask Booth runs", selection: $aiMode) {
                    Text("On this Mac · free").tag("local")
                    Text("Claude (cloud)").tag("cloud")
                }
                .pickerStyle(.segmented)
                if aiMode == "local" {
                    LocalAISettings()
                } else {
                    SecureField("Anthropic API key", text: $key)
                        .onSubmit { Keychain.write(key) }
                    Text("Stored in your login keychain. Booth also reads ANTHROPIC_API_KEY. Ask Booth uses \(BoothAgent.model).")
                        .font(.caption).foregroundStyle(.secondary)
                    Button("Save key") { Keychain.write(key) }
                }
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
        .frame(width: 600)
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

/// Settings for Ask Booth on this Mac: the models found here, a test, and recommended models to download.
struct LocalAISettings: View {
    @ObservedObject private var store = LocalAIStore.shared
    @AppStorage("localModelId") private var pickedId = ""
    @State private var offerName = ""

    private var offer: ModelOffer? { store.offers.first { $0.model.name == offerName } }

    var body: some View {
        Picker("Model", selection: Binding(get: { pickedId }, set: { id in
            if let m = store.models.first(where: { $0.id == id }) { store.pick(m) }
        })) {
            if store.models.isEmpty || !store.models.contains(where: { $0.id == pickedId }) { Text(store.models.isEmpty ? "None found yet" : "Pick a model").tag(pickedId) }
            ForEach(store.models) { m in Text(m.label).tag(m.id) }
        }
        HStack {
            Button("Test") {
                if let m = store.models.first(where: { $0.id == pickedId }) { Task { await store.test(m) } }
            }
            .disabled(store.testing || !store.models.contains(where: { $0.id == pickedId }))
            Button("Look again") { Task { await store.detect() } }.disabled(store.detecting)
            if store.testing || store.detecting { ProgressView().controlSize(.small) }
        }
        if let n = store.note { Text(n).font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true) }

        Text("Recommended for this Mac").font(.headline).padding(.top, 6)
        Text(store.machineText).font(.caption).foregroundStyle(.secondary)
        Picker("Download", selection: $offerName) {
            ForEach(store.offers) { o in Text(o.label).tag(o.model.name) }
        }
        if let o = offer, !(o.model.blurb + o.why).isEmpty {
            Text("\(o.model.name): \(o.model.blurb). \(o.why)").font(.caption).foregroundStyle(.secondary)
        }
        HStack {
            if store.downloading {
                Button("Stop") { store.cancelDownload() }
                if store.downloadFraction >= 0 { ProgressView(value: store.downloadFraction).frame(maxWidth: 200) } else { ProgressView().controlSize(.small) }
            } else {
                Button(offer?.installed == true ? "Use and test" : "Download and test") { if let o = offer { store.download(o) } }
                    .disabled(offer == nil)
            }
        }
        if let t = store.downloadText { Text(t).font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true) }
        Text("Booth looks for Ollama, LM Studio, llama.cpp and Jan, and for models they downloaded. Downloads go through Ollama when it's installed; otherwise Booth downloads the model and llama.cpp itself. If the app that runs a model isn't open, Booth starts it and stops it when Booth quits. Nothing you ask leaves this Mac. To check: Booth refuses to send a local ask anywhere but 127.0.0.1, and the Studio screen counts cloud AI calls (it stays at 0). Activity Monitor › Network, or `lsof -i -P | grep Booth` in Terminal, shows Booth only talking to 127.0.0.1. Or turn Wi-Fi off and ask: local AI still works.")
            .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            .task {
                if store.models.isEmpty && !store.detecting { await store.detect() } else { store.refreshOffers() }
                if offerName.isEmpty { offerName = store.offers.first(where: { $0.recommended })?.model.name ?? store.offers.first?.model.name ?? "" }
            }
            .onChange(of: store.offers) { _, offers in
                if offerName.isEmpty { offerName = offers.first(where: { $0.recommended })?.model.name ?? "" }
            }
    }
}
