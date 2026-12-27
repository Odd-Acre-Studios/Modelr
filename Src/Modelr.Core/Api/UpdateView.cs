using Modelr.Core.Health;

namespace Modelr.Core.Api;

public enum UpdateState
{
    /// <summary>Nothing to do, or nothing asked for yet.</summary>
    Idle,
    Checking,
    Downloading,

    /// <summary>Downloaded and checked. It goes in when the running job finishes.</summary>
    WaitingForJob,
    Restarting,
}

/// <summary>Which version the Mac is on, whether there is a newer one, and what is keeping it from updating.</summary>
public sealed record UpdateView(string Current, UpdateState State)
{
    /// <summary>The newest release, or null if that isn't known yet.</summary>
    public string? Latest { get; init; }

    public DateTimeOffset? CheckedUtc { get; init; }

    public bool Available { get; init; }

    /// <summary>What is in the way: a running job, a failed download, a version that didn't start.</summary>
    public string? Holdup { get; init; }
}

/// <summary>Release versions, such as 0.1.2 or v0.1.2.</summary>
public static class ReleaseVersion
{
    public static Version? Parse(string? text) =>
        Version.TryParse(text?.Trim().TrimStart('v'), out Version? version) && version is { Build: >= 0, Revision: -1 } ? version : null;

    public static bool IsNewer(string? candidate, string current) =>
        Parse(candidate) is { } found && (Parse(current) is not { } now || found > now);
}

/// <summary>An update in words.</summary>
public static class UpdateText
{
    public static IReadOnlyList<string> Lines(UpdateView update, DateTimeOffset now) =>
        [.. Report(update, now).Select(line => line.Name.PadRight(10) + line.Text)];

    public static IReadOnlyList<ReportLine> Report(UpdateView update, DateTimeOffset now)
    {
        List<ReportLine> lines =
        [
            new("Version", update.Current),
            new("Newest", (update.Latest, update.Available) switch
            {
                (null, _) => "not known yet",
                ({ } latest, true) => latest + ", ready to install",
                ({ } latest, false) => latest + (latest == update.Current ? ", you have it" : ""),
            }),
            new("Checked", update.CheckedUtc is { } time ? Ago(now - time) : "never"),
        ];
        if (State(update) is { } state)
            lines.Add(new("Update", state));
        if (update.Holdup is { } holdup)
            lines.Add(new("Holdup", holdup, GaugeTone.Warm));
        return lines;
    }

    public static string? State(UpdateView update) => update.State switch
    {
        UpdateState.Checking => "checking for a newer version",
        UpdateState.Downloading => "downloading " + update.Latest,
        UpdateState.WaitingForJob => update.Latest + " is downloaded and waiting",
        UpdateState.Restarting => "restarting into " + update.Latest,
        _ => null,
    };

    private static string Ago(TimeSpan time) => time switch
    {
        { TotalMinutes: < 1 } => "just now",
        { TotalHours: < 1 } => $"{(int)time.TotalMinutes} min ago",
        { TotalDays: < 1 } => $"{(int)time.TotalHours} h ago",
        _ => $"{(int)time.TotalDays} days ago",
    };
}
