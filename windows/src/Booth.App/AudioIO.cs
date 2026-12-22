using Booth.Core.Audio;
using NAudio.Wave;

namespace Booth.App;

/// Playback, the microphone, and the live pitch monitor, through Windows audio (NAudio).
/// Booth records the vocal itself, because FL Studio can't be told to record from outside.
public sealed class AudioIO : IDisposable
{
    WaveOutEvent? output;
    AudioFileReader? reader;
    WaveInEvent? input;
    WaveFileWriter? writer;
    readonly object gate = new();
    readonly float[] window = new float[2048];
    int filled;

    public bool IsWindows => OperatingSystem.IsWindows();
    public bool Playing => output?.PlaybackState == PlaybackState.Playing;
    public bool Recording => writer is not null;
    public bool Listening => input is not null;
    public string? PlayingFile { get; private set; }
    public event Action? Stopped;
    /// Input level 0..1, for the meter.
    public event Action<float>? Level;
    /// Live sung pitches land here while the mic is open.
    public PitchBuffer Pitch { get; } = new();

    float volume = 1f;
    /// Playback volume 0..1 (Booth's own output, not the Windows mixer).
    public float Volume
    {
        get => volume;
        set { volume = Math.Clamp(value, 0f, 1f); if (reader is not null) reader.Volume = volume; }
    }

    /// Moves the playhead of what's playing now, without restarting it.
    public void Seek(TimeSpan to)
    {
        if (reader is null) return;
        var max = reader.TotalTime - TimeSpan.FromMilliseconds(50);
        reader.CurrentTime = to < TimeSpan.Zero ? TimeSpan.Zero : to > max ? max : to;
    }

    public TimeSpan Position => reader?.CurrentTime ?? TimeSpan.Zero;
    public TimeSpan Length => reader?.TotalTime ?? TimeSpan.Zero;

    /// The microphones Windows offers, first the one Booth uses unless another is picked.
    public static string[] Mics()
    {
        if (!OperatingSystem.IsWindows()) return [];
        var names = new List<string>();
        for (var i = 0; i < WaveInEvent.DeviceCount; i++)
        {
            try { names.Add(WaveInEvent.GetCapabilities(i).ProductName); }
            catch (NAudio.MmException) { names.Add($"Microphone {i + 1}"); }
        }
        return [.. names];
    }

    /// The microphone picked in setup (its Windows name), used for takes and for jamming.
    public static string? PreferredMic { get; set; }
    public static int MicDevice => PreferredMic is { } name ? Math.Max(0, Array.IndexOf(Mics(), name)) : 0;

    public static string MicName
    {
        get
        {
            try { return OperatingSystem.IsWindows() && WaveInEvent.DeviceCount > 0 ? WaveInEvent.GetCapabilities(MicDevice).ProductName : "No microphone"; }
            catch { return "Microphone"; }
        }
    }

    public void Play(string file, TimeSpan? from = null)
    {
        StopPlayback();
        if (!IsWindows || !File.Exists(file)) return;
        reader = new AudioFileReader(file);
        if (from is { } f && f < reader.TotalTime) reader.CurrentTime = f;
        reader.Volume = volume;
        output = new WaveOutEvent { DesiredLatency = 120 };
        output.Init(reader);
        output.PlaybackStopped += (_, _) => Stopped?.Invoke();
        output.Play();
        PlayingFile = file;
    }

    public void StopPlayback()
    {
        output?.Stop();
        output?.Dispose();
        output = null;
        reader?.Dispose();
        reader = null;
        PlayingFile = null;
    }

    /// Opens the picked microphone (48 kHz mono) for the pitch lane. Recording writes the same input to a file.
    public void StartListening()
    {
        if (!IsWindows || input is not null || WaveInEvent.DeviceCount == 0) return;
        var rate = 48000;
        input = new WaveInEvent { DeviceNumber = MicDevice, WaveFormat = new WaveFormat(rate, 16, 1), BufferMilliseconds = 30 };
        input.DataAvailable += (_, e) =>
        {
            lock (gate) writer?.Write(e.Buffer, 0, e.BytesRecorded);
            var peak = 0f;
            for (var i = 0; i + 1 < e.BytesRecorded; i += 2)
            {
                var v = BitConverter.ToInt16(e.Buffer, i) / 32768f;
                peak = Math.Max(peak, Math.Abs(v));
                window[filled++] = v;
                if (filled == window.Length)
                {
                    double rms = 0;
                    foreach (var s in window) rms += s * s;
                    rms = Math.Sqrt(rms / window.Length);
                    var hz = rms > 0.01 ? PitchDetector.Frequency(window, rate) : null;
                    Pitch.Push(hz is { } f ? 69 + 12 * Math.Log2(f / 440) : double.NaN);
                    filled = 0;
                }
            }
            Level?.Invoke(peak);
        };
        try { input.StartRecording(); }
        catch { input.Dispose(); input = null; }
    }

    public void StopListening()
    {
        StopRecording();
        input?.StopRecording();
        input?.Dispose();
        input = null;
    }

    /// Starts writing the microphone to a 48 kHz mono 16-bit WAV.
    public void StartRecording(string file)
    {
        if (!IsWindows) throw new PlatformNotSupportedException("Recording needs Windows.");
        StartListening();
        if (input is null) throw new InvalidOperationException("Booth can't find a microphone. Check Windows Settings › Privacy › Microphone.");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        lock (gate) writer = new WaveFileWriter(file, input.WaveFormat);
        Pitch.Clear();
    }

    public void StopRecording()
    {
        lock (gate)
        {
            writer?.Dispose();
            writer = null;
        }
    }

    /// Any audio Windows can read (WAV, MP3, M4A, …) as a WAV file Booth can work with.
    public static string ToWav(string path, string folder)
    {
        if (path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)) return path;
        if (!OperatingSystem.IsWindows()) throw new InvalidOperationException("Booth reads WAV files here. Export the audio as WAV first.");
        Directory.CreateDirectory(folder);
        var dst = Path.Combine(folder, Path.GetFileNameWithoutExtension(path) + ".wav");
        using var r = new MediaFoundationReader(path);
        WaveFileWriter.CreateWaveFile(dst, r);
        return dst;
    }

    public void Dispose()
    {
        StopListening();
        StopPlayback();
    }
}
