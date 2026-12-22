using System.Text;

namespace Booth.Core.FLStudio;

/// What FL Studio says it is doing. `Title` is FL's window title, which names the open project.
public sealed record FlLiveStatus(int Seq, bool Playing, bool SongMode, double Position, double Length, string Title);

/// The messages between Booth and its FL Studio script (scripts/fl-studio/BoothTransport, which documents the bytes).
public static class FlLiveProtocol
{
    public const byte Play = 1, Stop = 2, Seek = 3, Status = 4, Reply = 0x41;
    static readonly byte[] Header = [0xF0, 0x7D, 0x42, 0x54];

    public static byte[] Request(byte command, int seq, double? seconds = null)
    {
        var m = new List<byte>(Header) { command, (byte)(seq & 0x7F) };
        if (seconds is { } s)
        {
            var ms = (int)Math.Clamp(Math.Round(s * 1000), 0, (1 << 28) - 1);
            for (var shift = 21; shift >= 0; shift -= 7) m.Add((byte)((ms >> shift) & 0x7F));
        }
        m.Add(0xF7);
        return [.. m];
    }

    /// FL's status, or null for any other message.
    public static FlLiveStatus? ParseStatus(ReadOnlySpan<byte> m)
    {
        if (m.Length < 16 || m[^1] != 0xF7 || !m[..4].SequenceEqual(Header) || m[4] != Reply) return null;
        var nibbles = m[15..^1];
        var title = new byte[nibbles.Length / 2];
        for (var i = 0; i < title.Length; i++) title[i] = (byte)((nibbles[2 * i] << 4) | (nibbles[2 * i + 1] & 0x0F));
        return new(m[5], (m[6] & 1) != 0, (m[6] & 2) != 0, Seconds(m[7..11]), Seconds(m[11..15]), Encoding.UTF8.GetString(title));
    }

    static double Seconds(ReadOnlySpan<byte> b) => ((b[0] << 21) | (b[1] << 14) | (b[2] << 7) | b[3]) / 1000.0;

    /// Whether the project open in FL is `project` (its file name without .flp): yes, no, or null when FL's
    /// window title doesn't name a project.
    public static bool? IsOpen(string title, string project)
    {
        title = title.Trim().TrimEnd('*').Trim();
        var flp = title.LastIndexOf(".flp", StringComparison.OrdinalIgnoreCase);
        if (flp >= 0)
        {
            var name = title[..flp];
            name = name[(name.LastIndexOfAny(['\\', '/']) + 1)..];
            return Same(name, project) || name.EndsWith(" - " + project, StringComparison.OrdinalIgnoreCase);
        }
        if (Same(title, project) || title.StartsWith(project + " - ", StringComparison.OrdinalIgnoreCase)
            || title.EndsWith(" - " + project, StringComparison.OrdinalIgnoreCase)) return true;
        return title.Length == 0 || (title.StartsWith("FL Studio", StringComparison.OrdinalIgnoreCase) && !title.Contains(" - ")) ? null : false;
    }

    static bool Same(string a, string b) => a.Trim().Equals(b.Trim(), StringComparison.OrdinalIgnoreCase);
}
