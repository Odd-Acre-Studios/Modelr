namespace Modelr.Core.Jobs;

public enum JobKind
{
    /// <summary>Runs a module.</summary>
    Run,

    /// <summary>Installs or repairs what a module needs.</summary>
    Setup,
}

public enum JobState
{
    Queued,
    Running,
    Succeeded,
    Failed,
    Canceled,

    /// <summary>The agent stopped while it was running. It is never run again by itself.</summary>
    Interrupted,
}

public sealed record Job(string Id, JobKind Kind, string Module, IReadOnlyDictionary<string, string> Values, DateTimeOffset CreatedUtc)
{
    public JobState State { get; init; } = JobState.Queued;

    public DateTimeOffset? StartedUtc { get; init; }

    public DateTimeOffset? FinishedUtc { get; init; }

    /// <summary>The highest heat level while it ran, where that can be read.</summary>
    public int? HighestHeat { get; init; }

    /// <summary>What it used. Null from an agent before 0.21, and until it has been measured.</summary>
    public JobUse? Use { get; init; }

    /// <summary>Why it failed or stopped.</summary>
    public string? Message { get; init; }

    /// <summary>The model it uses, for a module that has several to choose from.</summary>
    public string? Model { get; init; }
}

public static class JobRules
{
    public const int MostAtOnce = 100;

    /// <summary>The only changes a job can go through. Everything else is refused where it is stored.</summary>
    public static bool CanChange(JobState from, JobState to) => (from, to) switch
    {
        (JobState.Queued, JobState.Running or JobState.Canceled) => true,
        (JobState.Running, JobState.Succeeded or JobState.Failed or JobState.Canceled or JobState.Interrupted) => true,
        _ => false,
    };

    /// <summary>The queue with one job moved to a place counted from 0; past the end means last.</summary>
    public static IReadOnlyList<string> Move(IReadOnlyList<string> queue, string id, int to)
    {
        if (!queue.Contains(id))
            return queue;
        List<string> moved = [.. queue.Where(other => other != id)];
        moved.Insert(Math.Clamp(to, 0, moved.Count), id);
        return moved;
    }
}
