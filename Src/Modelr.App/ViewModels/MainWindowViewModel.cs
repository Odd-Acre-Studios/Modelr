using System.Net.Http;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Modelr.App.Services;
using Modelr.Core.Api;
using Modelr.Core.Health;
using Modelr.Core.AppUpdates;
using Modelr.Core.Connection;
using Modelr.Platform;

namespace Modelr.App.ViewModels;

/// <summary>The window: the connection, the agent's version and the pages.</summary>
public sealed partial class MainWindowViewModel : ObservableObject
{
    public const int MakeTab = 0;
    public const int QueueTab = 1;
    public const int ResultsTab = 2;
    public const int HealthTab = 3;
    public const int SettingsTab = 4;

    private readonly AppHost _host;
    private bool _following;
    private bool _jobsAsked;
    private bool _modulesChanged;
    private Dictionary<string, string> _names = [];

    public MainWindowViewModel(AppHost host)
    {
        _host = host;
        Health = new HealthViewModel();
        MacFiles = new MacFilesViewModel(host) { Changed = () => _ = AskAsync(FetchJobsAsync) };
        Settings = new SettingsViewModel(host);
        Make = new MakeViewModel(host);
        Queue = new QueueViewModel(host);
        Results = new ResultsViewModel(host)
        {
            Takers = Make.ThatTake,
            MacChanged = () => _ = AskAsync(FetchJobsAsync),
            Use = (module, file) =>
            {
                Make.Use(module, file);
                SelectedTab = MakeTab;
            },
        };
        host.Link.StateChanged += state => host.Post(() => ShowLink(state));
        // In batches: a tool can print hundreds of lines a second, and the window must stay free to use meanwhile.
        host.Link.Received += update =>
        {
            _incoming.Enqueue(update);
            if (Interlocked.Exchange(ref _receiving, 1) == 0)
                host.Post(ReceiveAll);
        };
        host.Updates.StateChanged += ShowAppUpdate;
        host.Problem += problem => ProblemText = problem;
        ShowLink(host.Link.State);
        ShowAppUpdate(host.Updates.State);
        if (ConnectionRules.Problems(host.Settings.Connection).Count > 0)
            SelectedTab = SettingsTab;
    }

    public string Title => "Modelr v" + AppHost.Version + (_host.DevCopy ? " (dev)" : "");

    public string About => $".NET {Environment.Version}, {System.Runtime.InteropServices.RuntimeInformation.OSDescription}";

    public bool CanStartWithWindows => _host.CanStartWithWindows;

    public string StartWithWindowsNote => _host.CanStartWithWindows ? "" : "Only the installed app can start with Windows.";

    public bool StartWithWindows
    {
        get => _host.Settings.StartWithWindows;
        set
        {
            _host.Log.UserAction(value ? "start with Windows" : "don't start with Windows");
            ProblemText = _host.Change(s => s with { StartWithWindows = value }) ?? ProblemText;
            OnPropertyChanged();
        }
    }


    public HealthViewModel Health { get; }

    public MacFilesViewModel MacFiles { get; }

    public SettingsViewModel Settings { get; }

    public MakeViewModel Make { get; }

    public QueueViewModel Queue { get; }

    public ResultsViewModel Results { get; }

    [ObservableProperty]
    public partial int SelectedTab { get; set; }

    [ObservableProperty]
    public partial LinkState Link { get; private set; } = new(LinkStatus.NotSetUp);

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckAgentCommand), nameof(UpdateAgentCommand))]
    public partial bool IsConnected { get; private set; }

    /// <summary>The agent's version and what is keeping it from updating.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UpdateAgentCommand))]
    public partial UpdateView? Agent { get; private set; }

    [ObservableProperty]
    public partial string AgentText { get; private set; } = "";

    [ObservableProperty]
    public partial string QueueText { get; private set; } = "";

    /// <summary>Typed here, sent to the Mac, then cleared. Never kept on this PC or shown again.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveTokenCommand))]
    public partial string Token { get; set; } = "";

    [ObservableProperty]
    public partial string TokenText { get; private set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveTokenCommand))]
    public partial bool HasToken { get; private set; }

    /// <summary>What went wrong, until dismissed.</summary>
    [ObservableProperty]
    public partial string? ProblemText { get; private set; }

    /// <summary>Megabits a second, or 0 for none: the agent's setting, kept on the Mac.</summary>
    [ObservableProperty]
    public partial string DownloadLimit { get; set; } = "";

    [ObservableProperty]
    public partial UpdateBanner? Banner { get; private set; }

    [ObservableProperty]
    public partial UpdateStatusText AppUpdate { get; private set; } = UpdateStatusText.From(new AppUpdateState(AppUpdateStatus.Idle));

    private bool CanCheckAgent => IsConnected;

    private bool CanUpdateAgent => IsConnected && Agent is { Available: true, State: UpdateState.Idle };

    [RelayCommand(CanExecute = nameof(CanCheckAgent))]
    private Task CheckAgent()
    {
        _host.Log.UserAction("check for an agent update");
        return AskAsync(async client => ShowAgent(await client.CheckForUpdateAsync(CancellationToken.None)));
    }

    [RelayCommand(CanExecute = nameof(CanUpdateAgent))]
    private async Task UpdateAgent()
    {
        _host.Log.UserAction("update the agent");
        await AskAsync(async client => ShowAgent(await client.InstallUpdateAsync(CancellationToken.None)));
        await FollowAsync();
    }

    private bool CanSaveToken => IsConnected && Token.Trim().Length > 0;

    [RelayCommand(CanExecute = nameof(CanSaveToken))]
    private Task SaveToken() => AskAsync(async client =>
    {
        _host.Log.UserAction("save the Hugging Face token");
        string value = Token.Trim();
        Token = "";
        if (await client.SaveSecretAsync(HuggingFace, value, CancellationToken.None) is { } problem)
        {
            ProblemText = problem;
            return;
        }
        ShowSecrets(await client.SecretsAsync(CancellationToken.None));
    });

    private bool CanRemoveToken => IsConnected && HasToken;

    [RelayCommand(CanExecute = nameof(CanRemoveToken))]
    private Task RemoveToken() => AskAsync(async client =>
    {
        _host.Log.UserAction("remove the Hugging Face token");
        await client.RemoveSecretAsync(HuggingFace, CancellationToken.None);
        ShowSecrets(await client.SecretsAsync(CancellationToken.None));
    });

    private const string HuggingFace = "huggingface";

    private void ShowSecrets(IReadOnlyList<string> names)
    {
        HasToken = names.Contains(HuggingFace);
        TokenText = HasToken
            ? "A token is saved on the Mac, readable only there. It is used only to download models."
            : "Some models need a free Hugging Face account. Make a read token at huggingface.co, under Settings > Access Tokens.";
    }

    [RelayCommand]
    private void DismissProblem() => ProblemText = null;

    [RelayCommand]
    private void OpenLogs() => _host.Shell.Open(Path.Combine(_host.DataFolder, "logs"));

    [RelayCommand]
    private void OpenSettingsFolder() => _host.Shell.Open(_host.DataFolder);

    [RelayCommand(CanExecute = nameof(CanCheckAgent))]
    private Task SaveDownloadLimit() => AskAsync(async client =>
    {
        if (!int.TryParse(DownloadLimit.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int mbps))
        {
            ProblemText = "The download limit should be a whole number of megabits a second, or 0 for no limit.";
            return;
        }
        _host.Log.UserAction("change the download limit");
        // The agent's other settings as they are, with only this one changed.
        Core.Settings.AgentSettings saved = await client.SaveSettingsAsync(
            await client.SettingsAsync(CancellationToken.None) with { DownloadLimitMbps = mbps }, CancellationToken.None);
        DownloadLimit = saved.DownloadLimitMbps.ToString(System.Globalization.CultureInfo.InvariantCulture);
    });

    [RelayCommand]
    private Task CheckApp()
    {
        _host.Log.UserAction("check for an app update");
        return _host.Updates.CheckAsync();
    }

    [RelayCommand]
    private void InstallApp()
    {
        _host.Log.UserAction("restart and install the app update");
        _host.Updates.Install();
    }

    private void ShowLink(LinkState state)
    {
        Link = state;
        IsConnected = state.Status == LinkStatus.Connected;
        SaveDownloadLimitCommand.NotifyCanExecuteChanged();
        SaveTokenCommand.NotifyCanExecuteChanged();
        RemoveTokenCommand.NotifyCanExecuteChanged();
        Health.ShowConnected(IsConnected);
        if (IsConnected)
            _ = RefreshAsync();
    }

    /// <summary>Everything, asked for afresh. Each part on its own, so one an older agent can't answer doesn't stop the rest.</summary>
    private async Task RefreshAsync()
    {
        await AskAsync(async client =>
        {
            StatusView status = await client.StatusAsync(CancellationToken.None);
            ShowAgent(status.Update);
            ShowQueue(status.Queue);
            if (ReleaseVersion.IsNewer(AppHost.Version, status.Update.Current) && !_host.DevCopy)
                ProblemText = $"The agent on the Mac is v{status.Update.Current}, older than this app. Update it in Settings, under Agent on the Mac.";
            Health.Start(await client.HealthAsync(CancellationToken.None), status.HeatLimit);
        });
        await AskAsync(async client => ShowSecrets(await client.SecretsAsync(CancellationToken.None)), quietly: true);
        await AskAsync(async client => DownloadLimit = (await client.SettingsAsync(CancellationToken.None)).DownloadLimitMbps
            .ToString(System.Globalization.CultureInfo.InvariantCulture), quietly: true);
        await AskAsync(async client =>
        {
        List<ModuleView> modules = await client.ModulesAsync(CancellationToken.None);
        _names = modules.ToDictionary(m => m.Id, m => m.Description?.Name ?? m.Id);
        int fetch = ++_jobsFetched;
        JobsView jobs = await client.JobsAsync(CancellationToken.None);
        Make.Show(modules, [.. jobs.Finished.SelectMany(j => j.Results)]);
        if (fetch == _jobsFetched)
            await ShowJobsAsync(client, jobs, fetch);
        });
        if (Agent is { State: not UpdateState.Idle })
            await FollowAsync();
    }

    /// <summary>Shows an agent update as it goes, until it is done or the agent restarts.</summary>
    private async Task FollowAsync()
    {
        if (_following)
            return;
        _following = true;
        try
        {
            while (IsConnected && Agent is { State: not UpdateState.Idle })
            {
                await Task.Delay(TimeSpan.FromSeconds(1));
                await AskAsync(async client => ShowAgent(await client.UpdateAsync(CancellationToken.None)));
            }
        }
        finally
        {
            _following = false;
        }
    }

    /// <param name="quietly">For what an older agent may not know: then it is simply left out.</param>
    private async Task AskAsync(Func<AgentClient, Task> ask, bool quietly = false)
    {
        if (_host.Link.Client is not { } client)
            return;
        try
        {
            await ask(client);
        }
        catch (AgentException exception)
        {
            if (!quietly)
                ProblemText = exception.Message;
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException or ObjectDisposedException or IOException)
        {
            // The connection went while asking. The link says so, and everything is asked again once it is back.
        }
    }

    private readonly System.Collections.Concurrent.ConcurrentQueue<AgentEvent> _incoming = new();
    private int _receiving;

    /// <summary>Everything that has arrived since last time, at once.</summary>
    private void ReceiveAll()
    {
        Volatile.Write(ref _receiving, 0);
        List<AgentEvent> updates = [];
        while (_incoming.TryDequeue(out AgentEvent? update))
            updates.Add(update);
        if (updates.Count == 0)
            return;
        Health.Add([.. updates.Select(u => u.Health).OfType<HealthReading>()]);
        if (updates.LastOrDefault(u => u.Queue is not null)?.Queue is { } queue)
        {
            ShowQueue(queue);
            // The agent says the lists changed this way too, such as when finished jobs are cleared.
            _ = JobsChangedAsync(null);
        }
        foreach (IGrouping<string, AgentEvent> lines in updates.Where(u => u is { LineOf: not null, Line: not null }).GroupBy(u => u.LineOf!))
            Queue.AddLines(lines.Key, [.. lines.Select(u => u.Line!)]);
        List<JobView> changed = [.. updates.Select(u => u.Job).OfType<JobView>()];
        // Only how far the running job has got: shown where it is, without asking for every job again.
        if (changed.Count > 0 && !changed.All(Queue.UpdateRunning))
            _ = JobsChangedAsync(changed[^1]);
        foreach (JobView job in changed.Where(j => j.Job is { Kind: Core.Jobs.JobKind.Setup } && j.Job.State is not (Core.Jobs.JobState.Queued or Core.Jobs.JobState.Running)))
            _modulesChanged = true;
    }

    /// <summary>Jobs change in bursts (queued, started, progress, finished): ask for the list once for each burst.</summary>
    private async Task JobsChangedAsync(JobView? changed)
    {
        // A setup that finished changes what its module can do. Noted before anything else, so a burst can't hide it.
        _modulesChanged |= changed?.Job is { Kind: Core.Jobs.JobKind.Setup, State: not (Core.Jobs.JobState.Queued or Core.Jobs.JobState.Running) };
        if (_jobsAsked)
            return;
        _jobsAsked = true;
        await Task.Delay(TimeSpan.FromMilliseconds(250));
        _jobsAsked = false;
        await AskAsync(FetchJobsAsync);
        if (_modulesChanged)
        {
            _modulesChanged = false;
            await AskAsync(async client => Make.Show(await client.ModulesAsync(CancellationToken.None), [.. Results.Results.Select(r => r.File)]));
        }
    }

    private int _jobsFetched;

    /// <summary>
    /// The jobs, asked for afresh. Only the newest answer is shown: two can be on their way at once, and an older one
    /// arriving last would show jobs as they were, with nothing coming to correct it.
    /// </summary>
    private async Task FetchJobsAsync(AgentClient client)
    {
        int fetch = ++_jobsFetched;
        JobsView jobs = await client.JobsAsync(CancellationToken.None);
        if (fetch == _jobsFetched)
            await ShowJobsAsync(client, jobs, fetch);
    }

    /// <summary>The jobs, and the files on the Mac: what Results, Make's file lists and the Mac's files show.</summary>
    /// <param name="fetch">Which asking this is, as the files are asked for after the jobs and can be overtaken too.</param>
    private async Task ShowJobsAsync(AgentClient client, JobsView jobs, int fetch)
    {
        await Queue.ShowAsync(jobs, Name);
        List<FileView>? files;
        try
        {
            files = await client.FilesAsync(CancellationToken.None);
        }
        catch (AgentException)
        {
            files = null; // an agent from before it listed its files: its jobs' results will do
        }
        if (fetch != _jobsFetched)
            return; // asked for again meanwhile: that answer is newer, and may already be showing
        if (files is null)
        {
            Results.Show(jobs, Name);
            Make.ShowFiles([.. Results.Results.Where(r => r.OnMac).Select(r => r.File)]);
            return;
        }
        Results.Show(files, Name);
        // What has just been made can be used straight away; what was deleted is offered no more.
        Make.ShowFiles(files);
        MacFiles.Show(files, Name);
    }

    private string Name(string module) => _names.GetValueOrDefault(module) ?? module;

    private void ShowAgent(UpdateView update)
    {
        Agent = update;
        AgentText = string.Join("\n", UpdateText.Lines(update, DateTimeOffset.UtcNow));
    }

    private void ShowQueue(QueueView queue)
    {
        Queue.ShowQueue(queue);
        QueueText = QueueLine(queue);
    }

    private static string QueueLine(QueueView queue) => queue switch
    {
        { Paused: true } => "Queue paused. " + queue.Reason,
        { Reason: { } reason } => reason,
        { RunningJob: not null } => "A job is running.",
        _ => "Nothing is running.",
    };

    private void ShowAppUpdate(AppUpdateState state)
    {
        Banner = UpdateBanner.From(state);
        AppUpdate = UpdateStatusText.From(state);
    }
}
