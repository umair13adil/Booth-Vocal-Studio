import Foundation

/// Minimal JSON-RPC client for the Ardour MCP HTTP surface (http://127.0.0.1:4820/mcp).
/// Every Ardour tool returns its result as JSON text inside `result.content[0].text`.
struct MCPError: LocalizedError {
    let message: String
    var errorDescription: String? { message }
}

final class MCPClient: @unchecked Sendable {
    let endpoint: URL
    private let session: URLSession
    private var nextId = 1
    private let lock = NSLock()

    init(endpoint: URL = URL(string: "http://127.0.0.1:4820/mcp")!) {
        self.endpoint = endpoint
        let config = URLSessionConfiguration.ephemeral
        config.timeoutIntervalForRequest = 600
        config.timeoutIntervalForResource = 3600
        self.session = URLSession(configuration: config)
    }

    private func makeId() -> Int {
        lock.lock(); defer { lock.unlock() }
        nextId += 1
        return nextId
    }

    private func rpc(_ method: String, params: [String: Any]?, timeout: TimeInterval = 600) async throws -> [String: Any] {
        var body: [String: Any] = ["jsonrpc": "2.0", "id": makeId(), "method": method]
        if let params { body["params"] = params }
        var req = URLRequest(url: endpoint)
        req.httpMethod = "POST"
        req.timeoutInterval = timeout
        req.setValue("application/json", forHTTPHeaderField: "Content-Type")
        req.setValue("application/json, text/event-stream", forHTTPHeaderField: "Accept")
        req.httpBody = try JSONSerialization.data(withJSONObject: body)
        let (data, _) = try await session.data(for: req)
        guard let obj = try JSONSerialization.jsonObject(with: data) as? [String: Any] else {
            throw MCPError(message: "Ardour sent an unreadable reply")
        }
        if let err = obj["error"] as? [String: Any] {
            throw MCPError(message: (err["message"] as? String) ?? "Ardour error")
        }
        return (obj["result"] as? [String: Any]) ?? [:]
    }

    /// True when the MCP surface answers.
    func ping() async -> Bool {
        do {
            _ = try await rpc("initialize", params: [
                "protocolVersion": "2025-03-26",
                "capabilities": [String: Any](),
                "clientInfo": ["name": "booth", "version": BoothInfo.version],
            ], timeout: 2)
            return true
        } catch {
            return false
        }
    }

    /// Raw tools/list, used to hand Ardour's tools to the Claude agent.
    func listTools() async throws -> [[String: Any]] {
        let result = try await rpc("tools/list", params: nil)
        return (result["tools"] as? [[String: Any]]) ?? []
    }

    /// Calls one tool and returns its decoded JSON payload (or the raw text when it isn't JSON).
    @discardableResult
    func call(_ name: String, _ args: [String: Any] = [:], timeout: TimeInterval = 600) async throws -> Any {
        let result = try await rpc("tools/call", params: ["name": name, "arguments": args], timeout: timeout)
        let text = ((result["content"] as? [[String: Any]])?.first?["text"] as? String) ?? ""
        if (result["isError"] as? Bool) == true {
            throw MCPError(message: "\(name): \(text)")
        }
        if let data = text.data(using: .utf8),
           let json = try? JSONSerialization.jsonObject(with: data, options: [.fragmentsAllowed]) {
            return json
        }
        return text
    }

    /// Same as `call`, but returns the raw text for the agent transcript.
    func callText(_ name: String, _ args: [String: Any]) async -> (text: String, isError: Bool) {
        do {
            let result = try await rpc("tools/call", params: ["name": name, "arguments": args])
            let text = ((result["content"] as? [[String: Any]])?.first?["text"] as? String) ?? ""
            return (text, (result["isError"] as? Bool) == true)
        } catch {
            return (error.localizedDescription, true)
        }
    }

    func dict(_ name: String, _ args: [String: Any] = [:]) async throws -> [String: Any] {
        (try await call(name, args) as? [String: Any]) ?? [:]
    }
}

enum BoothInfo {
    static let version = "0.1.0"
}
