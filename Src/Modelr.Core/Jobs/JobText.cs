using System.Globalization;
using Modelr.Core.Api;

namespace Modelr.Core.Jobs;

/// <summary>A job in words, as the Queue and Results pages show it.</summary>
public static class JobText
{
    /// <summary>What it is: the module and the first thing typed into it.</summary>
    public static string Title(Job job, string moduleName)
    {
        if (job.Kind == JobKind.Setup)
            return "Set up " + moduleName;
        // Data for a program, such as a scenario in JSON, says nothing to a person. Then the name of the result does.
        string? said = job.Values.Values.FirstOrDefault(v => v.Any(char.IsWhiteSpace) && v[0] != '{')
            ?? (job.Values.Values.Any(v => v.StartsWith('{')) ? job.Values.GetValueOrDefault("name") : null) ?? job.Values.Values.FirstOrDefault();
        return said is null ? moduleName : $"{moduleName}: {Shorten(said, 90)}";
    }

    public static string State(JobView view) => view.Job.State switch
    {
        JobState.Queued => "Waiting",
        JobState.Running => view.Percent is { } percent ? $"Running, {percent}%" : "Running",
        JobState.Succeeded => "Done" + Took(view.Job),
        JobState.Failed => "Failed" + Took(view.Job) + (view.Job.Message is { } why ? ": " + why : ""),
        JobState.Canceled => "Canceled",
        _ => "Interrupted: " + view.Job.Message,
    };

    /// <summary>What sharing the Mac cost it, once there is enough to tell; null until then.</summary>
    public static string? Sharing(Job job) => job.Use?.SlowerPercent switch
    {
        null => null,
        < 3 and > -3 => "No slower while sharing the Mac",
        <= -3 => "Not slowed by sharing the Mac",
        { } slower => string.Create(CultureInfo.InvariantCulture, $"{slower:0}% slower while sharing the Mac"),
    };

    /// <summary>What it used and what sharing cost it, in one line; null if nothing is known.</summary>
    public static string? Use(Job job)
    {
        if (job.Use is not { } use)
            return null;
        List<string> parts = [];
        if (use.Processors is { } processors)
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"{processors:0.0} processors"));
        if (use.GraphicsPercent is { } graphics)
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"graphics {graphics:0}%"));
        if (use.MostMemoryBytes is { } memory)
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"up to {memory / 1_073_741_824.0:0} GB in use on the Mac"));
        string? used = parts.Count == 0 ? null : "Used " + string.Join(", ", parts);
        return Sharing(job) is { } sharing ? sharing + (used is null ? "" : ". " + used) : used;
    }

    public static bool IsTrouble(Job job) => job.State is JobState.Failed or JobState.Interrupted;

    private static string Took(Job job) => job is { StartedUtc: { } start, FinishedUtc: { } end }
        ? (end - start) switch
        {
            { TotalSeconds: < 90 } t => string.Create(CultureInfo.InvariantCulture, $" in {t.TotalSeconds:0} s"),
            { TotalHours: < 1.5 } t => string.Create(CultureInfo.InvariantCulture, $" in {t.TotalMinutes:0} min"),
            var t => string.Create(CultureInfo.InvariantCulture, $" in {t.TotalHours:0.0} h"),
        }
        : "";

    private static string Shorten(string text, int most)
    {
        string line = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length <= most ? line : line[..(most - 3)] + "...";
    }
}
