import Accelerate
import AVFoundation
import Foundation

/// What Booth heard in a take: when the singing starts and stops, likely tempos with their beat grid,
/// likely keys, and the sung pitch over time (used to suggest chords per bar).
struct VocalAnalysis: Codable, Equatable {
    struct TempoGuess: Codable, Equatable, Hashable {
        var bpm: Double
        var firstBeat: Double      // seconds into the file of a beat on the grid
        var confidence: Double     // 0...1, relative to the best guess
    }
    struct KeyGuess: Codable, Equatable, Hashable {
        var key: MusicalKey
        var score: Double          // correlation with the key profile, -1...1
    }

    var duration: Double
    var voiceStart: Double         // seconds into the file where singing starts
    var voiceEnd: Double
    var peak: Double               // 0...1 sample peak
    var tempos: [TempoGuess]
    var keys: [KeyGuess]
    var inTune: Int                // % of sung frames within 50 cents of a note of the best key
    /// Sung pitch: one entry per analysis frame (frameSeconds apart); nil when unvoiced.
    var frameSeconds: Double
    var pitch: [Float?]
    var energy: [Float]

    var summary: String {
        let t = tempos.first.map { "about \(Int($0.bpm.rounded())) BPM" } ?? "no steady beat"
        let k = keys.first.map { $0.key.longName } ?? "no clear key"
        return "\(timeString(voiceEnd - voiceStart)) of singing, \(t), in \(k)."
    }
}

enum VocalAnalyzer {
    static let rate = 12_000.0
    static let hop = 256

    /// Reads any audio file AVFoundation understands, mixed to mono at 12 kHz.
    static func load(_ url: URL) throws -> [Float] {
        let file = try AVAudioFile(forReading: url)
        let src = file.processingFormat
        guard let mono = AVAudioFormat(commonFormat: .pcmFormatFloat32, sampleRate: rate, channels: 1, interleaved: false),
              let conv = AVAudioConverter(from: src, to: mono) else { throw MCPError(message: "Can't read \(url.lastPathComponent)") }
        let inBuf = AVAudioPCMBuffer(pcmFormat: src, frameCapacity: AVAudioFrameCount(file.length))!
        try file.read(into: inBuf)
        let outCap = AVAudioFrameCount(Double(inBuf.frameLength) * rate / src.sampleRate + 4096)
        let outBuf = AVAudioPCMBuffer(pcmFormat: mono, frameCapacity: outCap)!
        var fed = false
        var err: NSError?
        conv.convert(to: outBuf, error: &err) { _, status in
            if fed { status.pointee = .endOfStream; return nil }
            fed = true; status.pointee = .haveData; return inBuf
        }
        if let err { throw err }
        return Array(UnsafeBufferPointer(start: outBuf.floatChannelData![0], count: Int(outBuf.frameLength)))
    }

    static func analyze(_ url: URL) throws -> VocalAnalysis {
        try analyze(samples: load(url))
    }

    static func analyze(samples x: [Float]) -> VocalAnalysis {
        let n = x.count
        let frames = max(0, (n - 1024) / hop)
        let fs = Double(hop) / rate
        var peak: Float = 0
        vDSP_maxmgv(x, 1, &peak, vDSP_Length(n))

        // Energy and pitch per frame
        var energy = [Float](repeating: 0, count: frames)
        var pitch = [Float?](repeating: nil, count: frames)
        x.withUnsafeBufferPointer { p in
            for f in 0..<frames {
                let base = p.baseAddress! + f * hop
                var ms: Float = 0
                vDSP_measqv(base, 1, &ms, 1024)
                energy[f] = sqrt(ms)
            }
        }
        let gate = max(0.01, (energy.max() ?? 0) * 0.08)
        x.withUnsafeBufferPointer { p in
            for f in 0..<frames where energy[f] > gate {
                if let hz = fastPitch(p.baseAddress! + f * hop, 1024) {
                    pitch[f] = Float(69 + 12 * log2(hz / 440))
                }
            }
        }

        // Where the singing is
        let voiced = pitch.indices.filter { pitch[$0] != nil }
        let voiceStart = Double(voiced.first ?? 0) * fs
        let voiceEnd = Double((voiced.last ?? frames) + 1) * fs

        // Onset strength: rises in loudness (short 21 ms windows, so beats land where notes start) plus note changes
        var short = [Float](repeating: 0, count: frames)
        x.withUnsafeBufferPointer { p in
            for f in 0..<frames {
                var ms: Float = 0
                vDSP_measqv(p.baseAddress! + f * hop, 1, &ms, vDSP_Length(hop))
                short[f] = sqrt(ms)
            }
        }
        var onset = [Float](repeating: 0, count: frames)
        let logE = short.map { log(1 + 40 * $0) }
        for f in 1..<max(frames, 1) {
            var o = max(0, logE[f] - logE[f - 1])
            if let a = pitch[f], let b = pitch[f - 1], abs(a - b) > 0.8 { o += 0.15 }
            if pitch[f] != nil, pitch[f - 1] == nil { o += 0.2 }
            onset[f] = o
        }
        let tempos = tempoGuesses(onset, frameRate: 1 / fs)

        // Key from a pitch-class histogram weighted by loudness
        var hist = [Double](repeating: 0, count: 12)
        for f in voiced { hist[((Int(pitch[f]!.rounded()) % 12) + 12) % 12] += Double(energy[f]) }
        let keys = keyGuesses(hist)
        var inKey = 0
        if let k = keys.first?.key {
            inKey = voiced.filter { PitchDetector.isInKey(Double(pitch[$0]!), k) }.count
        }
        return VocalAnalysis(duration: Double(n) / rate, voiceStart: voiceStart, voiceEnd: voiceEnd, peak: Double(peak),
                             tempos: tempos, keys: keys, inTune: voiced.isEmpty ? 0 : inKey * 100 / voiced.count,
                             frameSeconds: fs, pitch: pitch, energy: energy)
    }

    /// Autocorrelation pitch on 1024 samples at 12 kHz (70–900 Hz), using vDSP dot products.
    static func fastPitch(_ p: UnsafePointer<Float>, _ n: Int) -> Double? {
        let minLag = Int(rate / 900), maxLag = Int(rate / 70)
        let m = n - maxLag
        var e0: Float = 0
        vDSP_svesq(p, 1, &e0, vDSP_Length(m))
        guard e0 > 1e-6 else { return nil }
        var corr = [Float](repeating: 0, count: maxLag + 2)
        for lag in minLag...maxLag {
            var s: Float = 0
            vDSP_dotpr(p, 1, p + lag, 1, &s, vDSP_Length(m))
            var el: Float = 0
            vDSP_svesq(p + lag, 1, &el, vDSP_Length(m))
            corr[lag] = s / max(sqrt(e0 * el), 1e-9)
        }
        // first strong peak (avoids octave errors from picking a later, equal peak)
        let best = corr[minLag...maxLag].max() ?? 0
        guard best > 0.6 else { return nil }
        var lag = minLag
        for l in (minLag + 1)..<maxLag where corr[l] >= 0.9 * best && corr[l] >= corr[l - 1] && corr[l] >= corr[l + 1] { lag = l; break }
        if lag == minLag { lag = corr[minLag...maxLag].firstIndex(of: best) ?? minLag }
        let a = corr[lag - 1], b = corr[lag], c = corr[lag + 1]
        let d = a - 2 * b + c
        let shift = d != 0 ? Double((a - c) / (2 * d)) : 0
        return rate / (Double(lag) + shift)
    }

    /// Tempo candidates from the onset envelope's autocorrelation (60–180 BPM), each with its beat phase.
    static func tempoGuesses(_ onset: [Float], frameRate fr: Double) -> [VocalAnalysis.TempoGuess] {
        guard onset.count > Int(fr * 4) else { return [] }
        let mean = onset.reduce(0, +) / Float(onset.count)
        let o = onset.map { $0 - mean }
        func ac(_ lag: Double) -> Double {
            let l0 = Int(lag), t = Float(lag - Double(l0))
            var s: Float = 0, s1: Float = 0
            let m = o.count - l0 - 1
            guard m > 0 else { return 0 }
            o.withUnsafeBufferPointer { p in
                vDSP_dotpr(p.baseAddress!, 1, p.baseAddress! + l0, 1, &s, vDSP_Length(m))
                vDSP_dotpr(p.baseAddress!, 1, p.baseAddress! + l0 + 1, 1, &s1, vDSP_Length(m))
            }
            return Double(s * (1 - t) + s1 * t) / Double(m)
        }
        var scores: [(bpm: Double, s: Double)] = []
        var bpm = 60.0
        while bpm <= 180 {
            let lag = fr * 60 / bpm
            let s = ac(lag) + 0.5 * ac(lag * 2) + 0.25 * ac(lag * 4)
            let prior = exp(-pow(log2(bpm / 100), 2) / (2 * 0.6 * 0.6))
            scores.append((bpm, s * (0.6 + 0.4 * prior)))
            bpm += 0.25
        }
        // local maxima, best first, at least 6% apart
        var peaks: [(bpm: Double, s: Double)] = []
        for i in 1..<(scores.count - 1) where scores[i].s > scores[i - 1].s && scores[i].s >= scores[i + 1].s && scores[i].s > 0 {
            peaks.append(scores[i])
        }
        peaks.sort { $0.s > $1.s }
        var picked: [(bpm: Double, s: Double)] = []
        for p in peaks where !picked.contains(where: { abs($0.bpm - p.bpm) / p.bpm < 0.06 }) {
            picked.append(p)
            if picked.count == 3 { break }
        }
        guard let top = picked.first?.s, top > 0 else { return [] }
        // Refine each pick: the tempo whose beat grid collects the most onset energy (0.02 BPM steps).
        func gridFit(_ bpm: Double) -> (sum: Float, phase: Double) {
            let period = fr * 60 / bpm
            var best: (Float, Double) = (-1, 0)
            var ph = 0.0
            while ph < period {
                var sum: Float = 0
                var t = ph
                while Int(t) + 1 < onset.count {
                    let i = Int(t)
                    sum += max(onset[i], onset[i + 1])
                    t += period
                }
                if sum > best.0 { best = (sum, ph) }
                ph += 0.5
            }
            return best
        }
        picked = picked.map { p in
            var best = (bpm: p.bpm, fit: gridFit(p.bpm).sum)
            var b = p.bpm - 0.4
            while b <= p.bpm + 0.4 {
                let f = gridFit(b).sum
                if f > best.fit { best = (b, f) }
                b += 0.02
            }
            return (best.bpm, p.s)
        }
        return picked.map { p in
            let period = fr * 60 / p.bpm
            var bestPhase = 0.0, bestSum: Float = -1
            var ph = 0.0
            while ph < period {
                var sum: Float = 0
                var t = ph
                while Int(t) < onset.count { sum += onset[Int(t)]; t += period }
                if sum > bestSum { bestSum = sum; bestPhase = ph }
                ph += 0.5
            }
            let centre = Double(hop) / 2 / rate
            return .init(bpm: (p.bpm * 100).rounded() / 100, firstBeat: bestPhase / fr + centre, confidence: max(0, p.s / top))
        }
    }

    // Krumhansl–Kessler key profiles
    static let majorProfile = [6.35, 2.23, 3.48, 2.33, 4.38, 4.09, 2.52, 5.19, 2.39, 3.66, 2.29, 2.88]
    static let minorProfile = [6.33, 2.68, 3.52, 5.38, 2.60, 3.53, 2.54, 4.75, 3.98, 2.69, 3.34, 3.17]

    static func keyGuesses(_ hist: [Double]) -> [VocalAnalysis.KeyGuess] {
        guard hist.reduce(0, +) > 0 else { return [] }
        func corr(_ a: [Double], _ b: [Double]) -> Double {
            let ma = a.reduce(0, +) / 12, mb = b.reduce(0, +) / 12
            var num = 0.0, da = 0.0, db = 0.0
            for i in 0..<12 { num += (a[i] - ma) * (b[i] - mb); da += pow(a[i] - ma, 2); db += pow(b[i] - mb, 2) }
            return num / max(sqrt(da * db), 1e-9)
        }
        var out: [VocalAnalysis.KeyGuess] = []
        for root in 0..<12 {
            for minor in [false, true] {
                let prof = minor ? minorProfile : majorProfile
                let rotated = (0..<12).map { prof[(($0 - root) % 12 + 12) % 12] }
                out.append(.init(key: MusicalKey(root: root, minor: minor), score: corr(hist, rotated)))
            }
        }
        return Array(out.sorted { $0.score > $1.score }.prefix(4))
    }
}

/// Chords that fit a sung melody, bar by bar.
enum ChordFinder {
    enum Style: String, CaseIterable, Codable { case follow, simple, rich }

    /// Pitch-class weights of the melody inside each bar. `barStart(i)` gives bar i's start in file seconds.
    static func barProfiles(_ a: VocalAnalysis, bars: Int, barStart: (Int) -> Double, barSeconds: Double) -> [[Double]] {
        (0..<bars).map { i in
            var w = [Double](repeating: 0, count: 12)
            let f0 = max(0, Int(barStart(i) / a.frameSeconds)), f1 = min(a.pitch.count, Int((barStart(i) + barSeconds) / a.frameSeconds))
            if f0 < f1 {
                for f in f0..<f1 { if let p = a.pitch[f] { w[((Int(p.rounded()) % 12) + 12) % 12] += Double(a.energy[f]) } }
            }
            return w
        }
    }

    static func palette(_ key: MusicalKey, style: Style) -> [Chord] {
        let triads: [Chord] = key.minor
            ? [.init(degree: 0, quality: .min), .init(degree: 3, quality: .maj), .init(degree: 5, quality: .min),
               .init(degree: 7, quality: .min), .init(degree: 8, quality: .maj), .init(degree: 10, quality: .maj)]
            : [.init(degree: 0, quality: .maj), .init(degree: 2, quality: .min), .init(degree: 4, quality: .min),
               .init(degree: 5, quality: .maj), .init(degree: 7, quality: .maj), .init(degree: 9, quality: .min)]
        switch style {
        case .simple:
            let keep: Set<Int> = key.minor ? [0, 5, 8, 10] : [0, 5, 7, 9]
            return triads.filter { keep.contains($0.degree) }
        case .follow: return triads
        case .rich:
            return triads.map { c in
                var c = c
                c.quality = c.quality == .min ? .min7 : (c.degree == 7 && !key.minor ? .dom7 : .maj7)
                return c
            }
        }
    }

    /// Viterbi over bars: chords whose tones match what was sung, preferring home chords and smooth changes.
    /// How well a chord fits the pitch-class weights `w` sung over it (higher is better), with a small bonus for home chords.
    static func fit(_ w: [Double], _ c: Chord, key: MusicalKey) -> Double {
        let home: Double
        switch c.degree { case 0: home = 0.12; case 5, 7, 8, 9: home = 0.06; default: home = 0 }
        let total = w.reduce(0, +)
        guard total > 0 else { return home * 0.5 }
        let iv = c.quality.intervals
        var s = 0.0
        for pc in 0..<12 where w[pc] > 0 {
            let rel = ((pc - c.root(in: key)) % 12 + 12) % 12
            if rel == 0 { s += w[pc] * 1.0 } else if rel == iv[1] { s += w[pc] * 0.9 } else if rel == 7 { s += w[pc] * 0.8 }
            else if iv.count > 3, rel == iv[3] { s += w[pc] * 0.5 } else { s -= w[pc] * 0.35 }
        }
        return s / total + home
    }

    static func chords(_ profiles: [[Double]], key: MusicalKey, style: Style) -> [Chord] {
        let pal = palette(key, style: style)
        guard !profiles.isEmpty, !pal.isEmpty else { return [] }
        func emit(_ w: [Double], _ c: Chord) -> Double { fit(w, c, key: key) }
        let stay = style == .simple ? 0.08 : 0.03
        var score = pal.map { emit(profiles[0], $0) + ($0.degree == 0 ? 0.1 : 0) }
        var back: [[Int]] = []
        for b in 1..<profiles.count {
            var next = [Double](repeating: -.infinity, count: pal.count)
            var ptr = [Int](repeating: 0, count: pal.count)
            for j in pal.indices {
                for i in pal.indices {
                    let v = score[i] + (i == j ? stay : 0)
                    if v > next[j] { next[j] = v; ptr[j] = i }
                }
                next[j] += emit(profiles[b], pal[j])
            }
            back.append(ptr)
            score = next
        }
        var j = score.indices.max { score[$0] < score[$1] } ?? 0
        var path = [j]
        for ptr in back.reversed() { j = ptr[j]; path.append(j) }
        return path.reversed().map { pal[$0] }
    }
}
