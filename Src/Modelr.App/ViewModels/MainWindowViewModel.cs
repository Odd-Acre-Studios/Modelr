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
    public const int HealthTab = 0;
    public const int SettingsTab = 1;

    private readonly AppHost _host;
    private bool _following;

    public MainWindowViewModel(AppHost host)
    {
        _host = host;
        Health = new HealthViewModel();
        Settings = new SettingsViewModel(host);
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
        Health.ShowConnected(IsConnected);
        if (IsConnected)
            _ = RefreshAsync();
    }

    private Task RefreshAsync() => AskAsync(async client =>
    {
        StatusView status = await client.StatusAsync(CancellationToken.None);
        ShowAgent(status.Update);
        ShowQueue(status.Queue);
        Health.Start(await client.HealthAsync(CancellationToken.None), status.HeatLimit);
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
    }

    private void ShowAgent(UpdateView update)
    {
        Agent = update;
        AgentText = string.Join("\n", UpdateText.Lines(update, DateTimeOffset.UtcNow));
    }

    private void ShowQueue(QueueView queue) => QueueText = queue switch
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
