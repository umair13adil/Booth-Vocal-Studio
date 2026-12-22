using Booth.Core.FLStudio;
using Booth.Core.Model;

namespace Booth.App;

// Playing the song live from an open FL Studio window, instead of from Booth's rendered preview.
public sealed partial class MainViewModel
{
    FlMidiLink? flLink;
    FlLiveTransport? flLive;
    bool flStarting;
    string? flProblem;
    /// The song Booth last opened in FL, while nothing in it has changed since: FL has it even if Booth couldn't render it.
    Guid? openedInFl;

    bool PlayingInFl => flLive?.Active == true;
    bool FlLiveSetUp => Settings.FlLivePlay && Producer.Engine is FlStudioEngine && FlMidiLink.Available(Settings.FlMidiPort, Settings.FlMidiReplyPort);

    /// Plays the song in FL Studio if this song is open there. False: play Booth's own preview instead.
    async Task<bool> TryPlayInFl(Song s)
    {
        if (flStarting) return true;
        if (Producer.Engine is not FlStudioEngine engine || !FlLiveSetUp || !FlStudioInstall.IsRunning()) return false;
        flStarting = true;
        try
        {
            if (flLive is null)
            {
                flLink = FlMidiLink.Open(Settings.FlMidiPort, Settings.FlMidiReplyPort);
                if (flLink is null) return FlNotLive("Booth couldn't open its MIDI ports to FL Studio, so this is Booth's own render.");
                flLive = new FlLiveTransport(flLink);
            }
            var fl = await flLive.AskAsync(TimeSpan.FromMilliseconds(600));
            if (Song != s || Rolling || Recording || !IsStudio) return true;   // the singer moved on meanwhile
            if (fl is null)
            {
                CloseFlLive();
                return FlNotLive("FL Studio is open but Booth's script in it didn't answer, so this is Booth's own render. Check Options › MIDI Settings in FL Studio.");
            }
            if (!(FlLiveProtocol.IsOpen(fl.Title, s.SessionName) ?? Math.Abs(fl.Length - s.Seconds) < 2))
                return FlNotLive("FL Studio has a different project open, so this is Booth's own render. Press Open in FL Studio to play this song there.");
            if (engine.OpenFlIsBehind(s))
                return FlNotLive("FL Studio still has the song from before your last change in Booth, so this is Booth's own render. Press Open in FL Studio to load the new one.");
            flProblem = null;
            var from = PositionSeconds >= Math.Max(fl.Length, 1) - 0.5 ? 0 : PositionSeconds;
            PositionSeconds = from;
            flLive.Play(from);
            Rolling = true;
            NowPlaying = "Live from FL Studio";
            RaisePlayer();
            return true;
        }
        finally { flStarting = false; }
    }

    /// Says why once, not on every press of Play.
    bool FlNotLive(string why)
    {
        if (why != flProblem) LastSummary = why;
        flProblem = why;
        return false;
    }

    /// Called by the clock while FL plays.
    void TickFlLive()
    {
        PositionSeconds = flLive!.Position;
        KeepLooping();
        var end = flLive.Poll();
        if (end == FlLiveEnd.None) return;
        if (end == FlLiveEnd.SongEnded) PositionSeconds = 0;
        Rolling = false;   // also stops FL
        if (end is FlLiveEnd.Lost or FlLiveEnd.NeverStarted)
        {
            CloseFlLive();
            LastSummary = end == FlLiveEnd.Lost ? "FL Studio stopped answering, so Booth stopped following it." : "FL Studio didn't start playing. Is it showing a dialog?";
        }
    }

    void StopFlLive() => flLive?.Stop();

    /// The ports are opened again on the next Play.
    void CloseFlLive()
    {
        StopFlLive();
        flLink?.Dispose();
        flLink = null;
        flLive = null;
    }
}
