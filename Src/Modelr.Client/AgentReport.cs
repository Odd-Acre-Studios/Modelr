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
        foreach (JobView running in jobs.AllRunning)
            lines.Add(new("Running", running.Job.Module + (running.Percent is { } percent ? $", {percent}%" : "")));
        if (jobs.Finished.FirstOrDefault(j => j.Job.State == JobState.Failed) is { } failed)
            lines.Add(new("Failed", $"{failed.Job.Module}, last: {failed.Job.Message}", GaugeTone.Bad));
        return lines;
    }

    /// <summary>The queue, a line for each job, called by the end of its id: what runs, what waits, and the last few finished.</summary>
    public static async Task<IReadOnlyList<ReportLine>> QueueLinesAsync(AgentClient client, CancellationToken cancellationToken)
    {
        QueueView queue = (await client.StatusAsync(cancellationToken).ConfigureAwait(false)).Queue;
        JobsView jobs = await client.JobsAsync(cancellationToken).ConfigureAwait(false);
        List<ReportLine> lines = [new("Queue", (queue.Paused ? "paused" : "running") + (queue.Reason is { } reason ? ". " + reason : ""),
            queue.Paused ? GaugeTone.Warm : GaugeTone.Normal)];
        IEnumerable<JobView> all = jobs.Going.Concat(jobs.Finished.Take(FinishedShown));
        lines.AddRange(all.Select(j => new ReportLine(ShortId(j.Job), $"{JobText.Title(j.Job, j.Job.Module)}. {JobText.State(j)}{(JobText.Sharing(j.Job) is { } sharing ? ". " + sharing : "")}",
            JobText.IsTrouble(j.Job) ? GaugeTone.Bad : GaugeTone.Normal)));
        return lines;
    }

    private const int FinishedShown = 10;

    /// <summary>The end of a job's id: enough to tell it from the others, and short enough to type.</summary>
    public static string ShortId(Job job) => job.Id[^6..];

    /// <summary>The gauges as they are now. Empty just after the agent starts, before it has read any.</summary>
    public static async Task<IReadOnlyList<ReportLine>> HealthAsync(AgentClient client, CancellationToken cancellationToken)
    {
        int limit = (await client.StatusAsync(cancellationToken).ConfigureAwait(false)).HeatLimit;
        return (await client.HealthAsync(cancellationToken).ConfigureAwait(false)).LastOrDefault() is { } reading
            ? [.. Gauge.From(reading, limit).Select(Line), new("Job", string.Join(" and ", reading.AlsoRunning.Prepend(reading.Job ?? "none")))]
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
