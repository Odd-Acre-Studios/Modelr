using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Modelr.App.Services;
using Modelr.Client;
using Modelr.Core.Api;
using Modelr.Core.Jobs;
using Modelr.Platform;

namespace Modelr.App.ViewModels;

/// <summary>One job in a list.</summary>
public sealed partial class JobRowViewModel(JobView view, string title, QueueViewModel queue) : ObservableObject
{
    /// <summary>Changed in place as the job gets on: a new row each time would take the button away from under a click.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(State), nameof(Use), nameof(IsTrouble), nameof(Percent), nameof(HasPercent))]
    public partial JobView View { get; internal set; } = view;

    public string Title { get; } = title;

    public string State => JobText.State(View);

    /// <summary>What it used, and what sharing the Mac cost it.</summary>
    public string? Use => JobText.Use(View.Job);

    public bool IsTrouble => JobText.IsTrouble(View.Job);

    public double Percent => View.Percent ?? 0;

    /// <summary>Whether its module says how far it has got. If not, its bar moves without saying, so it never looks stuck.</summary>
    public bool HasPercent => View.Percent is not null;

    [RelayCommand]
    private Task Cancel() => queue.CancelAsync(this);

    [RelayCommand]
    private Task Remove() => queue.RemoveAsync(this);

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

    /// <summary>What runs at the same time as <see cref="Running"/>.</summary>
    public ObservableCollection<JobRowViewModel> Beside { get; } = [];

    private readonly List<string> _lines = [];

    /// <summary>The newest lines of the running job's output.</summary>
    public IReadOnlyList<string> Lines => _lines;

    /// <summary>
    /// The same, as one text: drawn once for each batch of lines, however many there are. One control a line made a tool
    /// that prints a lot freeze the window.
    /// </summary>
    [ObservableProperty]
    public partial string Output { get; private set; } = "";

    private void ShowLines(IEnumerable<string> lines, bool fresh)
    {
        if (fresh)
            _lines.Clear();
        _lines.AddRange(lines);
        if (_lines.Count > LinesShown)
            _lines.RemoveRange(0, _lines.Count - LinesShown);
        Output = string.Join("\n", _lines);
    }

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
        Replace(Beside, jobs.AlsoRunning.Select(Row));
        // The lists first, all at once. Fetching the output below waits, and a newer update may be shown meanwhile: this
        // one must not come back afterwards and put older lists over it.
        Replace(Waiting, jobs.Queued.Select(Row));
        Replace(Finished, jobs.Finished.Take(FinishedShown).Select(Row));
        if (Running is { } now && now.View.Job.Id != before)
        {
            ShowLines([], fresh: true);
            // What it said before this was opened. Lines that come meanwhile wait, then follow on after it.
            if (host.Link.Client is { } client)
            {
                _arriving = [];
                try
                {
                    JobDetailView detail = await client.JobAsync(now.View.Job.Id, CancellationToken.None);
                    List<string> arrived = _arriving ?? [];
                    int after = detail.Lines.Count > 0 ? arrived.LastIndexOf(detail.Lines[^1]) + 1 : 0;
                    if (Running?.View.Job.Id == now.View.Job.Id) // still the one running
                        ShowLines(detail.Lines.Concat(arrived.Skip(after)), fresh: true);
                }
                catch (Exception exception) when (exception is HttpRequestException or IOException or OperationCanceledException)
                {
                    // Lost meanwhile; it is all asked for again on reconnecting.
                }
                finally
                {
                    _arriving = null;
                }
            }
        }
    }

    public void ShowQueue(QueueView queue) => (IsPaused, Reason) = (queue.Paused, queue.Reason);

    private List<string>? _arriving;

    public void AddLines(string job, IReadOnlyList<string> lines)
    {
        if (Running?.View.Job.Id != job)
            return;
        if (_arriving is not null)
        {
            _arriving.AddRange(lines);
            return;
        }
        ShowLines(lines, fresh: false);
    }

    /// <summary>
    /// Shows a change to a running job in place, if that is all it is, such as how far it has got. False for anything else:
    /// a job starting, finishing or being queued changes the lists.
    /// </summary>
    public bool UpdateRunning(JobView changed)
    {
        if (changed.Job.State != JobState.Running)
            return false;
        if (Running?.View.Job.Id == changed.Job.Id)
            Running = Row(changed);
        else if (Beside.FirstOrDefault(b => b.View.Job.Id == changed.Job.Id) is { } beside)
            beside.View = changed;
        else
            return false;
        return true;
    }

    [RelayCommand]
    private Task Pause() => ReportAsync(host.Agent.PauseAsync(!IsPaused));

    public Task RemoveAsync(JobRowViewModel row) => ReportAsync(host.Agent.RemoveJobAsync(row.View.Job.Id));

    [RelayCommand]
    private Task ClearFinished() => ReportAsync(host.Agent.ClearFinishedAsync());

    public Task CancelAsync(JobRowViewModel row) => ReportAsync(host.Agent.CancelAsync(row.View.Job.Id));

    public Task MoveAsync(JobRowViewModel row, int by) =>
        ReportAsync(host.Agent.MoveAsync([.. Waiting.Select(w => w.View.Job.Id)], row.View.Job.Id, by));

    private JobRowViewModel Row(JobView view) => new(view, JobText.Title(view.Job, _name(view.Job.Module)), this);

    /// <summary>Only a refusal needs saying: the link says if the connection went, and the queue shows how things are once it is back.</summary>
    private async Task ReportAsync(Task<Answer<bool>> asked)
    {
        if ((await asked).Problem is { } problem)
            host.Report(problem);
    }

    private static void Replace(ObservableCollection<JobRowViewModel> rows, IEnumerable<JobRowViewModel> now)
    {
        List<JobRowViewModel> list = [.. now];
        // The same jobs, the same way: leave the rows be, rather than drawing them all again.
        if (list.Select(r => r.View).SequenceEqual(rows.Select(r => r.View), JobViews.Same))
            return;
        if (list.Select(r => r.View.Job.Id).SequenceEqual(rows.Select(r => r.View.Job.Id)))
        {
            foreach ((JobRowViewModel row, JobRowViewModel latest) in rows.Zip(list))
                row.View = latest.View;
            return;
        }
        rows.Clear();
        foreach (JobRowViewModel row in list)
            rows.Add(row);
    }

    /// <summary>Two views of a job that show the same.</summary>
    private sealed class JobViews : IEqualityComparer<JobView>
    {
        public static readonly JobViews Same = new();

        public bool Equals(JobView? x, JobView? y) => x is not null && y is not null && x.Job.Id == y.Job.Id && x.Job.State == y.Job.State
            && x.Percent == y.Percent && x.Job.Message == y.Job.Message && x.Results.Count == y.Results.Count;

        public int GetHashCode(JobView obj) => obj.Job.Id.GetHashCode(StringComparison.Ordinal);
    }
}
