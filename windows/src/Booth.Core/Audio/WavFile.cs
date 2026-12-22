using System.Buffers.Binary;
using System.Text;

namespace Booth.Core.Audio;

/// Float audio, one array per channel.
public sealed class AudioBuffer(int sampleRate, float[][] channels)
{
    public int SampleRate { get; } = sampleRate;
    public float[][] Channels { get; } = channels;
    public int Length => Channels.Length == 0 ? 0 : Channels[0].Length;
    public double Seconds => (double)Length / SampleRate;

    public static AudioBuffer Silence(int sampleRate, int channels, int length) =>
        new(sampleRate, Enumerable.Range(0, channels).Select(_ => new float[length]).ToArray());

    public float[] Mono()
    {
        if (Channels.Length == 1) return (float[])Channels[0].Clone();
        var m = new float[Length];
        foreach (var ch in Channels)
            for (var i = 0; i < m.Length; i++) m[i] += ch[i] / Channels.Length;
        return m;
    }

    public float Peak() => Channels.Length == 0 ? 0 : Channels.Max(c => c.Length == 0 ? 0 : c.Max(MathF.Abs));

    public void Gain(float g)
    {
        foreach (var ch in Channels)
            for (var i = 0; i < ch.Length; i++) ch[i] *= g;
    }

    /// Scales so the loudest sample sits at targetDb (dBFS).
    public void NormalizePeak(double targetDb)
    {
        var p = Peak();
        if (p < 1e-6f) return;
        Gain((float)(Math.Pow(10, targetDb / 20) / p));
    }
}

/// Reads and writes RIFF WAVE files (PCM 16/24/32-bit and 32-bit float).
public static class WavFile
{
    public static AudioBuffer Read(string path) => Read(File.ReadAllBytes(path));

    public static AudioBuffer Read(byte[] d)
    {
        if (d.Length < 12 || Encoding.ASCII.GetString(d, 0, 4) != "RIFF" || Encoding.ASCII.GetString(d, 8, 4) != "WAVE")
            throw new InvalidDataException("not a WAV file");
        int format = 0, channels = 0, rate = 0, bits = 0;
        var o = 12;
        while (o + 8 <= d.Length)
        {
            var id = Encoding.ASCII.GetString(d, o, 4);
            var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(o + 4));
            var body = o + 8;
            if (id == "fmt ")
            {
                format = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(body));
                channels = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(body + 2));
                rate = (int)BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(body + 4));
                bits = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(body + 14));
                if (format == 0xFFFE && size >= 26) format = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(body + 24));
            }
            else if (id == "data")
            {
                if (channels == 0) throw new InvalidDataException("WAV data before fmt");
                size = Math.Min(size, d.Length - body);
                var bps = bits / 8;
                var frames = size / (bps * channels);
                var output = Enumerable.Range(0, channels).Select(_ => new float[frames]).ToArray();
                var span = d.AsSpan(body);
                for (var f = 0; f < frames; f++)
                    for (var c = 0; c < channels; c++)
                    {
                        var s = span.Slice((f * channels + c) * bps, bps);
                        output[c][f] = (format, bits) switch
                        {
                            (3, 32) => BinaryPrimitives.ReadSingleLittleEndian(s),
                            (1, 16) => BinaryPrimitives.ReadInt16LittleEndian(s) / 32768f,
                            (1, 24) => ((s[0] | (s[1] << 8) | (s[2] << 16)) << 8 >> 8) / 8388608f,
                            (1, 32) => BinaryPrimitives.ReadInt32LittleEndian(s) / 2147483648f,
                            (1, 8) => (s[0] - 128) / 128f,
                            _ => throw new InvalidDataException($"unsupported WAV format {format}/{bits}-bit"),
                        };
                    }
                return new AudioBuffer(rate, output);
            }
            o = body + size + (size & 1);
        }
        throw new InvalidDataException("WAV has no data chunk");
    }

    /// Length in seconds from the header only.
    public static double DurationSeconds(string path)
    {
        using var f = File.OpenRead(path);
        var head = new byte[Math.Min(f.Length, 1 << 16)];
        f.ReadExactly(head);
        int channels = 0, rate = 0, bits = 0;
        var o = 12;
        while (o + 8 <= head.Length)
        {
            var id = Encoding.ASCII.GetString(head, o, 4);
            var size = (long)BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(o + 4));
            if (id == "fmt ")
            {
                channels = BinaryPrimitives.ReadUInt16LittleEndian(head.AsSpan(o + 10));
                rate = (int)BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(o + 12));
                bits = BinaryPrimitives.ReadUInt16LittleEndian(head.AsSpan(o + 22));
            }
            else if (id == "data")
            {
                size = Math.Min(size, f.Length - o - 8);
                return channels * bits * rate == 0 ? 0 : size / (double)(channels * bits / 8) / rate;
            }
            o += 8 + (int)size + (int)(size & 1);
        }
        return 0;
    }

    public static void Write(string path, AudioBuffer buf, int bits = 24)
    {
        var ch = buf.Channels.Length;
        var bps = bits / 8;
        var dataSize = buf.Length * ch * bps;
        var d = new byte[44 + dataSize];
        Encoding.ASCII.GetBytes("RIFF").CopyTo(d, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(4), (uint)(36 + dataSize));
        Encoding.ASCII.GetBytes("WAVEfmt ").CopyTo(d, 8);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(16), 16);
        BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(20), (ushort)(bits == 32 ? 3 : 1));
        BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(22), (ushort)ch);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(24), (uint)buf.SampleRate);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(28), (uint)(buf.SampleRate * ch * bps));
        BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(32), (ushort)(ch * bps));
        BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(34), (ushort)bits);
        Encoding.ASCII.GetBytes("data").CopyTo(d, 36);
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(40), (uint)dataSize);
        var o = 44;
        for (var f = 0; f < buf.Length; f++)
            for (var c = 0; c < ch; c++)
            {
                var v = bits == 32 ? buf.Channels[c][f] : Math.Clamp(buf.Channels[c][f], -1f, 1f);   // float has room above full scale
                var s = d.AsSpan(o);
                switch (bits)
                {
                    case 16: BinaryPrimitives.WriteInt16LittleEndian(s, (short)Math.Round(v * 32767)); break;
                    case 24:
                        var i = (int)Math.Round(v * 8388607);
                        s[0] = (byte)i; s[1] = (byte)(i >> 8); s[2] = (byte)(i >> 16);
                        break;
                    case 32: BinaryPrimitives.WriteSingleLittleEndian(s, v); break;
                    default: throw new ArgumentException("bits must be 16, 24 or 32");
                }
                o += bps;
            }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllBytes(path, d);
    }
}
