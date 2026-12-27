using Modelr.Core.Api;
using Modelr.Core.Health;
using Modelr.Core.Jobs;

namespace Modelr.Client;

/// <summary>How the agent is, asked for afresh and put into lines, for anything that shows text.</summary>
public static class AgentReport
{
    /// <summary>The version, the queue, and what is keeping it from updating, if anything.</summary>
    public static async Task<IReadOnlyList<string>> StatusAsync(AgentClient client, CancellationToken cancellationToken)
    {
        StatusView status = await client.StatusAsync(cancellationToken).ConfigureAwait(false);
        JobsView jobs = await client.JobsAsync(cancellationToken).ConfigureAwait(false);
        List<string> lines = [.. UpdateText.Lines(status.Update, DateTimeOffset.UtcNow)];
        lines.Add("Queue     " + (status.Queue.Paused ? "paused" : "running") + $", {jobs.Queued.Count} waiting"
            + (status.Queue.Reason is { } reason ? ". " + reason : ""));
        if (jobs.Running is { } running)
            lines.Add($"Running   {running.Job.Module}" + (running.Percent is { } percent ? $", {percent}%" : ""));
        if (jobs.Finished.FirstOrDefault(j => j.Job.State == JobState.Failed) is { } failed)
            lines.Add($"Failed    {failed.Job.Module}, last: {failed.Job.Message}");
        return lines;
    }

    /// <summary>The gauges as they are now. Empty just after the agent starts, before it has read any.</summary>
    public static async Task<IReadOnlyList<string>> HealthAsync(AgentClient client, CancellationToken cancellationToken)
    {
        int limit = (await client.StatusAsync(cancellationToken).ConfigureAwait(false)).HeatLimit;
        return (await client.HealthAsync(cancellationToken).ConfigureAwait(false)).LastOrDefault() is { } reading
            ? HealthText.Lines(reading, limit)
            : [];
    }

    /// <summary>Looks for a newer version now. It worked unless something is in the way.</summary>
    public static async Task<(IReadOnlyList<string> Lines, bool Worked)> CheckAsync(AgentClient client, CancellationToken cancellationToken)
    {
        UpdateView found = await client.CheckForUpdateAsync(cancellationToken).ConfigureAwait(false);
        return (UpdateText.Lines(found, DateTimeOffset.UtcNow), found.Holdup is null);
    }
}
