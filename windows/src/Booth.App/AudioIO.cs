using NAudio.Wave;

namespace Booth.App;

/// Playback and microphone recording through Windows audio (NAudio). Booth records the vocal itself,
/// because FL Studio can't be told to record from outside.
public sealed class AudioIO : IDisposable
{
    WaveOutEvent? output;
    AudioFileReader? reader;
    WaveInEvent? input;
    WaveFileWriter? writer;

    public bool IsWindows => OperatingSystem.IsWindows();
    public bool Playing => output?.PlaybackState == PlaybackState.Playing;
    public bool Recording => input is not null;
    public event Action? Stopped;
    /// Input level 0..1, for the meter.
    public event Action<float>? Level;

    public TimeSpan Position => reader?.CurrentTime ?? TimeSpan.Zero;

    public void Play(string file, TimeSpan? from = null)
    {
        StopPlayback();
        if (!IsWindows || !File.Exists(file)) return;
        reader = new AudioFileReader(file);
        if (from is { } f) reader.CurrentTime = f;
        output = new WaveOutEvent { DesiredLatency = 120 };
        output.Init(reader);
        output.PlaybackStopped += (_, _) => Stopped?.Invoke();
        output.Play();
    }

    public void StopPlayback()
    {
        output?.Stop();
        output?.Dispose();
        output = null;
        reader?.Dispose();
        reader = null;
    }

    /// Starts recording the default microphone to a 48 kHz mono 24-bit WAV.
    public void StartRecording(string file)
    {
        if (!IsWindows) throw new PlatformNotSupportedException("Recording needs Windows.");
        StopRecording();
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        input = new WaveInEvent { WaveFormat = new WaveFormat(48000, 16, 1), BufferMilliseconds = 50 };
        writer = new WaveFileWriter(file, input.WaveFormat);
        input.DataAvailable += (_, e) =>
        {
            writer?.Write(e.Buffer, 0, e.BytesRecorded);
            var peak = 0f;
            for (var i = 0; i + 1 < e.BytesRecorded; i += 2)
                peak = Math.Max(peak, Math.Abs(BitConverter.ToInt16(e.Buffer, i) / 32768f));
            Level?.Invoke(peak);
        };
        input.StartRecording();
    }

    public void StopRecording()
    {
        input?.StopRecording();
        input?.Dispose();
        input = null;
        writer?.Dispose();
        writer = null;
    }

    public void Dispose()
    {
        StopRecording();
        StopPlayback();
    }
}
