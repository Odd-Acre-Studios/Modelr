using Modelr.Core.Diagnostics;

namespace Modelr.Core.AppUpdates;

/// <summary>Where the app is with updating itself (the agent has its own: UpdateView).</summary>
public enum AppUpdateStatus
{
    /// <summary>Not an installed copy (run from the code): there is no feed to check.</summary>
    Disabled,
    Idle,
    Checking,
    NotAvailable,
    Available,
    Downloading,
    Downloaded,
    Error,
}

/// <param name="Version">The offered version, when known.</param>
/// <param name="Percent">Download progress 0-100 while downloading.</param>
/// <param name="Error">The last error, redacted.</param>
public sealed record AppUpdateState(AppUpdateStatus Status, string? Version = null, int? Percent = null, string? Error = null);

/// <summary>The installer's update feed (Velopack in the app, a fake in tests).</summary>
public interface IUpdater
{
    /// <summary>False for a copy run from the code, which has nothing to update.</summary>
    bool IsInstalled { get; }

    /// <summary>The newer version on the feed, or null when this one is current.</summary>
    Task<string?> CheckAsync(CancellationToken cancellationToken);

    /// <summary>Downloads the version <see cref="CheckAsync"/> found.</summary>
    Task DownloadAsync(Action<int> progress, CancellationToken cancellationToken);

    /// <summary>Exits, applies the downloaded update and starts the new version.</summary>
    void ApplyAndRestart();

    /// <summary>Applies the downloaded update once this process has exited, without restarting.</summary>
    void ApplyOnExit();
}

/// <summary>
/// Updates on Velopack: check shortly after launch and hourly, download in the
/// background, install on quit, and let the user restart into it sooner from the banner.
/// </summary>
/// <remarks>
/// Runs on the UI thread: <see cref="Start"/> captures its context, and timer callbacks post back to it.
/// </remarks>
public sealed class UpdateService(IUpdater updater, TimeProvider time, DiagLog log) : IDisposable
{
    public static readonly TimeSpan FirstCheckDelay = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan CheckInterval = TimeSpan.FromHours(1);

    private readonly CancellationTokenSource _stop = new();
    private ITimer? _timer;
    private bool _busy;

    public AppUpdateState State { get; private set; } = new(AppUpdateStatus.Idle);

    public event Action<AppUpdateState>? StateChanged;

    public bool IsDownloaded => State.Status == AppUpdateStatus.Downloaded;

    /// <summary>Starts the schedule, or reports <see cref="AppUpdateStatus.Disabled"/> for a dev build.</summary>
    public void Start()
    {
        if (!updater.IsInstalled)
        {
            Set(new AppUpdateState(AppUpdateStatus.Disabled));
            log.AppUpdatesOff();
            return;
        }
        SynchronizationContext? loop = SynchronizationContext.Current;
        _timer = time.CreateTimer(_ => Post(loop, () => _ = CheckAsync()), null, FirstCheckDelay, CheckInterval);
    }

    /// <summary>Checks now ("Check for updates"), downloading what it finds.</summary>
    public async Task CheckAsync()
    {
        // One check or download at a time, and nothing more to fetch once an update is ready.
        if (State.Status == AppUpdateStatus.Disabled || _busy || IsDownloaded || _stop.IsCancellationRequested)
            return;
        _busy = true;
        try
        {
            Set(new AppUpdateState(AppUpdateStatus.Checking));
            string? version = await updater.CheckAsync(_stop.Token);
            if (version is null)
            {
                Set(new AppUpdateState(AppUpdateStatus.NotAvailable));
                return;
            }
            log.AppUpdateFound(version);
            Set(new AppUpdateState(AppUpdateStatus.Available, version));
            SynchronizationContext? loop = SynchronizationContext.Current;
            await updater.DownloadAsync(p => Post(loop, () => Progress(version, p)), _stop.Token);
            Set(new AppUpdateState(AppUpdateStatus.Downloaded, version));
            log.AppUpdateDownloaded(version);
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested)
        {
            // Shutting down.
        }
        catch (Exception ex)
        {
            string error = log.Redactor.Redact(ex.Message);
            Set(new AppUpdateState(AppUpdateStatus.Error, Error: error));
            log.AppUpdateFailed(error);
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>Restarts into the downloaded update ("Restart &amp; install"); ignored before then.</summary>
    public void Install()
    {
        if (!IsDownloaded)
            return;
        log.AppUpdateInstalling(State.Version ?? "?");
        updater.ApplyAndRestart();
    }

    /// <summary>Call when the app quits: a downloaded update installs then.</summary>
    public void OnQuit()
    {
        if (IsDownloaded)
            updater.ApplyOnExit();
    }

    private void Progress(string version, int percent)
    {
        // A late progress tick must not undo Downloaded or an error.
        if (State.Status is AppUpdateStatus.Available or AppUpdateStatus.Downloading)
            Set(new AppUpdateState(AppUpdateStatus.Downloading, version, Math.Clamp(percent, 0, 100)));
    }

    private void Set(AppUpdateState state)
    {
        if (state == State)
            return;
        State = state;
        StateChanged?.Invoke(state);
    }

    private static void Post(SynchronizationContext? loop, Action action)
    {
        if (loop is null)
            action();
        else
            loop.Post(_ => action(), null);
    }

    public void Dispose()
    {
        _timer?.Dispose();
        _timer = null;
        // Canceled, not disposed: a check still unwinding reads its token.
        _stop.Cancel();
    }
}
