using Modelr.Core.Jobs;
using Modelr.Core.Modules;

namespace Modelr.Agent.Jobs;

/// <summary>A job being run, and whether and why it has been told to stop.</summary>
internal sealed class RunningJob(Job job, Sharing sharing)
{
    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly TaskCompletionSource _told = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _lines;
    private bool _over;

    public Job Job { get; } = job;

    public Sharing Sharing { get; } = sharing;

    public JobMeter Meter { get; } = new(TimeProvider.System);

    public CancellationToken Token => _stop.Token;

    public bool Stopping => _told.Task.IsCompleted;

    public JobState StopState { get; private set; }

    public string? StopMessage { get; private set; }

    public int? Percent { get; set; }

    public int? HighestHeat { get; set; }

    /// <summary>Tells it to stop. Only the first reason counts; false if it was already stopping or is over.</summary>
    public bool Stop(JobState state, string? message)
    {
        lock (_gate)
        {
            if (_over || Stopping)
                return false;
            StopState = state;
            StopMessage = message;
            _told.SetResult();
        }
        // Not awaited: what a module does when canceled must not hold up whoever asked.
        _ = _stop.CancelAsync();
        return true;
    }

    /// <summary>Finishes only if it was told to stop and has then had <paramref name="limit"/> to do it.</summary>
    public async Task HadTimeToStopAsync(TimeSpan limit)
    {
        await _told.Task.ConfigureAwait(false);
        await Task.Delay(limit).ConfigureAwait(false);
    }

    /// <summary>
    /// Does something for the job, given the next line number; false once the job is over. A module that wouldn't stop
    /// can still call in, and must change nothing by then.
    /// </summary>
    public bool TryAddLine(Action<int> add) => TryUse(() => add(++_lines));

    public bool TryUse(Action use)
    {
        lock (_gate)
        {
            if (_over)
                return false;
            use();
            return true;
        }
    }

    public void End()
    {
        lock (_gate)
            _over = true;
    }
}
