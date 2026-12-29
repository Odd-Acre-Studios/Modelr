using Modelr.Agent.Jobs;
using Modelr.Agent.Mac;
using Modelr.Agent.Storage;
using Modelr.Core.Api;
using Modelr.Core.Diagnostics;
using Modelr.Core.Health;

namespace Modelr.Agent.Health;

/// <summary>
/// Reads the Mac for the gauges and for the heat rule: more often while someone is watching. Heat is read first and acted
/// on by itself, so a gauge that fails can't get in its way.
/// </summary>
public sealed class HealthMonitor(
    IMachine machine, AgentFolders folders, JobEngine engine, EventHub events, DiagLog log, AgentOptions options) : IAsyncDisposable
{
    private static readonly TimeSpan Kept = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan StillWatching = TimeSpan.FromSeconds(15);

    private readonly Lock _gate = new();
    private readonly Queue<HealthReading> _readings = [];
    private readonly CancellationTokenSource _stopping = new();
    private DateTimeOffset _lastAsked = DateTimeOffset.MinValue;
    private string? _lastProblem;
    private Task _loop = Task.CompletedTask;

    public void Start() => _loop = Task.Run(WatchAsync);

    /// <summary>The last few minutes, oldest first. Asking counts as watching.</summary>
    public IReadOnlyList<HealthReading> Recent()
    {
        lock (_gate)
        {
            _lastAsked = DateTimeOffset.UtcNow;
            return [.. _readings];
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stopping.CancelAsync().ConfigureAwait(false);
        await _loop.ConfigureAwait(false);
    }

    private async Task WatchAsync()
    {
        while (!_stopping.IsCancellationRequested)
        {
            try
            {
                int? heat = await machine.ReadHeatAsync(_stopping.Token).ConfigureAwait(false);
                engine.HeatRead(heat);
                HealthReading reading = await machine.ReadHealthAsync(folders.Root, _stopping.Token).ConfigureAwait(false);
                QueueView queue = engine.Queue();
                engine.Look(reading, queue.RunningJob is null ? null : await machine.ReadProgramsAsync(_stopping.Token).ConfigureAwait(false));
                Add(reading with { Heat = heat, Job = queue.RunningJob, AlsoRunning = queue.AlsoRunning });
                _lastProblem = null;
            }
            catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                // Said once, not every few seconds for as long as it lasts.
                if (_lastProblem != exception.Message)
                    log.Crashed("health", exception);
                _lastProblem = exception.Message;
            }
            await Task.Delay(Watched() ? options.WatchedHealthEvery : options.HealthEvery, _stopping.Token)
                .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private bool Watched()
    {
        lock (_gate)
            return events.HasListeners || DateTimeOffset.UtcNow - _lastAsked < StillWatching;
    }

    private void Add(HealthReading reading)
    {
        lock (_gate)
        {
            _readings.Enqueue(reading);
            while (reading.TimeUtc - _readings.Peek().TimeUtc > Kept)
                _readings.Dequeue();
        }
        events.Send(new AgentEvent { Health = reading });
    }
}
