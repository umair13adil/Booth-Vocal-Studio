import Foundation

// Ask Booth on this Mac: find AI models that are already here (Ollama, LM Studio, llama.cpp, Jan, the Hugging Face
// cache), recommend models to download for this Mac's memory, download them, and start what runs them.
// Same rules as windows/src/Booth.Core/Agent/LocalAI.cs and LocalCatalog.cs, and the same approach as Tidy.

/// A model on this Mac that Ask Booth can use for free. `endpoint` is set while a local server is serving it
/// (OpenAI-compatible base URL); `path` is the GGUF file when Booth found the file itself.
struct LocalModel: Identifiable, Hashable {
    var id: String
    var name: String
    var quant: String?
    var sizeBytes: Int64
    var source: String
    var path: String?
    var endpoint: String?
    var serveName: String

    var running: Bool { endpoint != nil }
    var label: String {
        let size = sizeBytes > 0 ? String(format: " · %.1f GB", Double(sizeBytes) / 1e9) : ""
        return "\(name)\(quant.map { " " + $0 } ?? "") · \(source)\(size)\(running ? " · running" : "")"
    }
}

enum LocalAI {
    // Not Jan's server: it can also list cloud models it forwards to OpenAI and others. Jan's downloaded files are still found on disk.
    static let servers: [(source: String, port: Int)] = [("Ollama", 11434), ("LM Studio", 1234), ("llama.cpp server", 8080)]
    static let ollamaURL = "http://127.0.0.1:11434"

    static var home: URL { FileManager.default.homeDirectoryForCurrentUser }

    /// Everything Booth can use: running servers first, then files on disk.
    static func detect() async -> [LocalModel] {
        async let running = runningModels()
        let disk = await Task.detached { onDisk(searchLocations(), ollamaDir: ollamaModelsDir()) }.value
        return merge(await running, disk)
    }

    /// Running servers win; when LM Studio's server is up it lists every model LM Studio has, so its files aren't listed again.
    static func merge(_ running: [LocalModel], _ disk: [LocalModel]) -> [LocalModel] {
        let ids = Set(running.map { $0.id.lowercased() })
        let lmUp = running.contains { $0.source == "LM Studio" }
        return running + disk.filter { !ids.contains($0.id.lowercased()) && !(lmUp && $0.source == "LM Studio") }
    }

    static func runningModels() async -> [LocalModel] {
        await withTaskGroup(of: [LocalModel].self) { group in
            for s in servers {
                group.addTask {
                    let base = "http://127.0.0.1:\(s.port)"
                    if s.source == "Ollama" {
                        guard let j = await getJSON(base + "/api/tags") else { return [] }
                        return ollamaTags(j, endpoint: base + "/v1")
                    }
                    guard let j = await getJSON(base + "/v1/models") else { return [] }
                    return serverModels(j, source: s.source, endpoint: base + "/v1")
                }
            }
            var all: [LocalModel] = []
            for await list in group { all += list }
            // Stable order: the servers' order above.
            return all.sorted { a, b in
                (servers.firstIndex { $0.source == a.source } ?? 9, a.name) < (servers.firstIndex { $0.source == b.source } ?? 9, b.name)
            }
        }
    }

    static func getJSON(_ url: String, timeout: TimeInterval = 2) async -> [String: Any]? {
        guard let u = URL(string: url) else { return nil }
        var req = URLRequest(url: u)
        req.timeoutInterval = timeout
        guard let (data, resp) = try? await URLSession.shared.data(for: req), (resp as? HTTPURLResponse)?.statusCode == 200 else { return nil }
        return try? JSONSerialization.jsonObject(with: data) as? [String: Any]
    }

    /// Ollama's /api/tags: { models: [ { name: "llama3.2:3b", size: 2019393189 } ] }
    static func ollamaTags(_ j: [String: Any], endpoint: String) -> [LocalModel] {
        ((j["models"] as? [[String: Any]]) ?? []).compactMap { m in
            guard let name = (m["name"] as? String) ?? (m["model"] as? String), usable(name), !isOllamaCloud(m) else { return nil }
            return LocalModel(id: "ollama:" + name, name: name, quant: nil, sizeBytes: (m["size"] as? NSNumber)?.int64Value ?? 0,
                              source: "Ollama", path: nil, endpoint: endpoint, serveName: name)
        }
    }

    /// Ollama can also list cloud models ("gpt-oss:120b-cloud") that it runs on ollama.com, not here. Booth never offers those.
    static func isOllamaCloud(_ m: [String: Any]) -> Bool {
        let name = ((m["name"] as? String) ?? (m["model"] as? String) ?? "").lowercased()
        return isCloudTag(name) || m["remote_host"] != nil || m["remote_model"] != nil
    }

    static func isCloudTag(_ tag: String) -> Bool {
        let t = tag.lowercased()
        return t.hasSuffix("-cloud") || t.hasSuffix(":cloud") || t.contains("-cloud:")
    }

    /// OpenAI-style /v1/models: { data: [ { id: "qwen3-4b" } ] }
    static func serverModels(_ j: [String: Any], source: String, endpoint: String) -> [LocalModel] {
        ((j["data"] as? [[String: Any]]) ?? []).compactMap { m in
            guard let id = m["id"] as? String, usable(id) else { return nil }
            let d = describe((id as NSString).lastPathComponent)
            return LocalModel(id: "\(source):\(id)", name: d.name, quant: d.quant, sizeBytes: 0, source: source, path: nil, endpoint: endpoint, serveName: id)
        }
    }

    /// Vision projectors, embedding and reranking models can't plan anything.
    static func usable(_ name: String) -> Bool {
        let l = name.lowercased()
        return !["mmproj", "embed", "rerank", "whisper"].contains { l.contains($0) }
    }

    // MARK: - Files on disk

    static func ollamaModelsDir() -> URL {
        if let d = ProcessInfo.processInfo.environment["OLLAMA_MODELS"], !d.isEmpty { return URL(fileURLWithPath: d) }
        return home.appendingPathComponent(".ollama/models")
    }

    static func searchLocations() -> [(label: String, dir: URL, depth: Int)] {
        let env = ProcessInfo.processInfo.environment
        var out: [(label: String, dir: URL, depth: Int)] = []
        if let lc = env["LLAMA_CACHE"], !lc.isEmpty { out.append(("llama.cpp cache", URL(fileURLWithPath: lc), 2)) }
        out.append(("llama.cpp cache", home.appendingPathComponent("Library/Caches/llama.cpp"), 2))
        out.append(("llama.cpp cache", home.appendingPathComponent(".cache/llama.cpp"), 2))
        let hf = env["HF_HUB_CACHE"].map { URL(fileURLWithPath: $0) }
            ?? env["HF_HOME"].map { URL(fileURLWithPath: $0).appendingPathComponent("hub") }
            ?? home.appendingPathComponent(".cache/huggingface/hub")
        out.append(("Hugging Face cache", hf, 5))
        out.append(("LM Studio", home.appendingPathComponent(".lmstudio/models"), 4))
        out.append(("LM Studio", home.appendingPathComponent(".cache/lm-studio/models"), 4))
        out.append(("Jan", home.appendingPathComponent("jan/models"), 4))
        out.append(("Jan", home.appendingPathComponent("Library/Application Support/Jan/data/models"), 4))
        out.append(("Booth", LocalCatalog.modelsDir, 1))
        return out
    }

    /// GGUF model files in `locations`, plus models pulled with Ollama. Bigger (usually better) first.
    static func onDisk(_ locations: [(label: String, dir: URL, depth: Int)], ollamaDir: URL) -> [LocalModel] {
        var seen = Set<String>()
        var found: [LocalModel] = []
        for (label, dir, depth) in locations {
            var files: [URL] = []
            walkGguf(dir, depth: depth, into: &files)
            for f in files {
                let file = f.lastPathComponent
                guard usable(file), isGguf(f), seen.insert(f.resolvingSymlinksInPath().path).inserted else { continue }
                let d = describe(file)
                found.append(LocalModel(id: f.path, name: d.name, quant: d.quant, sizeBytes: size(f), source: label, path: f.path, endpoint: nil, serveName: d.name))
            }
        }
        for (tag, blob) in ollamaManifests(ollamaDir) {
            guard usable(tag), !isCloudTag(tag), FileManager.default.fileExists(atPath: blob.path), seen.insert(blob.resolvingSymlinksInPath().path).inserted else { continue }
            found.append(LocalModel(id: "ollama:" + tag, name: tag, quant: nil, sizeBytes: size(blob), source: "Ollama", path: blob.path, endpoint: nil, serveName: tag))
        }
        return found.sorted { $0.sizeBytes > $1.sizeBytes }
    }

    private static func size(_ u: URL) -> Int64 {
        ((try? FileManager.default.attributesOfItem(atPath: u.resolvingSymlinksInPath().path))?[.size] as? NSNumber)?.int64Value ?? 0
    }

    private static func walkGguf(_ dir: URL, depth: Int, into out: inout [URL]) {
        guard let entries = try? FileManager.default.contentsOfDirectory(at: dir, includingPropertiesForKeys: nil) else { return }
        for e in entries {
            var isDir: ObjCBool = false
            // fileExists follows links: the Hugging Face cache links snapshots to blobs.
            guard FileManager.default.fileExists(atPath: e.path, isDirectory: &isDir) else { continue }
            if isDir.boolValue { if depth > 0 { walkGguf(e, depth: depth - 1, into: &out) } }
            else if e.pathExtension.lowercased() == "gguf" { out.append(e) }
        }
    }

    /// Every file llama.cpp can run starts with the four bytes "GGUF".
    static func isGguf(_ u: URL) -> Bool {
        guard let h = try? FileHandle(forReadingFrom: u) else { return false }
        defer { try? h.close() }
        return (try? h.read(upToCount: 4)) == Data("GGUF".utf8)
    }

    /// Ollama keeps models as blobs named by hash, listed in manifests/<registry>/<namespace>/<model>/<tag>.
    static func ollamaManifests(_ modelsDir: URL) -> [(tag: String, blob: URL)] {
        let manifests = modelsDir.appendingPathComponent("manifests")
        guard let e = FileManager.default.enumerator(at: manifests, includingPropertiesForKeys: [.isRegularFileKey]) else { return [] }
        var out: [(tag: String, blob: URL)] = []
        for case let m as URL in e {
            guard (try? m.resourceValues(forKeys: [.isRegularFileKey]))?.isRegularFile == true,
                  let data = try? Data(contentsOf: m),
                  let j = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
                  let layers = j["layers"] as? [[String: Any]],
                  let digest = layers.first(where: { ($0["mediaType"] as? String) == "application/vnd.ollama.image.model" })?["digest"] as? String
            else { continue }
            let model = m.deletingLastPathComponent().lastPathComponent
            let ns = m.deletingLastPathComponent().deletingLastPathComponent().lastPathComponent
            let name = ns == "library" ? model : "\(ns)/\(model)"
            out.append(("\(name):\(m.lastPathComponent)", modelsDir.appendingPathComponent("blobs/" + digest.replacingOccurrences(of: ":", with: "-"))))
        }
        return out
    }

    private static let quants = ["IQ4_XS", "IQ4_NL", "IQ3_XXS", "IQ3_M", "IQ2_M", "Q2_K", "Q3_K_S", "Q3_K_M", "Q3_K_L", "Q4_K_S", "Q4_K_M",
                                 "Q4_0", "Q4_1", "Q5_K_S", "Q5_K_M", "Q5_0", "Q6_K", "Q8_0", "BF16", "F16", "F32"]

    /// "Qwen_Qwen3-4B-GGUF_Qwen3-4B-Q4_K_M.gguf" → ("Qwen3 4B", "Q4_K_M").
    static func describe(_ fileName: String) -> (name: String, quant: String?) {
        var stem = fileName
        if stem.lowercased().hasSuffix(".gguf") { stem = String(stem.dropLast(5)) }
        let base = stem.range(of: "GGUF_", options: .backwards).map { String(stem[$0.upperBound...]) } ?? stem
        let upper = base.uppercased()
        let quant = quants.first { upper.contains($0) }
        var name = base
        if let q = quant, let r = upper.range(of: q) { name = String(base[..<base.index(base.startIndex, offsetBy: upper.distance(from: upper.startIndex, to: r.lowerBound))]) }
        name = name.trimmingCharacters(in: CharacterSet(charactersIn: "-._:"))
            .replacingOccurrences(of: "-", with: " ").replacingOccurrences(of: "_", with: " ")
            .replacingOccurrences(of: " Instruct", with: "").replacingOccurrences(of: " instruct", with: "")
            .trimmingCharacters(in: .whitespaces)
        return (name.isEmpty ? base : name, quant)
    }

    // MARK: - Programs that run a model

    /// Find `name` ("ollama", "llama-server") on PATH, where its installer puts it, or in Booth's own llama.cpp folder.
    static func findProgram(_ name: String) -> String? {
        var dirs = (ProcessInfo.processInfo.environment["PATH"] ?? "").split(separator: ":").map(String.init)
        // Apps opened from the Dock don't get the shell's PATH.
        dirs += ["/opt/homebrew/bin", "/usr/local/bin", "/usr/bin", "/Applications/Ollama.app/Contents/Resources"]
        let fm = FileManager.default
        if let hit = dirs.map({ ($0 as NSString).appendingPathComponent(name) }).first(where: { fm.isExecutableFile(atPath: $0) }) { return hit }
        guard name == "llama-server", let e = fm.enumerator(at: LocalCatalog.runtimeDir, includingPropertiesForKeys: nil) else { return nil }
        for case let u as URL in e where u.lastPathComponent == "llama-server" && fm.isExecutableFile(atPath: u.path) { return u.path }
        return nil
    }
}

// MARK: - Keeping "on this Mac" honest

/// Counts every call Booth makes to a cloud AI, and checks that a local ask only ever goes to this Mac.
enum CloudGuard {
    @MainActor static var calls = 0
    @MainActor static func count() { calls += 1 }

    /// True only for this computer: 127.0.0.0/8, ::1 or localhost.
    static func isThisComputer(_ url: String) -> Bool {
        guard let host = URL(string: url)?.host?.lowercased() else { return false }
        return host == "localhost" || host == "::1" || host == "[::1]" || host.hasPrefix("127.")
    }
}

// MARK: - Recommended models

/// A model Booth can download. `minMemoryGB` is the Mac's memory it needs to run well alongside Ardour.
struct CatalogModel: Hashable {
    var name: String
    var blurb: String
    var ollamaTag: String
    var ggufURL: String
    var approxBytes: Int64
    var minMemoryGB: Int
    var ggufFile: String { (ggufURL as NSString).lastPathComponent }
    var sizeText: String { String(format: "%.1f GB", Double(approxBytes) / 1e9) }
}

/// What this Mac has, for picking a model.
struct Machine {
    var memoryBytes: UInt64
    var cores: Int
    var freeDiskBytes: Int64
    var appleSilicon: Bool
    var memoryGB: Double { Double(memoryBytes) / 1_073_741_824 }
    var summary: String {
        "This Mac: \(Int(memoryGB.rounded())) GB memory, \(cores) CPU cores\(appleSilicon ? ", Apple Silicon" : ", Intel"), \(freeDiskBytes / 1_000_000_000) GB free disk"
    }

    static func current() -> Machine {
        try? FileManager.default.createDirectory(at: LocalCatalog.modelsDir, withIntermediateDirectories: true)
        let free = (try? LocalCatalog.modelsDir.resourceValues(forKeys: [.volumeAvailableCapacityForImportantUsageKey]))?.volumeAvailableCapacityForImportantUsage ?? 0
        #if arch(arm64)
        let silicon = true
        #else
        let silicon = false
        #endif
        return Machine(memoryBytes: ProcessInfo.processInfo.physicalMemory, cores: ProcessInfo.processInfo.activeProcessorCount,
                       freeDiskBytes: free, appleSilicon: silicon)
    }
}

/// One line of the model menu: a catalog model, whether this Mac can run it, and whether it's the pick.
struct ModelOffer: Hashable, Identifiable {
    var model: CatalogModel
    var fits: Bool
    var recommended: Bool
    var installed: Bool
    var why: String
    var id: String { model.name }
    var label: String {
        "\(recommended ? "★ " : "")\(model.name) · \(model.sizeText) · \(installed ? "installed" : fits ? model.blurb : "needs \(model.minMemoryGB) GB memory")"
    }
}

enum LocalCatalog {
    static let all: [CatalogModel] = [
        CatalogModel(name: "Qwen3 1.7B", blurb: "fastest, for older or 8 GB Macs", ollamaTag: "qwen3:1.7b",
                     ggufURL: "https://huggingface.co/unsloth/Qwen3-1.7B-GGUF/resolve/main/Qwen3-1.7B-Q4_K_M.gguf", approxBytes: 1_100_000_000, minMemoryGB: 4),
        CatalogModel(name: "Llama 3.2 3B", blurb: "small and quick", ollamaTag: "llama3.2:3b",
                     ggufURL: "https://huggingface.co/bartowski/Llama-3.2-3B-Instruct-GGUF/resolve/main/Llama-3.2-3B-Instruct-Q4_K_M.gguf", approxBytes: 2_000_000_000, minMemoryGB: 6),
        CatalogModel(name: "Qwen3 4B", blurb: "best balance for 8–16 GB", ollamaTag: "qwen3:4b",
                     ggufURL: "https://huggingface.co/Qwen/Qwen3-4B-GGUF/resolve/main/Qwen3-4B-Q4_K_M.gguf", approxBytes: 2_500_000_000, minMemoryGB: 8),
        CatalogModel(name: "Gemma 3 4B", blurb: "Google's small model, good with words", ollamaTag: "gemma3:4b",
                     ggufURL: "https://huggingface.co/unsloth/gemma-3-4b-it-GGUF/resolve/main/gemma-3-4b-it-Q4_K_M.gguf", approxBytes: 2_500_000_000, minMemoryGB: 8),
        CatalogModel(name: "Qwen3 8B", blurb: "smarter, for 16 GB and up", ollamaTag: "qwen3:8b",
                     ggufURL: "https://huggingface.co/Qwen/Qwen3-8B-GGUF/resolve/main/Qwen3-8B-Q4_K_M.gguf", approxBytes: 5_000_000_000, minMemoryGB: 16),
        CatalogModel(name: "Qwen3 14B", blurb: "smartest here, for 32 GB and up", ollamaTag: "qwen3:14b",
                     ggufURL: "https://huggingface.co/Qwen/Qwen3-14B-GGUF/resolve/main/Qwen3-14B-Q4_K_M.gguf", approxBytes: 9_000_000_000, minMemoryGB: 28),
    ]

    static var boothFolder: URL { FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Library/Application Support/Booth") }
    static var modelsDir: URL { boothFolder.appendingPathComponent("models") }
    static var runtimeDir: URL { boothFolder.appendingPathComponent("llama.cpp") }

    static func offers(_ m: Machine, installed: [LocalModel]) -> [ModelOffer] {
        func isInstalled(_ c: CatalogModel) -> Bool {
            installed.contains { $0.serveName.lowercased() == c.ollamaTag || ($0.path.map { ($0 as NSString).lastPathComponent.lowercased() } == c.ggufFile.lowercased()) }
        }
        let gb = m.memoryGB + 0.5
        let fits = all.filter { c in
            Double(c.minMemoryGB) <= gb && Double(c.approxBytes) * 1.1 < Double(max(m.freeDiskBytes, 0)) + (isInstalled(c) ? Double(c.approxBytes) * 2 : 0)
        }
        // Intel Macs run models on the CPU only: step down one size so asks don't take minutes.
        let pool = m.appleSilicon || fits.count < 2 ? fits : Array(fits.dropLast(fits.last?.name.hasPrefix("Qwen3") == true ? 1 : 0))
        let pick = pool.last { $0.name.hasPrefix("Qwen3") } ?? pool.last
        return all.map { c in
            let ok = fits.contains(c)
            let why = c == pick ? "Recommended for \(Int(m.memoryGB.rounded())) GB of memory."
                : !ok && Double(c.minMemoryGB) > gb ? "Needs about \(c.minMemoryGB) GB of memory; this Mac has \(Int(m.memoryGB.rounded())) GB."
                : !ok ? "Needs \(c.sizeText) of free disk." : ""
            return ModelOffer(model: c, fits: ok, recommended: c == pick, installed: isInstalled(c), why: why)
        }
    }

    /// The newest uploaded llama.cpp build for this Mac among `releases` (GitHub's list, newest first).
    static func pickLlamaAsset(_ releases: [[String: Any]], arm: Bool) -> [String: Any]? {
        releases.filter { ($0["draft"] as? Bool) != true }
            .flatMap { ($0["assets"] as? [[String: Any]]) ?? [] }
            .first { isLlamaAsset($0["name"] as? String ?? "", arm: arm) && (($0["state"] as? String) ?? "uploaded") == "uploaded" }
    }

    /// "1.23 GB" for models, "28 MB" for the llama.cpp download.
    static func size(_ bytes: Int64) -> String {
        bytes >= 1_000_000_000 ? String(format: "%.2f GB", Double(bytes) / 1e9) : String(format: "%.0f MB", Double(bytes) / 1e6)
    }

    /// llama.cpp's release asset for this Mac, e.g. "llama-b7352-bin-macos-arm64.zip".
    static func isLlamaAsset(_ name: String, arm: Bool) -> Bool {
        let n = name.lowercased()
        return n.hasPrefix("llama-") && (n.hasSuffix(".zip") || n.hasSuffix(".tar.gz")) && n.contains(arm ? "-bin-macos-arm64" : "-bin-macos-x64")
    }
}

// MARK: - Downloads

/// A download with progress. URLSession's async bytes API is too slow for multi-GB files, so this uses a download task.
final class FileDownload: NSObject, URLSessionDownloadDelegate, @unchecked Sendable {
    private var continuation: CheckedContinuation<URL, Error>?
    private let progress: (Int64, Int64) -> Void
    private var task: URLSessionDownloadTask?
    private let destination: URL

    init(destination: URL, progress: @escaping (Int64, Int64) -> Void) {
        self.destination = destination
        self.progress = progress
    }

    func run(_ url: URL) async throws -> URL {
        let session = URLSession(configuration: .default, delegate: self, delegateQueue: nil)
        defer { session.finishTasksAndInvalidate() }
        return try await withTaskCancellationHandler {
            try await withCheckedThrowingContinuation { c in
                continuation = c
                let t = session.downloadTask(with: url)
                task = t
                t.resume()
            }
        } onCancel: { [weak self] in self?.task?.cancel() }
    }

    func urlSession(_ session: URLSession, downloadTask: URLSessionDownloadTask, didWriteData _: Int64, totalBytesWritten: Int64, totalBytesExpectedToWrite: Int64) {
        progress(totalBytesWritten, totalBytesExpectedToWrite)
    }

    func urlSession(_ session: URLSession, downloadTask: URLSessionDownloadTask, didFinishDownloadingTo location: URL) {
        let status = (downloadTask.response as? HTTPURLResponse)?.statusCode ?? 0
        guard (200..<300).contains(status) else {
            continuation?.resume(throwing: MCPError(message: "Download failed (HTTP \(status))."))
            continuation = nil
            return
        }
        do {
            try? FileManager.default.removeItem(at: destination)
            try FileManager.default.moveItem(at: location, to: destination)
            continuation?.resume(returning: destination)
        } catch { continuation?.resume(throwing: error) }
        continuation = nil
    }

    func urlSession(_ session: URLSession, task: URLSessionTask, didCompleteWithError error: Error?) {
        if let error { continuation?.resume(throwing: error); continuation = nil }
    }
}

extension LocalCatalog {
    typealias ProgressFn = @MainActor (String, Double) -> Void   // text, fraction (negative = unknown)

    /// Pull a model with Ollama (it must be running).
    static func pullWithOllama(_ c: CatalogModel, progress: @escaping ProgressFn) async throws {
        var req = URLRequest(url: URL(string: LocalAI.ollamaURL + "/api/pull")!)
        req.httpMethod = "POST"
        req.timeoutInterval = 3600
        req.setValue("application/json", forHTTPHeaderField: "content-type")
        req.httpBody = try JSONSerialization.data(withJSONObject: ["model": c.ollamaTag, "stream": true] as [String: Any])
        let (bytes, resp) = try await URLSession.shared.bytes(for: req)
        guard (resp as? HTTPURLResponse)?.statusCode == 200 else { throw MCPError(message: "Ollama couldn't start the download.") }
        for try await line in bytes.lines {
            guard let j = try? JSONSerialization.jsonObject(with: Data(line.utf8)) as? [String: Any] else { continue }
            if let err = j["error"] as? String { throw MCPError(message: "Ollama: \(err)") }
            let total = (j["total"] as? NSNumber)?.doubleValue ?? 0
            let done = (j["completed"] as? NSNumber)?.doubleValue ?? 0
            let status = j["status"] as? String ?? ""
            await progress(total > 0 ? String(format: "Downloading %@ with Ollama · %.1f of %.1f GB", c.name, done / 1e9, total / 1e9) : "Ollama: \(status)",
                           total > 0 ? done / total : -1)
        }
    }

    /// Download the GGUF file into Booth's models folder.
    static func downloadGguf(_ c: CatalogModel, progress: @escaping ProgressFn) async throws -> URL {
        try FileManager.default.createDirectory(at: modelsDir, withIntermediateDirectories: true)
        let final = modelsDir.appendingPathComponent(c.ggufFile)
        if LocalAI.isGguf(final) { return final }
        let dl = FileDownload(destination: final) { done, total in
            Task { @MainActor in
                progress(total > 0 ? "Downloading \(c.name) · \(size(done)) of \(size(total))" : "Downloading \(c.name) · \(size(done))",
                         total > 0 ? Double(done) / Double(total) : -1)
            }
        }
        _ = try await dl.run(URL(string: c.ggufURL)!)
        guard LocalAI.isGguf(final) else {
            try? FileManager.default.removeItem(at: final)
            throw MCPError(message: "The \(c.name) download isn't a model file. Try again later.")
        }
        return final
    }

    /// Fetch llama.cpp's llama-server from its GitHub releases into Booth's folder, when nothing else can run a model.
    static func ensureLlamaServer(progress: @escaping ProgressFn) async throws -> String {
        if let have = LocalAI.findProgram("llama-server") { return have }
        await progress("Finding llama.cpp, the engine that runs the model", -1)
        // llama.cpp publishes its builds (b1234) as prereleases, and "latest" can be a release with no builds in it,
        // so look through the recent releases for the newest fully uploaded build for this Mac.
        var req = URLRequest(url: URL(string: "https://api.github.com/repos/ggml-org/llama.cpp/releases?per_page=20")!)
        req.setValue("Booth", forHTTPHeaderField: "User-Agent")
        let (data, _) = try await URLSession.shared.data(for: req)
        #if arch(arm64)
        let arm = true
        #else
        let arm = false
        #endif
        guard let releases = try JSONSerialization.jsonObject(with: data) as? [[String: Any]],
              let asset = pickLlamaAsset(releases, arm: arm),
              let name = asset["name"] as? String, let urlText = asset["browser_download_url"] as? String, let url = URL(string: urlText)
        else { throw MCPError(message: "Couldn't find a llama.cpp build for this Mac. Install Ollama (ollama.com) instead.") }
        try FileManager.default.createDirectory(at: runtimeDir, withIntermediateDirectories: true)
        let archive = runtimeDir.appendingPathComponent(name)
        let dl = FileDownload(destination: archive) { done, total in
            Task { @MainActor in progress("Downloading llama.cpp · \(size(done))\(total > 0 ? " of \(size(total))" : "")", total > 0 ? Double(done) / Double(total) : -1) }
        }
        _ = try await dl.run(url)
        await progress("Unpacking llama.cpp", -1)
        let dest = runtimeDir.appendingPathComponent(name.replacingOccurrences(of: ".tar.gz", with: "").replacingOccurrences(of: ".zip", with: ""))
        try? FileManager.default.removeItem(at: dest)
        try FileManager.default.createDirectory(at: dest, withIntermediateDirectories: true)
        // bsdtar unpacks both .zip and .tar.gz.
        let tar = Process()
        tar.executableURL = URL(fileURLWithPath: "/usr/bin/tar")
        tar.arguments = ["-xf", archive.path, "-C", dest.path]
        try tar.run()
        tar.waitUntilExit()
        try? FileManager.default.removeItem(at: archive)
        guard tar.terminationStatus == 0, let exe = LocalAI.findProgram("llama-server") else {
            throw MCPError(message: "The llama.cpp download had no llama-server in it.")
        }
        return exe
    }
}

// MARK: - Starting what runs a model

/// Starts Ollama or llama-server when a picked model needs it, and stops what it started when Booth quits.
@MainActor
final class LocalRuntime {
    private var llama: Process?
    private var llamaModel: String?
    private var llamaEndpoint: String?
    private var ollama: Process?

    /// The OpenAI-compatible endpoint and model name to send to.
    func ensure(_ m: LocalModel, status: ((String) -> Void)? = nil) async throws -> (endpoint: String, model: String) {
        if let ep = m.endpoint, await LocalAI.getJSON(ep + "/models") != nil { return (ep, m.serveName) }
        if m.source == "Ollama" {
            guard try await startOllama(status: status) else {
                throw MCPError(message: "\(m.name) is an Ollama model, but Ollama isn't running. Open Ollama, then ask again.")
            }
            return (LocalAI.ollamaURL + "/v1", m.serveName)
        }
        guard let path = m.path else {
            throw MCPError(message: "\(m.source) isn't serving \(m.name) any more. Open \(m.source) and start its server, then ask again.")
        }
        if let p = llama, p.isRunning, llamaModel == path, let ep = llamaEndpoint { return (ep, "booth-local") }
        stopLlama()
        // A model Booth downloaded itself comes with its engine: fetch llama.cpp if that part didn't finish.
        if LocalAI.findProgram("llama-server") == nil && m.source == "Booth" {
            _ = try await LocalCatalog.ensureLlamaServer { text, _ in status?(text) }
        }
        guard let server = LocalAI.findProgram("llama-server") else {
            throw MCPError(message: "Booth found \(m.name) (\(m.source)) but nothing to run it with. Open \(m.source == "LM Studio" ? "LM Studio and start its server" : "LM Studio or Ollama"), or download a model under Recommended for this Mac.")
        }
        let port = Self.freePort()
        status?("Loading \(m.name)")
        let p = try Self.start(server, ["--model", path, "--host", "127.0.0.1", "--port", String(port), "--ctx-size", "8192", "--n-gpu-layers", "99", "--jinja"])
        llama = p
        try await Self.wait("http://127.0.0.1:\(port)/health", timeout: 180, process: p)
        llamaModel = path
        llamaEndpoint = "http://127.0.0.1:\(port)/v1"
        return (llamaEndpoint!, "booth-local")
    }

    /// True when Ollama is serving, starting it first if it's installed. False when it isn't installed.
    func startOllama(status: ((String) -> Void)? = nil) async throws -> Bool {
        if await LocalAI.getJSON(LocalAI.ollamaURL + "/api/tags") != nil { return true }
        guard let exe = LocalAI.findProgram("ollama") else { return false }
        status?("Starting Ollama")
        let p = try Self.start(exe, ["serve"])
        ollama = p
        try await Self.wait(LocalAI.ollamaURL + "/api/tags", timeout: 30, process: p)
        return true
    }

    private static func start(_ exe: String, _ args: [String]) throws -> Process {
        let p = Process()
        p.executableURL = URL(fileURLWithPath: exe)
        p.arguments = args
        p.standardOutput = FileHandle.nullDevice
        p.standardError = FileHandle.nullDevice
        try p.run()
        return p
    }

    private static func wait(_ url: String, timeout: TimeInterval, process: Process) async throws {
        let start = Date()
        while Date().timeIntervalSince(start) < timeout {
            try Task.checkCancellation()
            if !process.isRunning {
                throw MCPError(message: "The local AI stopped while it was loading. The model may be too big for this Mac's memory.")
            }
            if let u = URL(string: url), let (_, r) = try? await URLSession.shared.data(from: u), (r as? HTTPURLResponse)?.statusCode == 200 { return }
            try await Task.sleep(nanoseconds: 500_000_000)
        }
        throw MCPError(message: "The local AI took too long to load.")
    }

    private static func freePort() -> Int {
        let fd = socket(AF_INET, SOCK_STREAM, 0)
        defer { close(fd) }
        var addr = sockaddr_in()
        addr.sin_family = sa_family_t(AF_INET)
        addr.sin_addr.s_addr = inet_addr("127.0.0.1")
        addr.sin_port = 0
        var len = socklen_t(MemoryLayout<sockaddr_in>.size)
        _ = withUnsafeMutablePointer(to: &addr) { $0.withMemoryRebound(to: sockaddr.self, capacity: 1) { bind(fd, $0, len) } }
        _ = withUnsafeMutablePointer(to: &addr) { $0.withMemoryRebound(to: sockaddr.self, capacity: 1) { getsockname(fd, $0, &len) } }
        let port = Int(UInt16(bigEndian: addr.sin_port))
        return port == 0 ? 8765 : port
    }

    private func stopLlama() {
        if let p = llama, p.isRunning { p.terminate() }
        llama = nil; llamaModel = nil; llamaEndpoint = nil
    }

    func shutdown() {
        stopLlama()
        if let p = ollama, p.isRunning { p.terminate() }
        ollama = nil
    }
}
