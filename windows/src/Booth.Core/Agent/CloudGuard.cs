namespace Booth.Core.Agent;

/// Keeps "on this computer" honest: counts every call Booth makes to a cloud AI, and checks that a local ask only
/// ever goes to this computer (127.0.0.1 / localhost). The app shows the count next to the Ask box.
public static class CloudGuard
{
    static int calls;

    /// Calls to a cloud AI since Booth started (Ask Booth in Cloud mode, or "Load models" for a cloud provider).
    public static int Calls => calls;
    public static string? LastHost { get; private set; }

    public static void Count(string url)
    {
        Interlocked.Increment(ref calls);
        LastHost = Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : url;
    }

    /// True only for this computer: 127.0.0.0/8, ::1 or localhost.
    public static bool IsThisComputer(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && u.IsLoopback;

    /// Refuse to send a local ask anywhere else, even if a setting or a server listing points elsewhere.
    public static void RequireThisComputer(string url)
    {
        if (!IsThisComputer(url))
            throw new InvalidOperationException($"Booth stopped a local ask from going to {url}. Local AI only talks to this computer.");
    }
}
