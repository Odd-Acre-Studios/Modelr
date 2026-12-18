using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Modelr.App.Services;
using Modelr.Core.Api;
using Modelr.Core.Jobs;
using Modelr.Platform;

namespace Modelr.App.ViewModels;

/// <summary>One job in a list.</summary>
public sealed partial class JobRowViewModel(JobView view, string title, QueueViewModel queue) : ObservableObject
{
    public JobView View { get; } = view;

    public string Title { get; } = title;

    public string State => JobText.State(View);

    public bool IsTrouble => JobText.IsTrouble(View.Job);

    public double Percent => View.Percent ?? 0;

    [RelayCommand]
    private Task Cancel() => queue.CancelAsync(this);

    [RelayCommand]
    private Task MoveUp() => queue.MoveAsync(this, -1);

    [RelayCommand]
    private Task MoveDown() => queue.MoveAsync(this, +1);
}

/// <summary>What is running, with its output as it comes, what is waiting, and what has just finished.</summary>
public sealed partial class QueueViewModel(AppHost host) : ObservableObject
{
    private const int LinesShown = 300;
    private const int FinishedShown = 30;

    private Func<string, string> _name = id => id;

    [ObservableProperty]
    public partial JobRowViewModel? Running { get; private set; }

    public ObservableCollection<string> Lines { get; } = [];

    public ObservableCollection<JobRowViewModel> Waiting { get; } = [];

    public ObservableCollection<JobRowViewModel> Finished { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PauseText))]
    public partial bool IsPaused { get; private set; }

    [ObservableProperty]
    public partial string? Reason { get; private set; }

    public string PauseText => IsPaused ? "Resume" : "Pause";

    public async Task ShowAsync(JobsView jobs, Func<string, string> moduleName)
    {
        _name = moduleName;
        string? before = Running?.View.Job.Id;
        Running = jobs.Running is { } running ? Row(running) : null;
        if (Running is { } now && now.View.Job.Id != before)
        {
            Lines.Clear();
            // What it said before this was opened.
            if (host.Link.Client is { } client)
            {
                try
                {
                    JobDetailView detail = await client.JobAsync(now.View.Job.Id, CancellationToken.None);
                    foreach (string line in detail.Lines.TakeLast(LinesShown))
                        Lines.Add(line);
                }
                catch (Exception exception) when (exception is HttpRequestException or IOException or OperationCanceledException)
                {
                    // Lost meanwhile; it is all asked for again on reconnecting.
                }
            }
        }
        Replace(Waiting, jobs.Queued.Select(Row));
        Replace(Finished, jobs.Finished.Take(FinishedShown).Select(Row));
    }

    public void ShowQueue(QueueView queue) => (IsPaused, Reason) = (queue.Paused, queue.Reason);

    public void AddLine(string job, string line)
    {
        if (Running?.View.Job.Id != job)
            return;
        Lines.Add(line);
        while (Lines.Count > LinesShown)
            Lines.RemoveAt(0);
    }

    [RelayCommand]
    private Task Pause()
    {
        host.Log.UserAction(IsPaused ? "resume the queue" : "pause the queue");
        return AskAsync(client => client.PauseAsync(!IsPaused, CancellationToken.None));
    }

    public Task CancelAsync(JobRowViewModel row)
    {
        host.Log.UserAction("cancel a job");
        return AskAsync(client => client.CancelAsync(row.View.Job.Id, CancellationToken.None));
    }

    public Task MoveAsync(JobRowViewModel row, int by)
    {
        int at = Waiting.IndexOf(row);
        if (at < 0 || at + by < 0 || at + by >= Waiting.Count)
            return Task.CompletedTask;
        host.Log.UserAction("move a job");
        return AskAsync(client => client.MoveAsync(row.View.Job.Id, at + by, CancellationToken.None));
    }

    private JobRowViewModel Row(JobView view) => new(view, JobText.Title(view.Job, _name(view.Job.Module)), this);

    private async Task AskAsync(Func<AgentClient, Task> ask)
    {
        if (host.Link.Client is not { } client)
            return;
        try
        {
            await ask(client);
        }
        catch (AgentException exception)
        {
            host.Report(exception.Message);
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or OperationCanceledException)
        {
            // The link says the connection went; the queue shows how things are once it is back.
        }
    }

    private static void Replace(ObservableCollection<JobRowViewModel> rows, IEnumerable<JobRowViewModel> now)
    {
        rows.Clear();
        foreach (JobRowViewModel row in now)
            rows.Add(row);
    }
}
