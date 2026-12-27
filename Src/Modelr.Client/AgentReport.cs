using Modelr.Core.Api;
using Modelr.Core.Health;
using Modelr.Core.Jobs;

namespace Modelr.Client;

/// <summary>How the agent is, asked for afresh and put into lines, for whatever shows them.</summary>
public static class AgentReport
{
    /// <summary>The version, the queue, and what is keeping it from updating, if anything.</summary>
    public static async Task<IReadOnlyList<ReportLine>> StatusAsync(AgentClient client, CancellationToken cancellationToken)
    {
        StatusView status = await client.StatusAsync(cancellationToken).ConfigureAwait(false);
        JobsView jobs = await client.JobsAsync(cancellationToken).ConfigureAwait(false);
        List<ReportLine> lines = [.. UpdateText.Report(status.Update, DateTimeOffset.UtcNow)];
        lines.Add(new("Queue", (status.Queue.Paused ? "paused" : "running") + $", {jobs.Queued.Count} waiting"
            + (status.Queue.Reason is { } reason ? ". " + reason : ""), status.Queue.Paused ? GaugeTone.Warm : GaugeTone.Normal));
        if (jobs.Running is { } running)
            lines.Add(new("Running", running.Job.Module + (running.Percent is { } percent ? $", {percent}%" : "")));
        if (jobs.Finished.FirstOrDefault(j => j.Job.State == JobState.Failed) is { } failed)
            lines.Add(new("Failed", $"{failed.Job.Module}, last: {failed.Job.Message}", GaugeTone.Bad));
        return lines;
    }

    /// <summary>The gauges as they are now. Empty just after the agent starts, before it has read any.</summary>
    public static async Task<IReadOnlyList<ReportLine>> HealthAsync(AgentClient client, CancellationToken cancellationToken)
    {
        int limit = (await client.StatusAsync(cancellationToken).ConfigureAwait(false)).HeatLimit;
        return (await client.HealthAsync(cancellationToken).ConfigureAwait(false)).LastOrDefault() is { } reading
            ? [.. Gauge.From(reading, limit).Select(Line), new("Job", reading.Job ?? "none")]
            : [];
    }

    /// <summary>Heat has few levels, so it is said and not drawn.</summary>
    private static ReportLine Line(Gauge gauge) => new(gauge.Name, gauge.Text, gauge.Tone, gauge.Name == Gauge.HeatName ? null : gauge.Percent);

    /// <summary>Looks for a newer version now. It worked unless something is in the way.</summary>
    public static async Task<(IReadOnlyList<ReportLine> Lines, bool Worked)> CheckAsync(AgentClient client, CancellationToken cancellationToken)
    {
        UpdateView found = await client.CheckForUpdateAsync(cancellationToken).ConfigureAwait(false);
        return (UpdateText.Report(found, DateTimeOffset.UtcNow), found.Holdup is null);
    }
}
