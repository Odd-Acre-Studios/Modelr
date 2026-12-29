using Modelr.Agent.Mac;
using Modelr.Agent.Modules;
using Modelr.Agent.Programs;
using Modelr.Agent.Storage;
using Modelr.Core.Api;
using Modelr.Core.Diagnostics;
using Modelr.Core.Health;
using Modelr.Core.Jobs;
using Modelr.Core.Modules;

namespace Modelr.Agent.Jobs;

/// <summary>
/// Runs the queue. Jobs run one at a time, as every module shares one GPU and one pool of memory, except for modules that
/// say they can share: two long ones, and a short one beside them. See <see cref="Sharing"/>.
/// </summary>
public sealed class JobEngine(
    JobStore store, ModuleCatalog modules, AgentFolders folders, SettingsFile settings, ProgramRunner programs, IMachine machine,
    ILanguageModels languageModels, EventHub events, DiagLog log, LogRedactor redactor, AgentOptions options, SecretStore secrets) : IAsyncDisposable
{
    private const string PausedFact = "paused";
    private const int LongestLine = 2000;
    private const int MostLong = 2;

    private readonly Lock _gate = new();
    private readonly SemaphoreSlim _wake = new(0);
    private readonly CancellationTokenSource _stopping = new();
    // In the order they started.
    private readonly List<RunningJob> _running = [];
    private readonly HashSet<Task> _work = [];
    // Counts every start and end, so a stretch of time can be told to have had the same company throughout.
    private int _changes;
    private long? _freeMemory;
    private (int? Level, long Until)? _cooling;
    private string? _waiting;
    private bool _held;
    private Task _loop = Task.CompletedTask;

    /// <summary>The last heat level read, or null where it can't be.</summary>
    public int? Heat { get; private set; }

    public void Start()
    {
        int interrupted = store.InterruptRunning();
        if (interrupted > 0)
            log.JobsInterrupted(interrupted);
        _loop = Task.Run(RunQueueAsync);
    }

    public IReadOnlyList<Job> Add(JobKind kind, string module, IReadOnlyDictionary<string, string> values, int times, string? model = null)
    {
        List<Job> added = [];
        for (int i = 0; i < times; i++)
        {
            Job job = store.Add(kind, module, values, model);
            added.Add(job);
            log.JobQueued(job.Id, module, kind.ToString().ToLowerInvariant());
            Changed(job.Id);
        }
        _wake.Release();
        return added;
    }

    /// <summary>Cancels a waiting or running job; false if it has already finished or is stopping.</summary>
    public bool Cancel(string id)
    {
        lock (_gate)
        {
            if (_running.Find(r => r.Job.Id == id) is { } running)
                return running.Stop(JobState.Canceled, null);
            if (!store.TryChange(id, JobState.Queued, JobState.Canceled))
                return false;
        }
        log.JobFinished(id, "canceled", null);
        Changed(id);
        return true;
    }

    public bool Move(string id, int to)
    {
        if (!store.Move(id, to))
            return false;
        Changed(id);
        return true;
    }

    /// <summary>Starts nothing more until <see cref="Resume"/>, even after a restart. A running job carries on.</summary>
    public void Pause(string reason)
    {
        store.SetFact(PausedFact, reason);
        log.QueuePaused(reason);
        SendQueue();
    }

    public void Resume()
    {
        store.SetFact(PausedFact, null);
        log.QueueResumed();
        SendQueue();
        _wake.Release();
    }

    /// <summary>The latest heat level. Too much stops the job and pauses the queue.</summary>
    public void HeatRead(int? level)
    {
        if (level != Heat)
        {
            log.HeatChanged(Heat, level);
            Heat = level;
        }
        lock (_gate)
        {
            foreach (RunningJob running in _running.Where(r => level > (r.HighestHeat ?? -1)))
                running.HighestHeat = level;
            if (!TooHot)
                _cooling = null;
        }
        if (TooHot)
            StopForHeat();
    }

    /// <summary>The latest gauges, and what each program has used, to measure the jobs by.</summary>
    public void Look(HealthReading reading, IReadOnlyList<ProgramTime>? programs)
    {
        lock (_gate)
        {
            _freeMemory = reading.MemoryTotalBytes - reading.MemoryUsedBytes;
            foreach (RunningJob running in _running)
                running.Meter.Look(programs, reading);
        }
    }

    /// <summary>Starts nothing new and waits for what is running, so the agent can be replaced.</summary>
    public async Task HoldAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
            _held = true;
        while (Queue().RunningJob is not null)
            await Task.Delay(TimeSpan.FromMilliseconds(200), cancellationToken).ConfigureAwait(false);
    }

    public void LetGo()
    {
        lock (_gate)
            _held = false;
        _wake.Release();
    }

    public QueueView Queue()
    {
        string? paused = store.Fact(PausedFact);
        lock (_gate)
            return new QueueView(paused is not null, paused ?? _waiting, _running.FirstOrDefault()?.Job.Id) { AlsoRunning = [.. _running.Skip(1).Select(r => r.Job.Id)] };
    }

    public JobView View(Job job)
    {
        RunningJob? running;
        int? percent;
        lock (_gate)
        {
            running = _running.Find(r => r.Job.Id == job.Id);
            percent = running?.Percent;
        }
        return new(running is null ? job : job with { Use = running.Meter.Use() }, percent, Results(job));
    }

    public JobDetailView Detail(Job job)
    {
        JobView view = View(job);
        return new(view.Job, view.Percent, view.Results, store.Lines(job.Id));
    }

    public static FileView View(StoredFile file) =>
        new(file.Id, file.Name, file.Bytes, file.CreatedUtc) { JobId = file.JobId, Module = file.Module, About = file.About, FromPc = file.Module is null && file.JobId is null };

    /// <summary>Whether a job that hasn't run yet, or is running, uses this file.</summary>
    public bool InUse(string fileId) => store.Queued().Concat(store.Running()).Any(job => job.Values.Values.Contains(fileId));

    /// <summary>Something changed that the app should ask for again, such as a job cleared from the history.</summary>
    public void ListsChanged() => events.Send(new AgentEvent { Queue = Queue() });

    public async ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            _stopping.Cancel();
            foreach (RunningJob running in _running)
                running.Stop(JobState.Interrupted, "The agent stopped while this was running.");
        }
        await _loop.ConfigureAwait(false);
        Task[] left;
        lock (_gate)
            left = [.. _work];
        await Task.WhenAll(left).ConfigureAwait(false);
    }

    private IReadOnlyList<FileView> Results(Job job) => [.. store.Results(job.Id).Select(View)];

    private void Changed(string id)
    {
        if (store.Get(id) is { } job)
            events.Send(new AgentEvent { Job = View(job) });
    }

    private void SendQueue() => events.Send(new AgentEvent { Queue = Queue() });

    private async Task RunQueueAsync()
    {
        while (!_stopping.IsCancellationRequested)
        {
            try
            {
                if (TryStartNext() is { } running)
                    Begin(running);
                else
                    await _wake.WaitAsync(options.RecheckEvery, _stopping.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                // A full disk, say. The queue must outlive it, but not spin on it.
                log.Crashed("queue", exception);
                await Task.Delay(options.RecheckEvery, _stopping.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }

    private void Begin(RunningJob running)
    {
        // Under the lock, so that it is in the list before it can be taken out again.
        lock (_gate)
        {
            Task work = Task.Run(() => RunAndForgetAsync(running));
            _work.Add(work);
            _ = work.ContinueWith(done =>
            {
                lock (_gate)
                    _work.Remove(done);
            }, TaskScheduler.Default);
        }
    }

    /// <summary>Runs one to its end, whatever happens, and lets the queue look for what can start now.</summary>
    private async Task RunAndForgetAsync(RunningJob running)
    {
        try
        {
            await RunAsync(running).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            // As for the queue itself: a full disk, say.
            log.Crashed("queue", exception);
            await Task.Delay(options.RecheckEvery, _stopping.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
        finally
        {
            Forget(running);
            _wake.Release();
        }
    }

    private void Forget(RunningJob running)
    {
        lock (_gate)
        {
            if (_running.Remove(running))
                _changes++;
        }
    }

    /// <summary>
    /// The job to start now, or null. With nothing running, that is the first. One that needs the Mac to itself waits for all to
    /// end, and no long one is let past it, or it might wait for hours. A short one may pass: there is always room for one beside
    /// the long ones.
    /// </summary>
    private Job? Next(IReadOnlyList<Job> queued, out string? why)
    {
        why = null;
        RunningJob[] running;
        long? free;
        lock (_gate)
            (running, free) = ([.. _running], _freeMemory);
        if (running.Length == 0)
            return queued[0];
        if (running.Any(r => r.Stopping || r.Sharing == Sharing.Alone))
            return null;
        Job? next = null;
        if (queued.FirstOrDefault(j => SharingOf(j) != Sharing.Beside) is { } first && SharingOf(first) == Sharing.MakesRoom
            && running.Count(r => r.Sharing == Sharing.MakesRoom) < MostLong)
            next = first;
        if (running.All(r => r.Sharing != Sharing.Beside))
            next = queued.FirstOrDefault(j => SharingOf(j) == Sharing.Beside) ?? next;
        if (next is null)
            return null;
        long needed = modules.Find(next.Module)?.Module?.Description.BesideNeedsBytes ?? 0;
        if (needed > 0 && !(free >= needed))
        {
            why = $"There isn't enough free memory yet to run {next.Module} beside {running[0].Job.Module}.";
            return null;
        }
        return next;
    }

    /// <summary>Setting something up has the Mac to itself: it changes tools that others use.</summary>
    private Sharing SharingOf(Job job) => job.Kind == JobKind.Setup ? Sharing.Alone : modules.Find(job.Module)?.Module?.Description.Sharing ?? Sharing.Alone;

    private RunningJob? TryStartNext()
    {
        if (store.Fact(PausedFact) is not null || store.Queued() is not { Count: > 0 } queued)
        {
            WaitFor(null);
            return null;
        }
        if (Next(queued, out string? why) is not { } next)
        {
            WaitFor(why);
            return null;
        }
        if (TooHot)
        {
            Pause($"The Mac is too hot (level {Heat}).");
            return null;
        }
        if (machine.FindRunning(settings.Current.WaitForPrograms) is { } program)
        {
            WaitFor($"Waiting for {program} to finish.");
            return null;
        }
        WaitFor(null);
        lock (_gate)
        {
            // Canceled a moment ago, or the agent is stopping or about to be replaced.
            if (_held || _stopping.IsCancellationRequested || !store.TryChange(next.Id, JobState.Queued, JobState.Running))
                return null;
            var running = new RunningJob(next, SharingOf(next)) { HighestHeat = Heat };
            _running.Add(running);
            _changes++;
            return running;
        }
    }

    private void WaitFor(string? reason)
    {
        lock (_gate)
        {
            if (_waiting == reason)
                return;
            _waiting = reason;
        }
        SendQueue();
    }

    private async Task RunAsync(RunningJob running)
    {
        Job job = running.Job;
        log.JobStarted(job.Id, job.Module);
        Changed(job.Id);
        SendQueue();

        (JobState state, string? message) = await OutcomeAsync(running).ConfigureAwait(false);
        message = message is null ? null : redactor.Redact(message);

        // No more lines or results once it is over, then the state, then free for the next.
        running.End();
        lock (_gate)
        {
            store.TryChange(job.Id, JobState.Running, state, message, running.HighestHeat, running.Meter.Use());
            Forget(running);
        }
        log.JobFinished(job.Id, state.ToString().ToLowerInvariant(), message, running.HighestHeat);
        Changed(job.Id);
        SendQueue();
    }

    private async Task<(JobState State, string? Message)> OutcomeAsync(RunningJob running)
    {
        string name = running.Job.Module;
        Task work = Task.Run(() => ExecuteAsync(running));
        await Task.WhenAny(work, running.HadTimeToStopAsync(options.StopLimit)).ConfigureAwait(false);
        if (!work.IsCompleted)
        {
            _ = work.ContinueWith(late => log.ModuleError(name, late.Exception!), TaskContinuationOptions.OnlyOnFaulted);
            Pause($"The {name} module didn't stop when asked. Restart the agent before continuing.");
            return (running.StopState, "The module didn't stop when asked.");
        }
        try
        {
            await work.ConfigureAwait(false);
            return (JobState.Succeeded, null);
        }
        catch (ProgramsStuckException exception)
        {
            Pause(exception.Message + " Restart the Mac before continuing.");
            return (running.Stopping ? running.StopState : JobState.Failed, exception.Message);
        }
        catch (Exception) when (running.Stopping)
        {
            // Whatever it threw, it was told to stop.
            return (running.StopState, running.StopMessage);
        }
        catch (ModuleFailedException exception)
        {
            return (JobState.Failed, exception.Message);
        }
        catch (Exception exception)
        {
            log.ModuleError(name, exception);
            return (JobState.Failed, "The module had an error: " + exception.Message);
        }
    }

    private async Task ExecuteAsync(RunningJob running)
    {
        Job job = running.Job;
        CancellationToken cancellationToken = running.Token;
        ModuleEntry? entry = modules.Find(job.Module);
        if (entry?.Module is not { } module)
            throw new ModuleFailedException($"The {job.Module} module isn't available" + (entry?.Problem is { } why ? ": " + why : "."));

        string work = Directory.CreateDirectory(Path.Combine(folders.Work, job.Id)).FullName;
        try
        {
            var context = new ModuleContext(entry.Folder, folders.Tools, work, programs,
                line => Say(running, line), percent => Progress(running, percent), secrets.Read, EarlierInstall(), () => Heat,
                running.Meter, () => NeighborProcessors(running), () => AheadProcessors(running), amount => Did(running, amount));
            // The one it was queued with; or its first, for a job from before there was a choice.
            string? model = job.Model ?? module.Description.Models.FirstOrDefault()?.Id;
            if (model is not null && module.Description.Models.All(m => m.Id != model))
                throw new ModuleFailedException($"This module no longer has the model '{model}'.");
            IReadOnlyList<IRequirement> missing = await context.MissingAsync(module, cancellationToken, model).ConfigureAwait(false);
            if (job.Kind == JobKind.Setup)
            {
                await SetUpAsync(context, missing, cancellationToken).ConfigureAwait(false);
                return;
            }
            if (missing.Count > 0)
                throw new ModuleFailedException(model is null
                    ? "This module isn't set up yet. Set it up, then try again."
                    : "This model isn't set up yet. Set it up, then try again.");

            InputValues values = Values(module.Description, job);
            if (module.Description.NeedsMemory)
                await languageModels.UnloadAsync(context.Say, cancellationToken).ConfigureAwait(false);
            var run = new ModuleRun(context, values, folders, path => Keep(running, path), model);
            await module.RunAsync(run, cancellationToken).ConfigureAwait(false);
            if (run.Kept == 0)
                throw new ModuleFailedException("It finished, but made nothing.");
        }
        finally
        {
            DeleteWork(work);
        }
    }

    private async Task SetUpAsync(ModuleContext context, IReadOnlyList<IRequirement> missing, CancellationToken cancellationToken)
    {
        long needed = missing.Sum(r => r.DownloadBytes);
        if (needed > machine.FreeBytes(folders.Root))
            throw new ModuleFailedException($"There isn't enough free space. It needs about {needed / 1_000_000_000.0:0.0} GB.");
        foreach (IRequirement requirement in missing)
        {
            context.Say(requirement.Describe(context));
            await requirement.EnsureAsync(context, cancellationToken).ConfigureAwait(false);
            if (!await requirement.IsMetAsync(context, cancellationToken).ConfigureAwait(false))
                throw new ModuleFailedException($"'{requirement.Describe(context)}' finished, but it still isn't in place.");
        }
        context.Say(missing.Count == 0 ? "Everything was already in place." : "Everything is in place.");
    }

    /// <summary>Checked again here: the module or a file may have changed since the job was queued.</summary>
    private InputValues Values(ModuleDescription description, Job job)
    {
        CheckedValues found = ValueRules.Check(description, job.Values);
        foreach ((string id, string problem) in found.Problems)
            throw new ModuleFailedException($"{id}: {problem}");
        Dictionary<string, string> paths = [];
        foreach (InputDescription input in description.Inputs.Where(i => i.Type == InputType.File))
        {
            if (!found.Values.TryGetValue(input.Id, out string? fileId))
                continue;
            if (store.File(fileId) is not { } file || !File.Exists(file.Path))
                throw new ModuleFailedException($"{input.Id}: that file is gone.");
            paths[input.Id] = file.Path;
        }
        return new InputValues(found.Values, paths);
    }

    private void Say(RunningJob running, string line)
    {
        string text = redactor.Redact(line.Length > LongestLine ? line[..LongestLine] : line);
        // Sent inside too, so lines from a program's two outputs arrive in the order they are stored.
        running.TryAddLine(number =>
        {
            store.AddLine(running.Job.Id, number, text);
            events.Send(new AgentEvent { LineOf = running.Job.Id, Line = text });
        });
    }

    /// <summary>One that has only just started counts as using one, until it is measured.</summary>
    private double? NeighborProcessors(RunningJob running)
    {
        lock (_gate)
            return _running.Find(r => r != running && r.Sharing == Sharing.Beside) is { } other ? other.Meter.Processors ?? 1 : null;
    }

    /// <summary>Until it is at its real work, it counts as needing them all: what is started now would be in its way then.</summary>
    private double? AheadProcessors(RunningJob running)
    {
        lock (_gate)
        {
            return Ahead(running) is { } ahead
                ? ahead.Meter is { IsGoing: true, Processors: { } busy } ? busy : Environment.ProcessorCount
                : null;
        }
    }

    /// <summary>The one like this that started before it. Only with the lock.</summary>
    private RunningJob? Ahead(RunningJob running) => running.Sharing == Sharing.MakesRoom
        ? _running.TakeWhile(r => r != running).FirstOrDefault(r => r.Sharing == Sharing.MakesRoom)
        : null;

    private void Did(RunningJob running, double amount)
    {
        bool? shared;
        int changes;
        lock (_gate)
        {
            // Behind another it is slow on purpose. That says nothing about what sharing costs.
            shared = Ahead(running) is null ? _running.Count > 1 : null;
            changes = _changes;
        }
        running.Meter.Did(amount, shared, changes);
    }

    private void Progress(RunningJob running, int percent)
    {
        lock (_gate)
        {
            if (running.Percent == percent)
                return;
            running.Percent = percent;
        }
        Changed(running.Job.Id);
    }

    private void Keep(RunningJob running, string path)
    {
        // What made it goes with it, so it can still be told once the job is cleared from the history.
        if (!running.TryUse(() => store.AddFile(running.Job.Id, Path.GetFileName(path), path, new FileInfo(path).Length,
                running.Job.Module, running.Job.Values.GetValueOrDefault("prompt"))))
            throw new OperationCanceledException();
        Changed(running.Job.Id);
    }

    private static void DeleteWork(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Still held open for a moment. It is cleared the next time the agent starts.
        }
    }

    /// <summary>The old script's folder, if this Mac has one.</summary>
    internal string? EarlierInstall() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), settings.Current.EarlierInstall);

    private bool TooHot => Heat >= settings.Current.HeatLimit;

    /// <summary>
    /// One at a time, and the short one first, then the newest: the next goes only if the Mac doesn't cool down by that, or gets
    /// hotter still. Hours of work can be in the longest.
    /// </summary>
    private void StopForHeat()
    {
        string reason = $"The Mac got too hot (level {Heat}).";
        lock (_gate)
        {
            List<RunningJob> going = [.. _running.Where(r => !r.Stopping)];
            if (going.Count == 0 || (_cooling is { } cooling && Heat <= cooling.Level && Environment.TickCount64 < cooling.Until))
                return;
            if (_running.Count > 1)
                _cooling = (Heat, Environment.TickCount64 + (long)options.CoolingTime.TotalMilliseconds);
            // Paused before it stops, or the next job could slip in.
            store.SetFact(PausedFact, reason);
            (going.Find(r => r.Sharing == Sharing.Beside) ?? going[^1]).Stop(JobState.Failed, reason + " The job was stopped.");
        }
        log.QueuePaused(reason);
        SendQueue();
    }
}
