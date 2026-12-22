import Foundation
import SwiftUI

/// Ask Booth's local AI as the Settings window and the Ask box see it: the models found on this Mac, the recommended
/// downloads for this Mac, download and test progress, and the runner Booth started.
@MainActor
final class LocalAIStore: ObservableObject {
    static let shared = LocalAIStore()

    @Published var models: [LocalModel] = []
    @Published var offers: [ModelOffer] = []
    @Published var machineText = ""
    @Published var note: String?
    @Published var detecting = false
    @Published var downloading = false
    @Published var downloadText: String?
    @Published var downloadFraction: Double = -1
    @Published var testing = false
    let runtime = LocalRuntime()
    private var downloadTask: Task<Void, Never>?

    // "cloud" (Claude) or "local" (a model on this Mac), and the picked local model.
    static var isLocal: Bool { UserDefaults.standard.string(forKey: "aiMode") == "local" }
    static var pickedId: String? { UserDefaults.standard.string(forKey: "localModelId") }
    static var pickedLabel: String? { UserDefaults.standard.string(forKey: "localModelLabel") }
    static var pickedName: String { pickedLabel?.components(separatedBy: " · ").first ?? "a local model" }

    func pick(_ m: LocalModel) {
        UserDefaults.standard.set(m.id, forKey: "localModelId")
        UserDefaults.standard.set(m.label, forKey: "localModelLabel")
        objectWillChange.send()
    }

    func detect() async {
        detecting = true
        note = "Looking for AI models on this Mac…"
        let found = await LocalAI.detect()
        models = found
        if let id = Self.pickedId, found.contains(where: { $0.id == id }) {
            // keep the pick
        } else if let first = found.first(where: { $0.running }) ?? found.first {
            pick(first)
        }
        refreshOffers()
        note = found.isEmpty
            ? "No models on this Mac yet. Pick one under Recommended for this Mac and press Download."
            : "Found \(found.count) model\(found.count == 1 ? "" : "s"). Local AI is free and private; it plans Booth's own steps, so it can't make the finer Ardour edits Claude can."
        detecting = false
    }

    func refreshOffers() {
        let m = Machine.current()
        machineText = m.summary
        offers = LocalCatalog.offers(m, installed: models)
    }

    /// The picked model as it is now: re-detects, because a server may have started or stopped since Settings.
    func pickedModel() async throws -> LocalModel {
        guard let id = Self.pickedId else { throw MCPError(message: "Pick a model on this Mac in Booth › Settings, or switch Ask Booth to Claude.") }
        let found = await LocalAI.detect()
        models = found
        if let m = found.first(where: { $0.id == id }) { return m }
        if let l = Self.pickedLabel, let m = found.first(where: { l.hasPrefix($0.name + ($0.quant.map { " " + $0 } ?? "") + " · ") }) { return m }
        throw MCPError(message: "Booth can't find \(Self.pickedLabel ?? "the local model") any more. Pick another in Settings.")
    }

    /// Download with Ollama when it's installed, else the GGUF file plus llama.cpp; then pick the model and test it.
    func download(_ offer: ModelOffer) {
        guard !downloading else { return }
        guard offer.fits || offer.installed else {
            downloadText = "\(offer.why) Pick a smaller model."
            return
        }
        downloading = true
        downloadTask = Task {
            let progress: LocalCatalog.ProgressFn = { [weak self] text, fraction in
                self?.downloadText = text
                self?.downloadFraction = fraction
            }
            do {
                if !offer.installed {
                    if try await runtime.startOllama(status: { [weak self] in self?.downloadText = $0 }) {
                        try await LocalCatalog.pullWithOllama(offer.model, progress: progress)
                    } else {
                        _ = try await LocalCatalog.downloadGguf(offer.model, progress: progress)
                        _ = try await LocalCatalog.ensureLlamaServer(progress: progress)
                    }
                }
                await detect()
                let c = offer.model
                if let m = models.first(where: { $0.serveName.lowercased() == c.ollamaTag })
                    ?? models.first(where: { ($0.path.map { ($0 as NSString).lastPathComponent.lowercased() }) == c.ggufFile.lowercased() }) {
                    pick(m)
                    UserDefaults.standard.set("local", forKey: "aiMode")
                    downloadText = "\(c.name) is ready."
                    await test(m)
                } else {
                    downloadText = "\(c.name) downloaded, but Booth can't see it yet. Press Look again."
                }
            } catch is CancellationError {
                downloadText = "Download stopped."
            } catch let e as URLError where e.code == .cancelled {
                downloadText = "Download stopped."
            } catch {
                downloadText = error.localizedDescription
            }
            downloading = false
            downloadFraction = -1
            refreshOffers()
        }
    }

    func cancelDownload() { downloadTask?.cancel() }

    /// Try a model with a sample ask, without touching any song.
    func test(_ m: LocalModel) async {
        guard !testing else { return }
        testing = true
        defer { testing = false }
        note = "Testing \(m.name): \"\(LocalPlanner.testAsk)\" (the first run loads the model, so it can take a minute)…"
        do {
            let (endpoint, model) = try await runtime.ensure(m) { [weak self] in self?.note = $0 + "…" }
            let r = try await LocalPlanner.test(endpoint: endpoint, model: model)
            note = r.ok ? String(format: "✓ %@ works (%.1f s). %@", m.name, r.seconds, r.summary)
                        : String(format: "✗ %@ answered in %.1f s but not in a way Booth can use. %@ Try a bigger model.", m.name, r.seconds, r.summary)
        } catch {
            note = error.localizedDescription
        }
    }
}
