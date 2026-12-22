using System.Text.RegularExpressions;
using Booth.Core.Model;
using Booth.Core.Music;

namespace Booth.Core.Agent;

public enum LocalKind { Play, Stop, FromTop, Undo, Level, Mute, Unmute, OneTap, Answer }

/// Something Booth can do or answer itself, without asking the AI (and without spending tokens).
public sealed record LocalAction(LocalKind Kind, string Say, LaneRole? Lane = null, OneTap? Tap = null, double Db = 0);

public enum AskVerdict { Send, Local, Confirm, Block }

/// What Booth decided before sending a request to the AI.
public sealed record AskCheck(AskVerdict Verdict, string Title = "", string Message = "", string ConfirmLabel = "Ask anyway",
                              LocalAction? Local = null, long EstimateLow = 0, long EstimateHigh = 0);

/// The checks Booth runs before every Ask Booth request, so the singer doesn't spend tokens by accident:
/// answer or do it locally when it can, stop at the monthly budget, and ask first before a redo,
/// a repeated question or an unusually big request.
public static partial class AskGuard
{
    /// Rough token range for one ask. Booth sends the system prompt, the tools and the song state once per model call;
    /// a typical change takes 2 calls (decide and act, then reply), a bigger one 3-5.
    public static (long Low, long High) Estimate(int systemChars, int toolChars, int stateChars, int promptChars, int maxCalls = 4)
    {
        var perCall = (long)Math.Ceiling((systemChars + toolChars + stateChars + promptChars) / 3.5);
        var low = 2 * perCall + 700;
        var high = maxCalls * perCall + (maxCalls * (maxCalls - 1) / 2) * 400 + maxCalls * 1500;
        return (low, high);
    }

    public static AskCheck Check(string prompt, Song song, UsageLedger ledger, Budget budget, (long Low, long High) estimate,
                                 Price? price, DateTime now)
    {
        var p = Normalize(prompt);
        if (p.Length < 3) return new(AskVerdict.Block, "Tell Booth a bit more", "Say what you'd like to change, for example \"drums lighter in verse 2\".");

        if (Local(prompt, song) is { } local) return new(AskVerdict.Local, Local: local);

        string Cost(long tokens) => price is null ? $"{TokenUse.Short(tokens)} tokens" : $"{TokenUse.Short(tokens)} tokens (about {Pricing.Money(Pricing.Cost(new TokenUse(tokens * 4 / 5, tokens / 5), price))})";
        var range = $"{TokenUse.Short(estimate.Low)}–{Cost(estimate.High)}";
        var used = ledger.Month(now).Total;
        var left = Math.Max(0, budget.MonthlyTokens - used);

        if (budget.MonthlyTokens > 0 && left <= 0)
            return budget.HardStop
                ? new(AskVerdict.Block, "Monthly AI budget used up",
                      $"Ask Booth has used {TokenUse.Short(used)} of your {TokenUse.Short(budget.MonthlyTokens)} tokens this month, so Booth won't send more. One-tap changes, sliders and sounds still work and cost nothing. Raise the budget in Settings if you want more.")
                : new(AskVerdict.Confirm, "Over your monthly AI budget",
                      $"You've used {TokenUse.Short(used)} of {TokenUse.Short(budget.MonthlyTokens)} tokens this month. This ask would use about {range}.", "Ask anyway", null, estimate.Low, estimate.High);

        var reasons = new List<string>();
        var title = "";
        if (budget.MonthlyTokens > 0 && estimate.High > left)
        {
            title = "This could go over your budget";
            reasons.Add($"You have {TokenUse.Short(left)} tokens left this month and this ask could use up to {Cost(estimate.High)}.");
        }
        if (LooksLikeRedo(prompt))
        {
            title = title.Length > 0 ? title : "Redo the song?";
            reasons.Add("This sounds like redoing the song, which replaces what you have and takes the most tokens. Your current version stays in the version tabs, so you can always go back.");
        }
        if (ledger.LastFor(song.Id) is { } last && Normalize(last.Prompt) == p && last.SongVersion == song.CurrentVersion
            && now - last.At < TimeSpan.FromHours(6))
        {
            title = title.Length > 0 ? title : "Ask the same thing again?";
            reasons.Add($"You asked exactly this {Ago(now - last.At)} and nothing has changed since. Asking again uses about {TokenUse.Short(last.Use.Total)} tokens more.");
        }
        if (reasons.Count == 0 && budget.ConfirmAbove > 0 && estimate.High > budget.ConfirmAbove)
        {
            title = "This one looks big";
            reasons.Add($"Booth expects about {range} for this ask, above the {TokenUse.Short(budget.ConfirmAbove)} you set to check first.");
        }
        if (reasons.Count > 0)
            return new(AskVerdict.Confirm, title, string.Join("\n\n", reasons) + $"\n\nEstimate: {range}.", "Ask anyway", null, estimate.Low, estimate.High);
        return new(AskVerdict.Send, EstimateLow: estimate.Low, EstimateHigh: estimate.High);
    }

    /// The budget part of Check, for AI jobs that aren't a typed ask (writing lyrics).
    public static AskCheck CheckBudget(string what, UsageLedger ledger, Budget budget, (long Low, long High) estimate, DateTime now)
    {
        var used = ledger.Month(now).Total;
        var left = Math.Max(0, budget.MonthlyTokens - used);
        var range = $"{TokenUse.Short(estimate.Low)}–{TokenUse.Short(estimate.High)} tokens";
        if (budget.MonthlyTokens > 0 && left <= 0 && budget.HardStop)
            return new(AskVerdict.Block, "Monthly AI budget used up",
                $"Booth has used {TokenUse.Short(used)} of your {TokenUse.Short(budget.MonthlyTokens)} tokens this month, so it won't send more. Raise the budget in Settings, or switch to a model on this computer (free).");
        if (budget.MonthlyTokens > 0 && estimate.High > left)
            return new(AskVerdict.Confirm, "This could go over your budget",
                $"You have {TokenUse.Short(left)} tokens left this month, and {what} could use {range}.", "Write anyway", null, estimate.Low, estimate.High);
        if (budget.ConfirmAbove > 0 && estimate.High > budget.ConfirmAbove)
            return new(AskVerdict.Confirm, "This one looks big",
                $"Booth expects {what} to use {range}, above the {TokenUse.Short(budget.ConfirmAbove)} you set to check first.", "Write anyway", null, estimate.Low, estimate.High);
        return new(AskVerdict.Send, EstimateLow: estimate.Low, EstimateHigh: estimate.High);
    }

    static string Ago(TimeSpan t) => t.TotalMinutes < 1 ? "just now" : t.TotalMinutes < 60 ? $"{(int)t.TotalMinutes} min ago" : $"{(int)t.TotalHours} h ago";

    public static string Normalize(string s) => Spaces().Replace(NotWord().Replace(s.ToLowerInvariant(), " "), " ").Trim();

    [GeneratedRegex(@"[^\p{L}\p{N}' ]")] private static partial Regex NotWord();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex(@"\b(redo|re do|start over|start again|from scratch|rebuild|re build|remake|re make|scrap|whole new|completely new|completely different|new song|rewrite (it|everything|the whole)|do it all again|try again from)\b")]
    private static partial Regex Redo();
    [GeneratedRegex(@"\b(verse|chorus|intro|outro|bridge|bar|bars|section|hook|ending|beginning|second|third|last|first)\b")]
    private static partial Regex Sectional();
    [GeneratedRegex(@"\b(and|then|but|also|plus|while|except|only)\b")]
    private static partial Regex Compound();
    [GeneratedRegex(@"\b(less|not|dont|don't|no|never|stop being|undo)\b")]
    private static partial Regex Negation();

    public static bool LooksLikeRedo(string prompt) => Redo().IsMatch(Normalize(prompt));

    static readonly (string Word, LaneRole Role)[] LaneWords =
    [
        ("vocals", LaneRole.Vocal), ("vocal", LaneRole.Vocal), ("voice", LaneRole.Vocal), ("singing", LaneRole.Vocal), ("me", LaneRole.Vocal),
        ("keys", LaneRole.Keys), ("piano", LaneRole.Keys), ("keyboard", LaneRole.Keys), ("synth", LaneRole.Keys),
        ("bass", LaneRole.Bass), ("bassline", LaneRole.Bass),
        ("drums", LaneRole.Drums), ("drum", LaneRole.Drums), ("beat", LaneRole.Drums), ("kit", LaneRole.Drums), ("percussion", LaneRole.Drums),
        ("pad", LaneRole.Pad), ("strings", LaneRole.Pad),
        ("backing", LaneRole.Backing),
    ];

    static readonly string[] Up = ["louder", "up", "more", "boost", "raise", "increase", "bigger", "higher", "forward", "loud"];
    static readonly string[] Down = ["quieter", "softer", "down", "lower", "reduce", "decrease", "quiet", "soft", "back", "lighter", "smaller"];

    /// Requests Booth handles itself: transport, undo, a level up or down, mute, one-tap changes, and questions about the song.
    public static LocalAction? Local(string prompt, Song song)
    {
        var p = Normalize(prompt);
        var words = p.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return null;
        bool Has(params string[] ws) => ws.Any(w => words.Contains(w));
        bool Phrase(string ph) => $" {p} ".Contains($" {ph} ");
        var a = song.Arrangement;

        // Questions about the song: answered from Booth's own song model.
        var question = prompt.TrimEnd().EndsWith('?') || Has("what", "whats", "what's", "which", "how", "tell");
        if (question)
        {
            if (Has("key", "scale")) return new(LocalKind.Answer, $"Your song is in {a.Key.LongName}, at {a.Bpm} BPM.");
            if (Has("tempo", "bpm", "fast", "speed")) return new(LocalKind.Answer, $"{a.Bpm} BPM, {a.Genre.Title().ToLowerInvariant()} feel.");
            if (Has("long", "length", "duration", "minutes")) return new(LocalKind.Answer, $"About {(int)song.Seconds / 60}:{(int)song.Seconds % 60:00}, {a.TotalBars} bars.");
            if (Has("chords", "chord", "progression"))
            {
                var seen = new HashSet<string>();
                var lines = a.Sections.Where(s => seen.Add(s.Name.TrimEnd(' ', '1', '2', '3', '4')))
                    .Select(s => $"{s.Name}: {string.Join(" ", a.ChordsFor(s).Select(c => c.NameIn(a.Key)).Distinct())}");
                return new(LocalKind.Answer, string.Join("\n", lines));
            }
            if (Has("sections", "structure", "parts", "form", "arrangement"))
                return new(LocalKind.Answer, string.Join(" · ", a.Sections.Select(s => $"{s.Name} ({s.Bars})")));
            return null;
        }

        if (words.Length > 9 || Compound().IsMatch(p)) return null;

        // Transport and undo.
        if (p is "play" or "play it" or "play the song" or "play song" or "listen" or "let me hear it" or "play it back")
            return new(LocalKind.Play, "Playing.");
        if (p is "stop" or "pause" or "stop it" or "pause it") return new(LocalKind.Stop, "Stopped.");
        if (Phrase("from the top") || p is "restart" or "play from the start" or "play from start")
            return new(LocalKind.FromTop, "From the top.");
        if (p is "undo" or "undo that" or "go back" or "undo it" or "take that back" or "revert")
            return new(LocalKind.Undo, "Undone. You're back on the version before.");

        // One-tap changes (no negations: "less upbeat" goes to the AI).
        if (!Negation().IsMatch(p))
        {
            OneTap? tap = null;
            if (Has("upbeat", "busier", "energetic") || Phrase("more energy") || Phrase("more groove")) tap = OneTap.Upbeat;
            else if (Has("warmer", "warm")) tap = OneTap.Warmer;
            else if (Has("stripped", "strip") || Phrase("strip it back") || Phrase("strip back")) tap = OneTap.Stripped;
            else if (Phrase("new chords") || Phrase("different chords") || Phrase("change the chords") || Phrase("change chords") || Phrase("other chords")) tap = OneTap.NewChords;
            else if (Phrase("chorus lift") || Phrase("lift the chorus") || p == "lift") tap = OneTap.Lift;
            else if (Phrase("add strings") || p == "strings") tap = OneTap.Strings;
            else if (Has("radio")) tap = OneTap.Radio;
            if (tap is { } t) return new(LocalKind.OneTap, $"{t.Title()}.", Tap: t);
        }

        if (Sectional().IsMatch(p)) return null;   // "drums lighter in verse 2" needs the AI

        // "Backing vocals louder" means the harmonies, not the lead's level.
        if (Has("harmony", "harmonies", "harmonize", "tune", "tuned", "tuning", "autotune", "pitch") || Phrase("backing vocals") || Phrase("backing vocal")) return null;

        LaneRole? lane = null;
        foreach (var (w, r) in LaneWords)
            if (Has(w)) { lane = r; break; }
        if (lane is not { } role || song.LaneFor(role) is not { } l) return null;
        var name = role == LaneRole.Vocal ? "Your vocal" : role.Title();

        if (Has("unmute") || Phrase("bring back") || Phrase("turn on")) return l.Muted ? new(LocalKind.Unmute, $"{name} is back.", role) : null;
        if (Has("mute", "silence", "remove", "kill") || Phrase("turn off") || Phrase("take out")) return new(LocalKind.Mute, $"{name} muted. Say \"unmute {role.ToString().ToLowerInvariant()}\" to bring it back.", role);

        var amount = Has("lot", "much", "way", "loads") ? 6 : Has("bit", "little", "slightly", "touch", "tad") ? 2 : 3;
        var up = Has(Up);
        var down = Has(Down);
        if (up == down) return null;
        var db = Math.Clamp(l.LevelDb + (up ? amount : -amount), -40, 6);
        return new(LocalKind.Level, $"{name} {(up ? "up" : "down")} {amount} dB.", role, Db: db);
    }
}
