using System.Diagnostics;

namespace Booth.Core.FLStudio;

/// The two MIDI ports between Booth and FL Studio. `Received` may be raised on any thread.
public interface IFlLiveLink
{
    void Send(byte[] message);
    event Action<byte[]>? Received;
}

/// Why live playback is over.
public enum FlLiveEnd { None, StoppedInFl, SongEnded, NeverStarted, Lost }

/// Plays the project that is open in FL Studio. FL answers every request with what it is really doing, so the
/// playhead follows FL (not a guess), and Booth notices when FL is stopped, closed or never started.
public sealed class FlLiveTransport
{
    static readonly TimeSpan PollEvery = TimeSpan.FromMilliseconds(120);
    static readonly TimeSpan Patience = TimeSpan.FromSeconds(2);

    readonly IFlLiveLink link;
    readonly Func<TimeSpan> now;
    readonly object gate = new();
    int seq;
    FlLiveStatus? status;
    TaskCompletionSource<FlLiveStatus>? waiting;
    double anchor;                              // position at `anchoredAt`
    TimeSpan anchoredAt, heardAt, polledAt, askedAt;
    bool started, wrapped;

    public FlLiveTransport(IFlLiveLink link, Func<TimeSpan>? clock = null)
    {
        this.link = link;
        var watch = Stopwatch.StartNew();
        now = clock ?? (() => watch.Elapsed);
        link.Received += OnReceived;
    }

    /// Booth has asked FL to play and hasn't stopped it.
    public bool Active { get; private set; }
    /// Length of the song in FL, seconds.
    public double Length { get { lock (gate) return status?.Length ?? 0; } }
    /// Where FL is, seconds: its last answer plus the time since.
    public double Position
    {
        get
        {
            lock (gate)
            {
                var at = started ? anchor + (now() - anchoredAt).TotalSeconds : anchor;
                return status is { Length: > 0 } s ? Math.Min(at, s.Length) : at;
            }
        }
    }

    /// Asks FL what it has open. Null when the script doesn't answer in time.
    public async Task<FlLiveStatus?> AskAsync(TimeSpan timeout)
    {
        var answer = new TaskCompletionSource<FlLiveStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (gate) { waiting = answer; seq = (seq + 1) & 0x7F; }
        link.Send(FlLiveProtocol.Request(FlLiveProtocol.Status, seq));
        return await Task.WhenAny(answer.Task, Task.Delay(timeout)) == answer.Task ? await answer.Task : null;
    }

    public void Play(double from)
    {
        lock (gate) { started = false; askedAt = heardAt = now(); }
        Active = true;
        MoveTo(FlLiveProtocol.Play, from);
    }

    public void Seek(double to)
    {
        if (Active) MoveTo(FlLiveProtocol.Seek, to);
    }

    public void Stop()
    {
        if (!Active) return;
        Active = false;
        link.Send(FlLiveProtocol.Request(FlLiveProtocol.Stop, NextSeq()));
    }

    /// Answers to anything sent before this move carry an older number and are ignored, so the playhead doesn't jump back.
    void MoveTo(byte command, double seconds)
    {
        lock (gate) { anchor = seconds; anchoredAt = now(); wrapped = false; }
        link.Send(FlLiveProtocol.Request(command, NextSeq(), seconds));
    }

    int NextSeq() { lock (gate) return seq = (seq + 1) & 0x7F; }

    /// Call often while playing: asks FL where it is, and says whether playback is over.
    public FlLiveEnd Poll()
    {
        if (!Active) return FlLiveEnd.None;
        var t = now();
        if (t - polledAt >= PollEvery)
        {
            polledAt = t;
            link.Send(FlLiveProtocol.Request(FlLiveProtocol.Status, seq));
        }
        lock (gate)
        {
            if (t - heardAt > Patience) return FlLiveEnd.Lost;
            if (!started) return t - askedAt > Patience ? FlLiveEnd.NeverStarted : FlLiveEnd.None;
            // FL goes round to the top at the end of the song; Booth stops there.
            if (wrapped || (status is { Length: > 0 } s && Position >= s.Length - 0.05)) return FlLiveEnd.SongEnded;
            return status is { Playing: false } ? FlLiveEnd.StoppedInFl : FlLiveEnd.None;
        }
    }

    void OnReceived(byte[] message)
    {
        if (FlLiveProtocol.ParseStatus(message) is not { } s) return;
        lock (gate)
        {
            if (s.Seq != seq) return;
            heardAt = now();
            if (s.Playing)
            {
                var before = Position;
                if (started && s.Length > 0 && before > s.Length - 1 && s.Position < before - 1) wrapped = true;
                started = true;
                anchor = s.Position;
                anchoredAt = heardAt;
            }
            status = s;
            waiting?.TrySetResult(s);
            waiting = null;
        }
    }
}
