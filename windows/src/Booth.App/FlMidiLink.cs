using System.Runtime.InteropServices;
using Booth.Core.FLStudio;
using NAudio.Midi;

namespace Booth.App;

/// The two virtual MIDI ports (made in loopMIDI) between Booth and its FL Studio script.
public sealed class FlMidiLink : IFlLiveLink, IDisposable
{
    readonly SysexOut output;
    readonly MidiIn input;
    public event Action<byte[]>? Received;

    FlMidiLink(int toFl, int fromFl)
    {
        output = new SysexOut(toFl);
        try
        {
            input = new MidiIn(fromFl);
            input.SysexMessageReceived += (_, e) => Received?.Invoke(e.SysexBytes);
            input.CreateSysexBuffers(1024, 8);
            input.Start();
        }
        catch
        {
            input?.Dispose();
            output.Dispose();
            throw;
        }
    }

    /// Both ports exist on this PC, which is how Booth knows live playback was set up.
    public static bool Available(string toFl, string fromFl) => Find(toFl, fromFl) is not null;

    /// Null when a port is missing or another app holds it.
    public static FlMidiLink? Open(string toFl, string fromFl)
    {
        try { return Find(toFl, fromFl) is var (o, i) ? new FlMidiLink(o, i) : null; }
        catch (NAudio.MmException) { return null; }
    }

    static (int Out, int In)? Find(string toFl, string fromFl)
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            var o = Enumerable.Range(0, MidiOut.NumberOfDevices).Where(i => Is(MidiOut.DeviceInfo(i).ProductName, toFl)).ToList();
            var n = Enumerable.Range(0, MidiIn.NumberOfDevices).Where(i => Is(MidiIn.DeviceInfo(i).ProductName, fromFl)).ToList();
            return o.Count > 0 && n.Count > 0 ? (o[0], n[0]) : null;
        }
        catch (NAudio.MmException) { return null; }
    }

    static bool Is(string port, string want) => port.Trim().Equals(want.Trim(), StringComparison.OrdinalIgnoreCase);

    /// A port that has gone away shows up as FL no longer answering, so a failed send needs nothing here.
    public void Send(byte[] message)
    {
        output.Send(message);
    }

    public void Dispose()
    {
        try { input.Stop(); input.Dispose(); } catch (NAudio.MmException) { }
        output.Dispose();
    }
}

/// Sends SysEx through winmm. NAudio's MidiOut.SendBuffer frees the message without waiting for the driver to finish with it.
sealed class SysexOut : IDisposable
{
    const int StillPlaying = 65;   // MIDIERR_STILLPLAYING
    /// MIDIHDR is 112 or 120 bytes on x64 depending on packing; only its first fields are Booth's to fill, and those don't move.
    const int HeaderSize = 120;
    readonly IntPtr handle;

    public SysexOut(int device) =>
        NAudio.MmException.Try((NAudio.MmResult)midiOutOpen(out handle, device, IntPtr.Zero, IntPtr.Zero, 0), "midiOutOpen");

    public void Send(byte[] message)
    {
        // One block: the header, then the message it points to.
        var header = Marshal.AllocHGlobal(HeaderSize + message.Length);
        Marshal.Copy(new byte[HeaderSize], 0, header, HeaderSize);
        Marshal.Copy(message, 0, header + HeaderSize, message.Length);
        Marshal.WriteIntPtr(header, header + HeaderSize);              // lpData
        Marshal.WriteInt32(header, IntPtr.Size, message.Length);       // dwBufferLength
        Marshal.WriteInt32(header, IntPtr.Size + 4, message.Length);   // dwBytesRecorded
        if (midiOutPrepareHeader(handle, header, HeaderSize) == 0)
        {
            midiOutLongMsg(handle, header, HeaderSize);
            var tries = 0;
            while (midiOutUnprepareHeader(handle, header, HeaderSize) == StillPlaying)
            {
                if (++tries > 50) return;   // the driver still holds it: better to leak a few bytes than free them under it
                Thread.Sleep(1);
            }
        }
        Marshal.FreeHGlobal(header);
    }

    public void Dispose()
    {
        midiOutReset(handle);
        midiOutClose(handle);
    }

    [DllImport("winmm.dll")] static extern int midiOutOpen(out IntPtr handle, int device, IntPtr callback, IntPtr instance, int flags);
    [DllImport("winmm.dll")] static extern int midiOutPrepareHeader(IntPtr handle, IntPtr header, int size);
    [DllImport("winmm.dll")] static extern int midiOutUnprepareHeader(IntPtr handle, IntPtr header, int size);
    [DllImport("winmm.dll")] static extern int midiOutLongMsg(IntPtr handle, IntPtr header, int size);
    [DllImport("winmm.dll")] static extern int midiOutReset(IntPtr handle);
    [DllImport("winmm.dll")] static extern int midiOutClose(IntPtr handle);
}
