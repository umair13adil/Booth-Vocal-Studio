using System.Diagnostics;
using Booth.Core.Audio;
using Booth.Core.Jam;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Booth.App;

/// Live jamming audio on Windows: the band's synth out through WASAPI (shared mode, low latency) and the mic in,
/// pitch-tracked for the band and recorded to a WAV.
public sealed class JamAudio : IDisposable
{
    WasapiOut? output;
    WaveInEvent? input;
    WaveFileWriter? writer;
    readonly object gate = new();
    readonly float[] window = new float[2048];
    int filled;
    long micStart, outStart;
    const int MicRate = 48000;
    const int OutputLatencyMs = 40;

    public JamBand? Band { get; private set; }
    public string? VocalFile { get; private set; }
    /// Each mic pitch reading (MIDI or NaN), for the pitch lane.
    public event Action<double, float>? Frame;
    /// The mic's peak (0..1) and how many seconds it covers.
    public event Action<float, double>? Level;

    /// Starts the band and the mic. The band runs at the output device's own rate.
    public void Start(JamSetup setup, string vocalFile, Action<JamBar> onBar, IEnumerable<JamPart> muted)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Live jamming needs Windows audio.");
        if (WaveInEvent.DeviceCount == 0) throw new InvalidOperationException("Booth can't find a microphone. Check Windows Settings › Privacy › Microphone.");
        Stop();
        using (var en = new MMDeviceEnumerator())
        {
            var mix = en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia).AudioClient.MixFormat;
            Band = new JamBand(setup, mix.SampleRate);
            Band.BarPlanned += onBar;
            foreach (var p in muted) Band.SetMuted(p, true);
            output = new WasapiOut(AudioClientShareMode.Shared, true, OutputLatencyMs);
            output.Init(new BandProvider(Band, mix.SampleRate, Math.Max(1, mix.Channels)));
        }

        Directory.CreateDirectory(Path.GetDirectoryName(vocalFile)!);
        VocalFile = vocalFile;
        input = new WaveInEvent { DeviceNumber = AudioIO.MicDevice, WaveFormat = new WaveFormat(MicRate, 16, 1), BufferMilliseconds = 20 };
        writer = new WaveFileWriter(vocalFile, input.WaveFormat);
        filled = 0;
        input.DataAvailable += OnMic;
        micStart = Stopwatch.GetTimestamp();
        input.StartRecording();
        outStart = Stopwatch.GetTimestamp();
        output.Play();
    }

    void OnMic(object? sender, WaveInEventArgs e)
    {
        lock (gate) writer?.Write(e.Buffer, 0, e.BytesRecorded);
        var peak = 0f;
        for (var i = 0; i + 1 < e.BytesRecorded; i += 2) peak = Math.Max(peak, Math.Abs(BitConverter.ToInt16(e.Buffer, i) / 32768f));
        Level?.Invoke(peak, e.BytesRecorded / 2.0 / MicRate);
        for (var i = 0; i + 1 < e.BytesRecorded; i += 2)
        {
            window[filled++] = BitConverter.ToInt16(e.Buffer, i) / 32768f;
            if (filled < window.Length) continue;
            double rms = 0;
            foreach (var s in window) rms += s * s;
            rms = Math.Sqrt(rms / window.Length);
            var hz = rms > 0.01 ? PitchDetector.Frequency(window, MicRate) : null;
            double? midi = hz is { } f ? 69 + 12 * Math.Log2(f / 440) : null;
            Band?.Hear(new JamFrame(midi, rms));
            Frame?.Invoke(midi ?? double.NaN, (float)Math.Min(1, rms * 8));
            // slide by half a window: a reading about every 21 ms
            Array.Copy(window, window.Length / 2, window, 0, window.Length / 2);
            filled = window.Length / 2;
        }
    }

    /// Seconds of recorded audio before bar 1, beat 1, as the singer heard it.
    public double VocalLead =>
        (double)(outStart - micStart) / Stopwatch.Frequency + JamBand.LeadIn + OutputLatencyMs / 1000.0;

    public void Stop()
    {
        output?.Stop();
        output?.Dispose();
        output = null;
        if (input is not null)
        {
            input.DataAvailable -= OnMic;
            input.StopRecording();
            input.Dispose();
            input = null;
        }
        lock (gate)
        {
            writer?.Dispose();
            writer = null;
        }
    }

    public void Dispose() => Stop();

    /// The band as an IEEE-float stream in the device's own format (mono band copied to every channel).
    sealed class BandProvider(JamBand band, int rate, int channels) : ISampleProvider
    {
        float[] mono = [];
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(rate, channels);

        public int Read(float[] buffer, int offset, int count)
        {
            var frames = count / channels;
            if (mono.Length < frames) mono = new float[frames];
            band.Render(mono, 0, frames);
            for (var i = 0; i < frames; i++)
                for (var c = 0; c < channels; c++) buffer[offset + i * channels + c] = mono[i];
            return frames * channels;
        }
    }
}
