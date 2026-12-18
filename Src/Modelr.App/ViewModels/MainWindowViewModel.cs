using System.Net.Http;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Modelr.App.Services;
using Modelr.Core.Api;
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
        Settings = new SettingsViewModel(host);
        Make = new MakeViewModel(host);
        Queue = new QueueViewModel(host);
        Results = new ResultsViewModel(host)
        {
            Takers = Make.ThatTake,
            Use = (module, file) =>
            {
                Make.Use(module, file);
                SelectedTab = MakeTab;
            },
        };
        host.Link.StateChanged += state => host.Post(() => ShowLink(state));
        host.Link.Received += update => host.Post(() => Receive(update));
        host.Updates.StateChanged += ShowAppUpdate;
        ShowLink(host.Link.State);
        ShowAppUpdate(host.Updates.State);
        if (ConnectionRules.Problems(host.Settings.Connection).Count > 0)
            SelectedTab = SettingsTab;
    }

    public string Title => "Modelr v" + AppHost.Version + (_host.DevCopy ? " (dev)" : "");

    public HealthViewModel Health { get; }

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
        string? problem = await client.SaveSecretAsync(HuggingFace, value, CancellationToken.None);
        ShowSecrets(await client.SecretsAsync(CancellationToken.None));
        if (problem is not null)
            TokenText = problem;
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
        SaveTokenCommand.NotifyCanExecuteChanged();
        RemoveTokenCommand.NotifyCanExecuteChanged();
        Health.ShowConnected(IsConnected);
        if (IsConnected)
            _ = RefreshAsync();
    }

    private Task RefreshAsync() => AskAsync(async client =>
    {
        StatusView status = await client.StatusAsync(CancellationToken.None);
        ShowAgent(status.Update);
        ShowQueue(status.Queue);
        ShowSecrets(await client.SecretsAsync(CancellationToken.None));
        Health.Start(await client.HealthAsync(CancellationToken.None), status.HeatLimit);
        List<ModuleView> modules = await client.ModulesAsync(CancellationToken.None);
        _names = modules.ToDictionary(m => m.Id, m => m.Description?.Name ?? m.Id);
        JobsView jobs = await client.JobsAsync(CancellationToken.None);
        Make.Show(modules, [.. jobs.Finished.SelectMany(j => j.Results)]);
        await ShowJobsAsync(jobs);
        if (status.Update.State != UpdateState.Idle)
            await FollowAsync();
    });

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

    private async Task AskAsync(Func<AgentClient, Task> ask)
    {
        if (_host.Link.Client is not { } client)
            return;
        try
        {
            await ask(client);
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException or ObjectDisposedException or IOException)
        {
            // The connection went while asking. The link says so, and everything is asked again once it is back.
        }
    }

    private void Receive(AgentEvent update)
    {
        if (update.Health is { } reading)
            Health.Add(reading);
        if (update.Queue is { } queue)
            ShowQueue(queue);
        if (update is { LineOf: { } job, Line: { } line })
            Queue.AddLine(job, line);
        if (update.Job is { } changed)
            _ = JobsChangedAsync(changed);
    }

    /// <summary>Jobs change in bursts (queued, started, progress, finished): ask for the list once for each burst.</summary>
    private async Task JobsChangedAsync(JobView changed)
    {
        // A setup that finished changes what its module can do. Noted before anything else, so a burst can't hide it.
        _modulesChanged |= changed.Job is { Kind: Core.Jobs.JobKind.Setup, State: not (Core.Jobs.JobState.Queued or Core.Jobs.JobState.Running) };
        if (_jobsAsked)
            return;
        _jobsAsked = true;
        await Task.Delay(TimeSpan.FromMilliseconds(250));
        _jobsAsked = false;
        await AskAsync(async client => await ShowJobsAsync(await client.JobsAsync(CancellationToken.None)));
        if (_modulesChanged)
        {
            _modulesChanged = false;
            await AskAsync(async client => Make.Show(await client.ModulesAsync(CancellationToken.None), [.. Results.Results.Select(r => r.File)]));
        }
    }

    private async Task ShowJobsAsync(JobsView jobs)
    {
        await Queue.ShowAsync(jobs, Name);
        Results.Show(jobs, Name);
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
