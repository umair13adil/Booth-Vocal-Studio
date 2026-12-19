using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Booth.Core.FLStudio;

/// Watches the FL Studio processes while Booth's FL64 /R render runs.
///
/// FL Studio is single-instance: if the singer opens FL Studio (or double-clicks an .flp) while Booth renders,
/// the new FL64 hands its command line to the running render instance and exits. The render instance then
/// closes once it has rendered, and to the singer FL Studio "quits" on its own. This records any such launch,
/// with what it asked to open, so Booth can open FL Studio again afterwards.
public sealed class FlRenderWatch(int renderPid)
{
    readonly HashSet<int> seen = [renderPid];
    readonly HashSet<int> singerPids = [];

    /// The singer started FL Studio during the render.
    public bool SingerOpenedFl => singerPids.Count > 0;

    /// What the singer's FL Studio was asked to open (arguments after FL64.exe), if it could be read.
    public string? SingerArgs { get; private set; }

    public void Poll(IEnumerable<(int Pid, string? CommandLine)> flProcesses)
    {
        foreach (var (pid, cmd) in flProcesses)
        {
            if (!seen.Add(pid)) continue;
            // Another render (Booth's own or a script's) is not the singer.
            if (cmd is not null && IsRender(cmd)) continue;
            singerPids.Add(pid);
            if (cmd is not null && ArgumentsOf(cmd) is { Length: > 0 } args) SingerArgs = args;
        }
    }

    /// After the render: open FL again only if the singer opened it and no FL Studio is left running
    /// (if their FL started as its own instance, it is still open and needs nothing).
    public bool ShouldReopen(bool anyFlRunningNow) => SingerOpenedFl && !anyFlRunningNow;

    public static bool IsRender(string commandLine) =>
        SplitArgs(ArgumentsOf(commandLine)).Any(a => a.Equals("/R", StringComparison.OrdinalIgnoreCase));

    /// The command line without the program: `"C:\...\FL64.exe" "song.flp"` → `"song.flp"`.
    public static string ArgumentsOf(string commandLine)
    {
        var s = commandLine.TrimStart();
        if (s.StartsWith('"'))
        {
            var end = s.IndexOf('"', 1);
            return end < 0 ? "" : s[(end + 1)..].Trim();
        }
        var sp = s.IndexOf(' ');
        return sp < 0 ? "" : s[(sp + 1)..].Trim();
    }

    static IEnumerable<string> SplitArgs(string args)
    {
        var cur = new System.Text.StringBuilder();
        var quoted = false;
        foreach (var ch in args)
        {
            if (ch == '"') { quoted = !quoted; continue; }
            if (ch == ' ' && !quoted)
            {
                if (cur.Length > 0) { yield return cur.ToString(); cur.Clear(); }
                continue;
            }
            cur.Append(ch);
        }
        if (cur.Length > 0) yield return cur.ToString();
    }
}

/// Windows calls Booth needs for FL Studio's processes.
static class NativeProcess
{
    public const int SwShowMinNoActive = 7;

    [DllImport("user32.dll")]
    public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("ntdll.dll")]
    static extern int NtQueryInformationProcess(IntPtr process, int infoClass, IntPtr info, int length, out int returned);

    const int ProcessCommandLineInformation = 60;   // Windows 8.1 and newer

    /// The process's command line, or null if it can't be read (gone, or not ours to read).
    public static string? CommandLine(Process p)
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            var h = p.Handle;
            NtQueryInformationProcess(h, ProcessCommandLineInformation, IntPtr.Zero, 0, out var need);
            if (need <= 0) return null;
            var buf = Marshal.AllocHGlobal(need);
            try
            {
                if (NtQueryInformationProcess(h, ProcessCommandLineInformation, buf, need, out _) != 0) return null;
                // UNICODE_STRING { ushort Length; ushort MaximumLength; PWSTR Buffer } (Buffer is pointer-aligned)
                var bytes = (ushort)Marshal.ReadInt16(buf);
                var text = Marshal.ReadIntPtr(buf, IntPtr.Size);
                return text == IntPtr.Zero ? null : Marshal.PtrToStringUni(text, bytes / 2);
            }
            finally
            {
                Marshal.FreeHGlobal(buf);
            }
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }
}
