import AppKit
import Foundation

/// Owns the hidden Ardour process: creates sessions, launches/quits Ardour, and exposes the MCP client.
@MainActor
final class Engine: ObservableObject {
    enum Status: Equatable {
        case offline
        case starting(String)
        case ready(String)
        case failed(String)

        var label: String {
            switch self {
            case .offline: return "Studio engine offline"
            case .starting(let s): return s
            case .ready: return "Studio engine ready"
            case .failed(let s): return s
            }
        }
        var isReady: Bool { if case .ready = self { return true } else { return false } }
    }

    @Published var status: Status = .offline
    @Published var sessionName: String = ""

    /// MCP port. Booth writes it into every session it creates. Override with `-mcpPort 4821` to run beside another Ardour.
    static var port: Int {
        let p = UserDefaults.standard.integer(forKey: "mcpPort")
        return p > 0 ? p : 4820
    }

    let mcp = MCPClient(endpoint: URL(string: "http://127.0.0.1:\(Engine.port)/mcp")!)
    private var launched: Process?

    /// Where the Ardour fork (umair13adil/ardour, built with the mcp_http surface) lives.
    var ardourRoot: URL {
        get {
            if let p = UserDefaults.standard.string(forKey: "ardourRoot"), !p.isEmpty {
                return URL(fileURLWithPath: (p as NSString).expandingTildeInPath)
            }
            return FileManager.default.homeDirectoryForCurrentUser
                .appendingPathComponent("Documents/Apps/ardour")
        }
        set { UserDefaults.standard.set(newValue.path, forKey: "ardourRoot"); objectWillChange.send() }
    }

    var ardourBuildFound: Bool {
        FileManager.default.fileExists(atPath: ardourRoot.appendingPathComponent("gtk2_ardour/ardev").path)
    }

    // MARK: - Status

    func refresh() async {
        if await mcp.ping(), let info = try? await mcp.dict("session_get_info") {
            sessionName = (info["sessionName"] as? String) ?? ""
            status = .ready(sessionName)
        } else if case .starting = status {
            // keep showing progress
        } else {
            status = .offline
        }
    }

    // MARK: - Sessions

    /// Creates an Ardour session with a stereo master, the song tempo and the MCP surface switched on.
    func createSession(in folder: URL, name: String, bpm: Int) throws -> URL {
        let fm = FileManager.default
        if fm.fileExists(atPath: folder.path) {
            throw MCPError(message: "A song folder named \(folder.lastPathComponent) already exists")
        }
        try fm.createDirectory(at: folder.deletingLastPathComponent(), withIntermediateDirectories: true)
        let tool = ardourRoot.appendingPathComponent("build/session_utils/ardour9-new_session").path
        let out = try runWithArdourEnv(tool, [folder.path, name])
        let file = folder.appendingPathComponent("\(name).ardour")
        guard fm.fileExists(atPath: file.path) else {
            throw MCPError(message: "Ardour could not create the session: \(out)")
        }
        try SessionFile.prepare(file, bpm: bpm, port: Engine.port)
        return file
    }

    /// Makes sure Ardour is running with `sessionFile` open and its MCP surface answering.
    func open(_ sessionFile: URL) async throws {
        let wanted = sessionFile.deletingPathExtension().lastPathComponent
        if await mcp.ping(), let info = try? await mcp.dict("session_get_info"),
           (info["sessionName"] as? String) == wanted {
            sessionName = wanted
            status = .ready(wanted)
            return
        }
        try SessionFile.enableMCP(sessionFile, port: Engine.port)
        installBoothDrums()
        if let pid = runningArdourPID() {
            status = .starting("Saving the open Ardour session")
            _ = try? await mcp.call("session_save")
            kill(pid, SIGTERM)
            for _ in 0..<60 where runningArdourPID() != nil {
                try await Task.sleep(nanoseconds: 250_000_000)
            }
            if runningArdourPID() != nil {
                throw MCPError(message: "Ardour is still open. Close it, then try again.")
            }
        }
        status = .starting("Starting the studio engine")
        try launch(sessionFile)
        for _ in 0..<240 {
            try await Task.sleep(nanoseconds: 500_000_000)
            if await mcp.ping(), let info = try? await mcp.dict("session_get_info"),
               (info["sessionName"] as? String) == wanted {
                sessionName = wanted
                status = .ready(wanted)
                if UserDefaults.standard.bool(forKey: "showArdour") == false { hideArdour() }
                return
            }
        }
        status = .failed("The studio engine did not start")
        throw MCPError(message: "Ardour did not answer on port \(Engine.port). Check ~/Library/Logs/Booth/ardour.log")
    }

    /// Optional separate home folder for the engine's Ardour preferences (UserDefaults "ardourHome").
    /// Used to run a test engine beside your own Ardour without sharing its settings.
    static var ardourHome: URL? {
        UserDefaults.standard.string(forKey: "ardourHome").map { URL(fileURLWithPath: $0) }
    }

    private func launch(_ sessionFile: URL) throws {
        let logDir = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Library/Logs/Booth")
        try FileManager.default.createDirectory(at: logDir, withIntermediateDirectories: true)
        let log = logDir.appendingPathComponent("ardour.log")
        FileManager.default.createFile(atPath: log.path, contents: nil)
        let handle = try FileHandle(forWritingTo: log)
        let p = Process()
        p.executableURL = URL(fileURLWithPath: "/bin/sh")
        p.arguments = [ardourRoot.appendingPathComponent("gtk2_ardour/ardev").path, "-a", "-n", sessionFile.path]
        p.currentDirectoryURL = ardourRoot
        var env = ProcessInfo.processInfo.environment
        env["ARDOUR_TRY_AUTOSTART_ENGINE"] = "1"   // skip the Audio/MIDI dialog once Ardour knows the device
        if let home = Engine.ardourHome { env["HOME"] = home.path }
        p.environment = env
        p.standardOutput = handle
        p.standardError = handle
        try p.run()
        launched = p
    }

    /// Saves and closes Ardour (used when Booth quits, if Booth started it).
    func shutdownIfLaunched() {
        guard let p = launched, p.isRunning else { return }
        let sem = DispatchSemaphore(value: 0)
        let client = mcp
        Task.detached {
            _ = try? await client.call("session_save", timeout: 5)
            sem.signal()
        }
        _ = sem.wait(timeout: .now() + 6)
        p.terminate()
    }

    // MARK: - Ardour window

    /// The Ardour process serving Booth's MCP port (never any other Ardour that may be open).
    func runningArdourPID() -> pid_t? {
        let out = (try? run("/usr/sbin/lsof", ["-nP", "-iTCP:\(Engine.port)", "-sTCP:LISTEN", "-t"])) ?? ""
        return out.split(separator: "\n").compactMap { pid_t($0.trimmingCharacters(in: .whitespaces)) }.first
    }

    func hideArdour() {
        guard let pid = runningArdourPID(), let app = NSRunningApplication(processIdentifier: pid) else { return }
        app.hide()
    }

    /// "Open in Ardour": bring the real session forward.
    func showArdour() {
        guard let pid = runningArdourPID(), let app = NSRunningApplication(processIdentifier: pid) else { return }
        app.unhide()
        app.activate()
    }

    // MARK: - Booth Drums (Lua instrument)

    /// Copies the Booth Drums Lua instrument into Ardour's user script folder. Ardour scans it at startup.
    func installBoothDrums() {
        // In Booth.app the script sits in Contents/Resources; under `swift run` it comes from the package bundle.
        let src: URL
        if let inApp = Bundle.main.url(forResource: "booth_drums", withExtension: "lua") {
            src = inApp
        } else if Bundle.main.bundleURL.pathExtension != "app",
                  let inPackage = Bundle.module.url(forResource: "booth_drums", withExtension: "lua") {
            src = inPackage
        } else {
            return
        }
        let dir = (Engine.ardourHome ?? FileManager.default.homeDirectoryForCurrentUser)
            .appendingPathComponent("Library/Preferences/Ardour9/scripts")
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        let dst = dir.appendingPathComponent("booth_drums.lua")
        try? FileManager.default.removeItem(at: dst)
        try? FileManager.default.copyItem(at: src, to: dst)
    }

    // MARK: - Process helpers

    private func runWithArdourEnv(_ tool: String, _ args: [String]) throws -> String {
        let script = "TOP=\"$1\"; shift; . \"$TOP/build/gtk2_ardour/ardev_common_waf.sh\" >/dev/null 2>&1; exec \"$@\""
        return try run("/bin/sh", ["-c", script, "sh", ardourRoot.path, tool] + args)
    }

    @discardableResult
    private func run(_ exe: String, _ args: [String]) throws -> String {
        let p = Process()
        p.executableURL = URL(fileURLWithPath: exe)
        p.arguments = args
        let pipe = Pipe()
        p.standardOutput = pipe
        p.standardError = pipe
        try p.run()
        let data = pipe.fileHandleForReading.readDataToEndOfFile()
        p.waitUntilExit()
        return String(decoding: data, as: UTF8.self)
    }
}

/// Small edits Booth makes to a fresh .ardour file before Ardour opens it.
enum SessionFile {
    static func mcpDevice(_ port: Int) -> String {
        """
              <CPDevice protocol-name="MCP" manufacturer="LLM Models" device-name="MCP HTTP Server (Experimental)" request-status="RequestedOn">
                <Protocol port="\(port)" debug-level="0"/>
              </CPDevice>
        """
    }

    static func prepare(_ file: URL, bpm: Int, port: Int = 4820) throws {
        var xml = try String(contentsOf: file, encoding: .utf8)
        xml = setTempo(xml, bpm: bpm)
        xml = addMCP(xml, port: port)
        xml = dropEngineHints(xml)
        try xml.write(to: file, atomically: true, encoding: .utf8)
    }

    static func enableMCP(_ file: URL, port: Int = 4820) throws {
        let xml = try String(contentsOf: file, encoding: .utf8)
        let patched = addMCP(xml, port: port)
        if patched != xml { try patched.write(to: file, atomically: true, encoding: .utf8) }
    }

    /// A fresh session has no device history worth keeping; without hints Ardour can autostart on whatever device it used last.
    static func dropEngineHints(_ xml: String) -> String {
        guard let re = try? NSRegularExpression(pattern: #"\n?[ \t]*<EngineHints [^>]*/>"#) else { return xml }
        return re.stringByReplacingMatches(in: xml, range: NSRange(xml.startIndex..., in: xml), withTemplate: "")
    }

    static func setTempo(_ xml: String, bpm: Int) -> String {
        guard let re = try? NSRegularExpression(pattern: #"(<Tempo [^>]*?)npm="[0-9.]+" enpm="[0-9.]+""#) else { return xml }
        let range = NSRange(xml.startIndex..., in: xml)
        return re.stringByReplacingMatches(in: xml, range: range, withTemplate: "$1npm=\"\(bpm)\" enpm=\"\(bpm)\"")
    }

    static func addMCP(_ xml: String, port: Int = 4820) -> String {
        let device = mcpDevice(port)
        if xml.contains("protocol-name=\"MCP\"") { return xml }
        if xml.contains("<Devices/>") {
            return xml.replacingOccurrences(of: "<Devices/>", with: "<Devices>\n\(device)\n    </Devices>")
        }
        if let r = xml.range(of: "<Devices>") {
            return xml.replacingCharacters(in: r, with: "<Devices>\n\(device)")
        }
        if let r = xml.range(of: "</Session>") {
            return xml.replacingCharacters(in: r, with: "  <ControlProtocols>\n    <Devices>\n\(device)\n    </Devices>\n  </ControlProtocols>\n</Session>")
        }
        return xml
    }
}
