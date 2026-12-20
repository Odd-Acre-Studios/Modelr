using Avalonia.Threading;
using Modelr.Core.Diagnostics;

namespace Modelr.App.Services;

/// <summary>
/// Notes in the log when the window stops answering for a while, so a freeze leaves a trace of when and how long. It
/// asks the window's thread to do nothing, twice a second, and times how long that takes.
/// </summary>
public sealed class WindowWatch(DiagLog log) : IDisposable
{
    private static readonly TimeSpan Busy = TimeSpan.FromSeconds(2);

    private readonly CancellationTokenSource _stop = new();

    public void Start() => _ = Task.Run(WatchAsync);

    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
    }

    private async Task WatchAsync()
    {
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                await Task.Delay(500, _stop.Token).ConfigureAwait(false);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
                if (clock.Elapsed > Busy)
                    log.WindowBusy(clock.Elapsed);
            }
        }
        catch (OperationCanceledException)
        {
            // Closing.
        }
    }
}
