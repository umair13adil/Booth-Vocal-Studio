import XCTest
@testable import Booth

/// Ask Booth on this Mac (kept in step with windows/tests/Booth.Core.Tests/LocalAITests.cs).
final class LocalAITests: XCTestCase {
    func testDescribesModelFileNames() {
        XCTAssertEqual(LocalAI.describe("Qwen_Qwen3-4B-GGUF_Qwen3-4B-Q4_K_M.gguf").name, "Qwen3 4B")
        XCTAssertEqual(LocalAI.describe("Qwen_Qwen3-4B-GGUF_Qwen3-4B-Q4_K_M.gguf").quant, "Q4_K_M")
        XCTAssertEqual(LocalAI.describe("Llama-3.2-3B-Instruct-Q4_K_M.gguf").name, "Llama 3.2 3B")
        XCTAssertNil(LocalAI.describe("qwen3:4b").quant)
    }

    func testFindsGgufFilesAndOllamaModelsAndSkipsTheRest() throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent("booth-local-\(UUID().uuidString)")
        defer { try? FileManager.default.removeItem(at: root) }
        let cache = root.appendingPathComponent("llama.cpp")
        try FileManager.default.createDirectory(at: cache, withIntermediateDirectories: true)
        try Data("GGUF....".utf8).write(to: cache.appendingPathComponent("Qwen_Qwen3-4B-GGUF_Qwen3-4B-Q4_K_M.gguf"))
        try Data("nope".utf8).write(to: cache.appendingPathComponent("broken.gguf"))
        try Data("GGUF".utf8).write(to: cache.appendingPathComponent("mmproj-x.gguf"))
        let ollama = root.appendingPathComponent("ollama")
        let manifest = ollama.appendingPathComponent("manifests/registry.ollama.ai/library/llama3.2")
        try FileManager.default.createDirectory(at: manifest, withIntermediateDirectories: true)
        try FileManager.default.createDirectory(at: ollama.appendingPathComponent("blobs"), withIntermediateDirectories: true)
        try Data(#"{"layers":[{"mediaType":"application/vnd.ollama.image.model","digest":"sha256:abc"}]}"#.utf8).write(to: manifest.appendingPathComponent("3b"))
        try Data("GGUF1234567".utf8).write(to: ollama.appendingPathComponent("blobs/sha256-abc"))

        let found = LocalAI.onDisk([("llama.cpp cache", cache, 2)], ollamaDir: ollama)
        XCTAssertEqual(found.count, 2)
        XCTAssertEqual(found.first { $0.source == "Ollama" }?.id, "ollama:llama3.2:3b")
        XCTAssertEqual(found.first { $0.source == "llama.cpp cache" }?.name, "Qwen3 4B")
    }

    func testRunningServersWinOverFilesOnDisk() {
        let running = [LocalModel(id: "ollama:qwen3:4b", name: "qwen3:4b", quant: nil, sizeBytes: 1, source: "Ollama", path: nil, endpoint: "http://x/v1", serveName: "qwen3:4b"),
                       LocalModel(id: "LM Studio:qwen3-8b", name: "qwen3 8b", quant: nil, sizeBytes: 0, source: "LM Studio", path: nil, endpoint: "http://y/v1", serveName: "qwen3-8b")]
        let disk = [LocalModel(id: "ollama:qwen3:4b", name: "qwen3:4b", quant: nil, sizeBytes: 1, source: "Ollama", path: "/b", endpoint: nil, serveName: "qwen3:4b"),
                    LocalModel(id: "/lm/a.gguf", name: "A", quant: nil, sizeBytes: 1, source: "LM Studio", path: "/lm/a.gguf", endpoint: nil, serveName: "A"),
                    LocalModel(id: "/hf/x.gguf", name: "X", quant: nil, sizeBytes: 1, source: "Hugging Face cache", path: "/hf/x.gguf", endpoint: nil, serveName: "X")]
        let all = LocalAI.merge(running, disk)
        XCTAssertEqual(all.count, 3)
        XCTAssertTrue(all.first { $0.id == "ollama:qwen3:4b" }!.running)
    }

    func mac(_ gb: Double, silicon: Bool = true, freeGB: Int64 = 500) -> Machine {
        Machine(memoryBytes: UInt64(gb * 1_073_741_824), cores: 8, freeDiskBytes: freeGB * 1_000_000_000, appleSilicon: silicon)
    }

    func testRecommendsTheBestModelThatFitsThisMac() {
        XCTAssertEqual(LocalCatalog.offers(mac(8), installed: []).first { $0.recommended }?.model.name, "Qwen3 4B")
        XCTAssertEqual(LocalCatalog.offers(mac(15.8), installed: []).first { $0.recommended }?.model.name, "Qwen3 8B")
        XCTAssertEqual(LocalCatalog.offers(mac(32), installed: []).first { $0.recommended }?.model.name, "Qwen3 14B")
        XCTAssertFalse(LocalCatalog.offers(mac(8), installed: []).first { $0.model.name == "Qwen3 8B" }!.fits)
        // Intel Macs run on the CPU: one size down.
        XCTAssertEqual(LocalCatalog.offers(mac(16, silicon: false), installed: []).first { $0.recommended }?.model.name, "Qwen3 4B")
        // Not enough disk for the bigger ones.
        XCTAssertEqual(LocalCatalog.offers(mac(16, freeGB: 2), installed: []).first { $0.recommended }?.model.name, "Qwen3 1.7B")
    }

    func testPicksTheRightLlamaCppBuild() {
        XCTAssertTrue(LocalCatalog.isLlamaAsset("llama-b7352-bin-macos-arm64.zip", arm: true))
        XCTAssertTrue(LocalCatalog.isLlamaAsset("llama-b7352-bin-macos-arm64.tar.gz", arm: true))
        XCTAssertFalse(LocalCatalog.isLlamaAsset("llama-b7352-bin-macos-x64.zip", arm: true))
        XCTAssertFalse(LocalCatalog.isLlamaAsset("llama-b7352-bin-win-cpu-x64.zip", arm: true))
    }

    func testFindsTheLlamaCppBuildInPrereleasesNotJustLatest() {
        let releases: [[String: Any]] = [
            ["tag_name": "v1.2.0", "draft": false, "assets": [["name": "nightly-tag.txt", "state": "uploaded"]]],
            ["tag_name": "b13549", "draft": false, "prerelease": true, "assets": [["name": "llama-b13549-bin-macos-arm64.zip", "state": "new"]]],
            ["tag_name": "b13548", "draft": false, "prerelease": true, "assets": [["name": "llama-b13548-bin-macos-arm64.zip", "state": "uploaded"]]],
        ]
        XCTAssertEqual(LocalCatalog.pickLlamaAsset(releases, arm: true)?["name"] as? String, "llama-b13548-bin-macos-arm64.zip")
        XCTAssertNil(LocalCatalog.pickLlamaAsset(releases, arm: false))
        XCTAssertEqual(LocalCatalog.size(28_400_000), "28 MB")
        XCTAssertEqual(LocalCatalog.size(1_234_000_000), "1.23 GB")
    }

    func testNeverOffersOllamaCloudModels() {
        let models: [[String: Any]] = [["name": "qwen3:4b", "size": 2_500_000_000], ["name": "gpt-oss:120b-cloud", "size": 384],
                                       ["name": "deepseek-v3.1:671b", "remote_host": "https://ollama.com:443"]]
        let tags: [String: Any] = ["models": models]
        XCTAssertEqual(LocalAI.ollamaTags(tags, endpoint: "http://127.0.0.1:11434/v1").map(\.serveName), ["qwen3:4b"])
    }

    func testLocalAsksOnlyGoToThisComputer() {
        XCTAssertTrue(CloudGuard.isThisComputer("http://127.0.0.1:11434/v1"))
        XCTAssertTrue(CloudGuard.isThisComputer("http://localhost:1234/v1"))
        XCTAssertFalse(CloudGuard.isThisComputer("https://api.openai.com/v1"))
        XCTAssertFalse(CloudGuard.isThisComputer("http://192.168.1.20:11434/v1"))
    }

    func testKeepsOnlyStepsBoothCanRun() throws {
        let plan = try LocalPlanner.parse("""
        <think>busier drums</think>
        {"steps":[{"do":"change","change":"upbeat"},{"do":"level","lane":"drums","db":12},{"do":"level","lane":"choir","db":2},
        {"do":"delete_vocal"},{"do":"vocal","tone":1.7},{"do":"drums","kit":"808","style":"polka"}],"reply":"More bounce."}
        """)
        XCTAssertEqual(plan.steps.map(\.tool), ["booth_change", "booth_set_level", "booth_set_vocal_sound", "booth_set_drums"])
        XCTAssertEqual(plan.steps[1].input["db"] as? Double, 6)
        XCTAssertEqual(plan.steps[2].input["tone"] as? Double, 1)
        // A plain 1 or 0 is a number, not a JSON bool.
        XCTAssertEqual(try LocalPlanner.parse(#"{"steps":[{"do":"drums","fills":1,"swing":0}],"reply":""}"#).steps.first?.input["fills"] as? Double, 1)
        XCTAssertNil(plan.steps[3].input["style"])
        XCTAssertEqual(plan.dropped, 2)
        XCTAssertEqual(plan.reply, "More bounce.")
        XCTAssertThrowsError(try LocalPlanner.parse("Sure, I'll do that."))
    }

    func testRequestAsksForTheSchema() {
        let r = LocalPlanner.request(model: "qwen3:4b", prompt: "drums busier", state: "{}", think: false)
        XCTAssertEqual((r["response_format"] as? [String: Any])?["type"] as? String, "json_schema")
        XCTAssertEqual((r["chat_template_kwargs"] as? [String: Any])?["enable_thinking"] as? Bool, false)
        XCTAssertNotNil(try? JSONSerialization.data(withJSONObject: r))
    }
}
