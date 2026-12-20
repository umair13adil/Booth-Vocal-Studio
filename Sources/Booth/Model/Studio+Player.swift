import Foundation

/// An "are you sure?" card. `action` runs only when the singer says yes.
struct ConfirmRequest: Identifiable {
    let id = UUID()
    var title: String
    var message: String
    var confirmLabel: String
    var cancelLabel = "Cancel"
    var action: () -> Void
}

extension Song {
    /// True once the song has its band: built around a take, or made from a song sheet (band first).
    /// Reopening such a song never builds the band again.
    var bandReady: Bool { bandBuilt || lane(.drums) != nil }
}

// The player bar (Ardour's transport, seek, parts, loop, listening volume) and Ask Booth's token checks.
extension Studio {
    // MARK: - Player

    var currentPart: Section? { currentSection }

    var playerLabel: String {
        if recording { return "Recording take \((song?.takes.count ?? 0) + 1)" }
        let what: String
        if !nowPlaying.isEmpty { what = nowPlaying }
        else if screen == .record { what = (song?.takes.isEmpty ?? true) ? "The guide: click and chords" : "Your take with the \(song?.bandReady == true ? "band" : "guide")" }
        else if let s = song, let v = s.versions.first(where: { $0.number == s.currentVersion }) { what = "v\(v.number) · \(v.label)" }
        else { what = "Your song" }
        return rolling ? what : positionSeconds > 0.5 ? "Paused · \(what)" : what
    }

    var partLabel: String {
        guard let s = song else { return "" }
        if let p = currentPart { return "\(p.name) · bar \(currentBar) of \(s.arrangement.totalBars)" }
        return "Bar \(currentBar) of \(s.arrangement.totalBars)"
    }

    func playPause() {
        if recording { return }
        if rolling { Task { await stop() }; return }
        if positionSeconds >= songSeconds - 0.5 { play(fromStart: true) } else { play() }
    }

    /// Moves Ardour's playhead (it keeps playing if it was).
    func seek(to seconds: Double) {
        guard !recording else { return }
        let t = max(0, min(seconds, songSeconds - 0.1))
        positionSeconds = t
        Task { _ = try? await mcp.call("transport_locate_sample", ["sample": Int(t * sampleRate)]) }
    }

    func skip(_ by: Double) { seek(to: positionSeconds + by) }

    /// Start of this part, or the part before when you're already at its start.
    func previousPart() {
        guard let a = song?.arrangement else { return }
        let startOfNow = currentPart.map { Double($0.startBar - 1) * a.barSeconds } ?? 0
        if currentPart != nil && positionSeconds - startOfNow > 2 { seek(to: startOfNow); return }
        let prev = a.sections.last { Double($0.startBar - 1) * a.barSeconds < startOfNow - 0.01 }
        seek(to: prev.map { Double($0.startBar - 1) * a.barSeconds } ?? 0)
    }

    func nextPart() {
        guard let a = song?.arrangement,
              let next = a.sections.first(where: { Double($0.startBar - 1) * a.barSeconds > positionSeconds + 0.05 }) else { return }
        seek(to: Double(next.startBar - 1) * a.barSeconds)
    }

    func jump(to part: Section) {
        guard let a = song?.arrangement else { return }
        if loopPart != nil && loopPart != part { setLoop(part) }
        seek(to: Double(part.startBar - 1) * a.barSeconds)
    }

    /// Loops the part under the playhead with Ardour's loop range, until pressed again.
    func toggleLoop() {
        if loopPart != nil {
            loopPart = nil
            Task { _ = try? await mcp.call("transport_loop_toggle", ["enabled": false]) }
            return
        }
        if let p = currentPart ?? song?.arrangement.sections.first { setLoop(p) }
    }

    private func setLoop(_ part: Section) {
        loopPart = part
        Task {
            _ = try? await mcp.call("transport_loop_location_bbt", ["startBar": part.startBar, "startBeat": 1, "endBar": part.endBar, "endBeat": 1])
            _ = try? await mcp.call("transport_loop_toggle", ["enabled": true])
            step("transport_loop", part.name)
            rolling = true
            startPolling()
        }
    }

    // MARK: Listening volume (Ardour's master fader; exports always run at 0 dB)

    private var listeningDb: Double { outputMuted || volume <= 0.001 ? -90 : max(-60, 20 * log10(volume)) }

    func setVolume(_ v: Double) {
        volume = max(0, min(1, v))
        UserDefaults.standard.set(volume, forKey: "listenVolume")
        Task { await applyListeningVolume() }
    }

    func toggleOutputMute() {
        outputMuted.toggle()
        Task { await applyListeningVolume() }
    }

    func masterId() async -> String? {
        if let id = masterTrackId { return id }
        guard let tracks = try? await mcp.dict("tracks_list") else { return nil }
        masterTrackId = ((tracks["tracks"] as? [[String: Any]]) ?? []).first { ($0["name"] as? String) == "Master" }?["id"] as? String
        return masterTrackId
    }

    func applyListeningVolume() async {
        masterTrackId = nil   // a newly opened session has its own master
        guard let id = await masterId() else { return }
        _ = try? await mcp.call("track_set_fader_db", ["id": id, "db": listeningDb])
    }

    /// Runs an export with the master fader at 0 dB, then puts the listening volume back.
    func atUnityMaster<T>(_ body: () async throws -> T) async throws -> T {
        let quieter = outputMuted || volume < 0.999
        let id = quieter ? await masterId() : nil
        if let id { _ = try? await mcp.call("track_set_fader_db", ["id": id, "db": 0.0]) }
        defer { if let id { Task { _ = try? await self.mcp.call("track_set_fader_db", ["id": id, "db": self.listeningDb]) } } }
        return try await body()
    }

    // MARK: - Ask Booth, token-aware

    func recordUsage(_ e: UsageEntry) {
        usage.add(e)
        usage.save()
    }

    var tokenChip: String {
        let b = Budget.current
        let used = usage.month().total
        return b.monthlyTokens > 0 ? "\(TokenUse.short(used)) / \(TokenUse.short(b.monthlyTokens))" : TokenUse.short(used)
    }

    var tokenFraction: Double {
        let b = Budget.current
        return b.monthlyTokens > 0 ? min(1, Double(usage.month().total) / Double(b.monthlyTokens)) : 0
    }

    var tokenMonthText: String {
        let b = Budget.current
        let cost = Pricing.money(usage.monthCost())
        let left = b.monthlyTokens > 0 ? " · \(TokenUse.short(usage.left(b))) left" : ""
        return "AI this month: \(TokenUse.short(usage.month().total)) tokens in \(usage.monthAsks()) asks\(cost.isEmpty ? "" : " · \(cost)")\(left)"
    }

    var songTokenText: String {
        guard let s = song else { return "" }
        let t = usage.forSong(s.id).total
        if t == 0 { return "This song hasn't used any AI yet." }
        let cost = Pricing.money(usage.songCost(s.id))
        return "This song: \(TokenUse.short(t)) tokens\(cost.isEmpty ? "" : " · \(cost)")"
    }

    /// Live hint under the Ask box: free when Booth can do it itself, else a token estimate.
    func askHint(_ text: String, agent: BoothAgent) -> (text: String, free: Bool)? {
        guard let s = song, !text.trimmingCharacters(in: .whitespaces).isEmpty else { return nil }
        if let l = AskGuard.local(text, song: s) {
            return (l.kind == .answer ? "Free: Booth knows this, no AI needed" : "Free: Booth does this itself, no AI needed", true)
        }
        if LocalAIStore.isLocal { return ("Free: runs on this Mac (\(LocalAIStore.pickedName)), no tokens", true) }
        let e = agent.estimate(text, studio: self)
        let cost = Pricing.money(Pricing.cost(TokenUse(input: e.high * 4 / 5, output: e.high / 5), Pricing.price(BoothAgent.model)))
        return ("About \(TokenUse.short(e.low))–\(TokenUse.short(e.high)) tokens\(cost.isEmpty ? "" : " (up to \(cost))")", false)
    }

    /// Ask Booth. Before anything goes to Claude, Booth checks: can it do or answer this itself (free)?
    /// Is the monthly budget used up? Is it a redo, a repeat, or unusually big? Then it asks first.
    func submitAsk(_ prompt: String, agent: BoothAgent) {
        guard let s = song, busy == nil else { return }
        // On this Mac there are no tokens to save: anything Booth can't do itself goes straight to the local model.
        if LocalAIStore.isLocal, prompt.trimmingCharacters(in: .whitespaces).count >= 3, AskGuard.local(prompt, song: s) == nil {
            askLocal(prompt, agent: agent)
            return
        }
        let check = AskGuard.check(prompt, song: s, ledger: usage, budget: .current, estimate: agent.estimate(prompt, studio: self),
                                   price: Pricing.price(BoothAgent.model))
        switch check.verdict {
        case .local:
            guard let l = check.local else { return }
            agent.transcript.append(BoothAgent.Line(role: "user", text: prompt))
            runLocal(l)
            agent.transcript.append(BoothAgent.Line(role: "booth", text: l.say, meta: "Free · Booth did this itself, no AI used"))
            lastSummary = nil
        case .block:
            agent.transcript.append(BoothAgent.Line(role: "booth", text: "\(check.title). \(check.message)", meta: "Not sent · 0 tokens"))
        case .confirm:
            confirm = ConfirmRequest(title: check.title, message: check.message, confirmLabel: "Ask anyway", cancelLabel: "Don't send") { [weak self] in
                self?.ask(prompt, agent: agent)
            }
        case .send:
            ask(prompt, agent: agent)
        }
    }

    private func runLocal(_ a: LocalAction) {
        switch a.kind {
        case .play: if !rolling { playPause() }
        case .stop: Task { await stop() }
        case .fromTop: Task { await stop(); play(fromStart: true) }
        case .undo: undo()
        case .level: if let r = a.lane { setLevel(r, db: a.db) }
        case .mute, .unmute:
            if let r = a.lane, let l = song?.lane(r), l.muted != (a.kind == .mute) { toggleMute(r) }
        case .oneTap: if let t = a.tap { oneTap(t) }
        case .answer: break
        }
    }

    func clearUsage() {
        confirm = ConfirmRequest(title: "Clear the AI usage history?",
                                 message: "Booth forgets what Ask Booth has used so far, and the monthly meter starts again from zero. Your songs don't change.",
                                 confirmLabel: "Clear history") { [weak self] in
            self?.usage = UsageLedger()
            self?.usage.save()
        }
    }
}
