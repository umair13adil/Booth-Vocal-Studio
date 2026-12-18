import AVFoundation
import Foundation

/// Listens to the mic while Ardour records, to draw the live pitch lane and score the take.
/// Ardour does the real recording; this only reads the same input for feedback.
@MainActor
final class PitchMonitor: ObservableObject {
    @Published var pitches: [Double?] = []   // MIDI note numbers (fractional), newest last
    @Published var level: Double = 0
    @Published var running = false
    @Published var denied = false

    private let engine = AVAudioEngine()
    private var voiced = 0
    private var inKey = 0
    var key: MusicalKey = MusicalKey(root: 9, minor: true)
    static let capacity = 120

    var score: Int? { voiced > 20 ? Int((Double(inKey) / Double(voiced) * 100).rounded()) : nil }

    func start() {
        guard !running else { return }
        switch AVCaptureDevice.authorizationStatus(for: .audio) {
        case .authorized: begin()
        case .notDetermined:
            AVCaptureDevice.requestAccess(for: .audio) { ok in
                Task { @MainActor in if ok { self.begin() } else { self.denied = true } }
            }
        default: denied = true
        }
    }

    private func begin() {
        voiced = 0; inKey = 0; pitches = []
        let input = engine.inputNode
        let format = input.outputFormat(forBus: 0)
        guard format.sampleRate > 0 else { return }
        let rate = format.sampleRate
        input.installTap(onBus: 0, bufferSize: 2048, format: format) { [weak self] buffer, _ in
            guard let ch = buffer.floatChannelData?[0] else { return }
            let n = Int(buffer.frameLength)
            let samples = Array(UnsafeBufferPointer(start: ch, count: n))
            let rms = sqrt(samples.reduce(0) { $0 + Double($1 * $1) } / Double(max(n, 1)))
            let f = rms > 0.01 ? PitchDetector.frequency(samples, sampleRate: rate) : nil
            Task { @MainActor in self?.push(f, rms) }
        }
        do {
            try engine.start()
            running = true
        } catch {
            input.removeTap(onBus: 0)
        }
    }

    func stop() {
        guard running else { return }
        engine.inputNode.removeTap(onBus: 0)
        engine.stop()
        running = false
    }

    private func push(_ freq: Double?, _ rms: Double) {
        level = min(1, rms * 8)
        var note: Double?
        if let f = freq {
            let m = 69 + 12 * log2(f / 440)
            note = m
            voiced += 1
            if PitchDetector.isInKey(m, key) { inKey += 1 }
        }
        pitches.append(note)
        if pitches.count > PitchMonitor.capacity { pitches.removeFirst(pitches.count - PitchMonitor.capacity) }
    }
}

enum PitchDetector {
    /// Autocorrelation pitch estimate for singing (70–1000 Hz). Returns nil when unvoiced.
    static func frequency(_ x: [Float], sampleRate: Double) -> Double? {
        let n = x.count
        let minLag = Int(sampleRate / 1000), maxLag = min(Int(sampleRate / 70), n / 2)
        guard maxLag > minLag else { return nil }
        var energy: Float = 0
        for i in 0..<(n - maxLag) { energy += x[i] * x[i] }
        guard energy > 0 else { return nil }
        var best = 0, bestVal: Float = 0
        var corr = [Float](repeating: 0, count: maxLag + 1)
        for lag in minLag...maxLag {
            var s: Float = 0
            for i in 0..<(n - maxLag) { s += x[i] * x[i + lag] }
            corr[lag] = s
            if s > bestVal { bestVal = s; best = lag }
        }
        guard best > minLag, bestVal / energy > 0.5 else { return nil }
        // parabolic interpolation
        let a = corr[best - 1], b = corr[best], c = best < maxLag ? corr[best + 1] : b
        let denom = a - 2 * b + c
        let shift = denom != 0 ? Double((a - c) / (2 * denom)) : 0
        return sampleRate / (Double(best) + shift)
    }

    /// Within 50 cents of a note of the key's scale.
    static func isInKey(_ midi: Double, _ key: MusicalKey) -> Bool {
        let nearest = Int(midi.rounded())
        guard abs(midi - Double(nearest)) <= 0.5 else { return false }
        let scale = key.minor ? [0, 2, 3, 5, 7, 8, 10] : [0, 2, 4, 5, 7, 9, 11]
        let pc = ((nearest - key.root) % 12 + 12) % 12
        return scale.contains(pc)
    }
}
