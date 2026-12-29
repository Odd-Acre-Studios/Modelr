using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Modelr.Agent.Jobs;
using Modelr.Core.Api;
using Modelr.Core.Diagnostics;

namespace Modelr.Agent.Updates;

/// <summary>
/// Keeps the agent up to date from its public releases. It looks every hour and installs when asked. A new version is
/// downloaded, checked and run once before anything changes; then the agent waits for the running job and restarts.
/// </summary>
public sealed class Updater(
    HttpClient http, InstallFolder? install, JobEngine engine, DiagLog log, string current, AgentOptions options) : IAsyncDisposable
{
    public const string Package = "modelr-agent-osx-arm64.tar.gz";

    private static readonly TimeSpan CheckEvery = TimeSpan.FromHours(1);

    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _stopping = new();
    private readonly TaskCompletionSource _restart = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task _checking = Task.CompletedTask;
    private Task _work = Task.CompletedTask;
    private UpdateState _state;
    private string? _latest;
    private DateTimeOffset? _checked;
    private string? _checkProblem;
    private string? _updateProblem;

    /// <summary>Finishes when a new version is in place and the agent should stop, to be started again as that one.</summary>
    public Task Restart => _restart.Task;

    public void Start()
    {
        if (install is not null)
            _checking = Task.Run(RunAsync);
    }

    public UpdateView View()
    {
        lock (_gate)
        {
            return new UpdateView(current, _state)
            {
                Latest = _latest,
                CheckedUtc = _checked,
                Available = install is not null && ReleaseVersion.IsNewer(_latest, current),
                Holdup = Holdup(),
            };
        }
    }

    /// <summary>Looks for a newer version now, and waits for the answer.</summary>
    public async Task<UpdateView> CheckAsync(CancellationToken cancellationToken)
    {
        if (TryBegin(UpdateState.Checking))
        {
            try
            {
                await LookAsync(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                Set(UpdateState.Idle);
            }
        }
        return View();
    }

    /// <summary>Looks, and installs a newer version if there is one. Returns at once; <see cref="View"/> says how it goes.</summary>
    public UpdateView Update()
    {
        if (install is not null && TryBegin(UpdateState.Checking))
            _work = Task.Run(UpdateAsync);
        return View();
    }

    public async ValueTask DisposeAsync()
    {
        await _stopping.CancelAsync().ConfigureAwait(false);
        await _checking.ConfigureAwait(false);
        await _work.ConfigureAwait(false);
    }

    private string? Holdup()
    {
        if (install is null)
            return "This copy wasn't installed, so it doesn't update.";
        QueueView queue = engine.Queue();
        if (_state == UpdateState.WaitingForJob && queue is { RunningJob: { } first, AlsoRunning: { Count: > 0 } others })
            return $"Jobs {string.Join(", ", others.Prepend(first))} are running. It goes in when they have all finished, or cancel them.";
        if (_state == UpdateState.WaitingForJob && queue.RunningJob is { } job)
            return $"Job {job} is running. It goes in when that finishes, or cancel the job.";
        if ((_updateProblem ?? _checkProblem) is { } problem)
            return problem;
        // Once there is a newer one than the one that failed, that is no longer in the way.
        return install.Failed is { } failed && (_latest is null || _latest == failed)
            ? $"{failed} didn't start properly, so the Mac went back to {current}. The reason is in the log. Updating tries again."
            : null;
    }

    private bool TryBegin(UpdateState state)
    {
        lock (_gate)
        {
            if (_state != UpdateState.Idle)
                return false;
            _state = state;
            return true;
        }
    }

    private void Set(UpdateState state)
    {
        lock (_gate)
            _state = state;
    }

    private async Task RunAsync()
    {
        try
        {
            if (install!.Trying is { } trying && trying == current)
            {
                // It is up and answering. If it still is in a moment, it has proved itself.
                await Task.Delay(options.ConfirmAfter, _stopping.Token).ConfigureAwait(false);
                install.Confirm(current);
                log.UpdateConfirmed(current);
            }
            while (true)
            {
                await CheckAsync(_stopping.Token).ConfigureAwait(false);
                await Task.Delay(CheckEvery, _stopping.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
        {
            // Stopping.
        }
        catch (Exception exception)
        {
            log.Crashed("updates", exception);
            lock (_gate)
                _checkProblem = "Checking for updates stopped: " + exception.Message;
        }
    }

    private async Task<string?> LookAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(TimeSpan.FromSeconds(30));
            Release? release = await http.GetFromJsonAsync<Release>(options.LatestRelease, limit.Token).ConfigureAwait(false);
            string latest = ReleaseVersion.Parse(release?.Tag)?.ToString() ?? throw new InvalidDataException("the answer made no sense");
            lock (_gate)
                (_latest, _checked, _checkProblem) = (latest, DateTimeOffset.UtcNow, null);
            return latest;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested
            && exception is HttpRequestException or JsonException or InvalidDataException or OperationCanceledException)
        {
            string problem = "Couldn't check for updates: "
                + (exception is OperationCanceledException ? "GitHub didn't answer in time." : exception.Message);
            log.UpdateFailed(problem);
            lock (_gate)
                _checkProblem = problem;
            return null;
        }
    }

    private async Task UpdateAsync()
    {
        bool held = false;
        lock (_gate)
            _updateProblem = null;
        try
        {
            if (await LookAsync(_stopping.Token).ConfigureAwait(false) is not { } latest || !ReleaseVersion.IsNewer(latest, current))
                return;
            Set(UpdateState.Downloading);
            log.UpdateStarted(latest);
            await DownloadAsync(latest, _stopping.Token).ConfigureAwait(false);
            Set(UpdateState.WaitingForJob);
            held = true;
            await engine.HoldAsync(_stopping.Token).ConfigureAwait(false);
            install!.SwitchTo(latest);
            Set(UpdateState.Restarting);
            log.UpdateReady(latest);
            held = false; // the agent is on its way out, so nothing more should start
            _restart.TrySetResult();
        }
        catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
        {
            // Stopping.
        }
        catch (Exception exception)
        {
            string problem = "The update didn't go in: " + exception.Message;
            log.UpdateFailed(problem);
            lock (_gate)
                _updateProblem = problem;
        }
        finally
        {
            if (held)
                engine.LetGo();
            if (!_restart.Task.IsCompleted)
                Set(UpdateState.Idle);
        }
    }

    private async Task DownloadAsync(string version, CancellationToken cancellationToken)
    {
        string target = install!.VersionFolder(version);
        string partial = target + ".partial";
        if (Directory.Exists(partial))
            Directory.Delete(partial, recursive: true);
        Directory.CreateDirectory(partial);
        try
        {
            string archive = Path.Combine(partial, Package);
            Uri from = new(string.Format(System.Globalization.CultureInfo.InvariantCulture, options.ReleaseFiles, version, Package));
            string expected = (await http.GetStringAsync(from + ".sha256", cancellationToken).ConfigureAwait(false)).Split(' ')[0].Trim();
            await using (Stream download = await http.GetStreamAsync(from, cancellationToken).ConfigureAwait(false))
            await using (FileStream file = File.Create(archive))
            {
                // Under the same speed limit as every other download.
                byte[] buffer = new byte[1 << 20];
                int read;
                while ((read = await download.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    await Kit.Bandwidth.UseAsync(read, cancellationToken).ConfigureAwait(false);
                }
            }

            await using (FileStream file = File.OpenRead(archive))
            {
                string actual = Convert.ToHexStringLower(await SHA256.HashDataAsync(file, cancellationToken).ConfigureAwait(false));
                if (actual != expected)
                    throw new InvalidDataException("the download was damaged. Try again.");
                file.Position = 0;
                await using var unzipped = new GZipStream(file, CompressionMode.Decompress);
                await TarFile.ExtractToDirectoryAsync(unzipped, partial, overwriteFiles: false, cancellationToken).ConfigureAwait(false);
            }
            File.Delete(archive);
            await TryOutAsync(partial, version, cancellationToken).ConfigureAwait(false);

            if (Directory.Exists(target))
                Directory.Delete(target, recursive: true); // left by a try that failed
            Directory.Move(partial, target);
        }
        catch
        {
            if (Directory.Exists(partial))
                Directory.Delete(partial, recursive: true);
            throw;
        }
    }

    /// <summary>Runs the new version just to say its name: a build this Mac won't run is found before it matters.</summary>
    private static async Task TryOutAsync(string folder, string version, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(Path.Combine(folder, "modelr-agent"), ["version"]) { RedirectStandardOutput = true };
        using Process program = Process.Start(start)!;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(60));
        try
        {
            string said = (await program.StandardOutput.ReadToEndAsync(limit.Token).ConfigureAwait(false)).Trim();
            await program.WaitForExitAsync(limit.Token).ConfigureAwait(false);
            if (program.ExitCode != 0 || said != version)
                throw new InvalidDataException($"the new version doesn't run on this Mac (it said '{said}', code {program.ExitCode}).");
        }
        catch (OperationCanceledException)
        {
            program.Kill(entireProcessTree: true);
            cancellationToken.ThrowIfCancellationRequested();
            throw new InvalidDataException("the new version doesn't start on this Mac.");
        }
    }

    private sealed record Release([property: JsonPropertyName("tag_name")] string? Tag);
}
