using Modelr.Core.Api;
using Modelr.Core.Health;
using Modelr.Core.Jobs;

namespace Modelr.Client;

/// <summary>Follows jobs until they end, and gets what they made onto this PC. A lost connection is opened again.</summary>
/// <param name="show">Told how things are, each time that changes: to draw over what was there before.</param>
/// <param name="say">Told what is worth keeping, such as where a result was saved.</param>
public sealed class JobFollower(AgentConnection connection, ResultKeeper keeper, Action<IReadOnlyList<ReportLine>> show, Action<ReportLine> say)
{
    private const int MostTries = 3;

    private static readonly TimeSpan Between = TimeSpan.FromSeconds(1);

    private string? _held;

    /// <returns>Whether every one worked, and what it made is here.</returns>
    public async Task<bool> RunAsync(IReadOnlyList<string> jobs, CancellationToken cancellationToken)
    {
        List<string> left = [.. jobs];
        bool worked = true;
        while (true)
        {
            try
            {
                JobsView all = await connection.Client.JobsAsync(cancellationToken).ConfigureAwait(false);
                HashSet<string> going = [.. all.Going.Select(j => j.Job.Id)];
                foreach (string id in left.Where(id => !going.Contains(id)).ToList())
                {
                    if (all.Finished.FirstOrDefault(j => j.Job.Id == id) is not { } ended)
                    {
                        // The list holds only the newest. Or it was cleared from the history, or ended since the list was made.
                        try
                        {
                            JobDetailView job = await connection.Client.JobAsync(id, cancellationToken).ConfigureAwait(false);
                            ended = new(job.Job, job.Percent, job.Results);
                        }
                        catch (AgentException)
                        {
                            say(new("Gone", "A job was cleared from the Mac's history before its end was seen.", GaugeTone.Warm));
                            left.Remove(id);
                            worked = false;
                            continue;
                        }
                        if (ended.Job.State is JobState.Queued or JobState.Running)
                            continue;
                    }
                    worked &= await EndAsync(ended, cancellationToken).ConfigureAwait(false);
                    left.Remove(id);
                }
                if (left.Count == 0)
                    return worked;
                show(await NowAsync(all, left, cancellationToken).ConfigureAwait(false));
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested && AgentControl.IsLost(exception))
            {
                show([]);
                say(new("Waiting", "The connection was lost. It goes on on the Mac; connecting again...", GaugeTone.Warm));
                await connection.ReopenAsync(cancellationToken).ConfigureAwait(false);
            }
            await Task.Delay(Between, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<IReadOnlyList<ReportLine>> NowAsync(JobsView all, List<string> left, CancellationToken cancellationToken)
    {
        List<ReportLine> lines = [];
        // What runs beside one of these isn't ahead of it.
        bool making = all.AllRunning.Any(j => left.Contains(j.Job.Id));
        foreach (JobView running in all.AllRunning)
        {
            bool ours = left.Contains(running.Job.Id);
            if (!ours && making)
                continue;
            lines.Add(new(ours ? "Making" : "Ahead", (ours ? "" : "another job, ") + JobText.Title(running.Job, running.Job.Module), Percent: running.Percent));
        }
        int waiting = all.Queued.Count(j => left.Contains(j.Job.Id));
        if (waiting > 0)
            lines.Add(new("Waiting", waiting == 1 ? "1 job" : $"{waiting} jobs"));
        if (all.Running is null)
        {
            // Nothing runs though something waits: it may be paused, or too hot, for as long as it takes.
            QueueView queue = (await connection.Client.StatusAsync(cancellationToken).ConfigureAwait(false)).Queue;
            string? held = queue.Reason ?? (queue.Paused ? "The queue is paused." : null);
            if (held is not null && held != _held)
                say(new("Held", held, GaugeTone.Warm));
            _held = held;
        }
        return lines;
    }

    private async Task<bool> EndAsync(JobView job, CancellationToken cancellationToken)
    {
        if (job.Job.State != JobState.Succeeded)
        {
            say(new(job.Job.State == JobState.Canceled ? "Canceled" : "Failed",
                JobText.Title(job.Job, job.Job.Module) + ". " + JobText.State(job), GaugeTone.Bad));
            return false;
        }
        bool worked = true;
        IReadOnlyList<FileView> made = ResultKeeper.From(new JobsView(null, [], [job]));
        if (made.Count == 0)
            say(new("Done", JobText.Title(job.Job, job.Job.Module)));
        foreach (FileView file in made)
            worked &= await SaveAsync(file, cancellationToken).ConfigureAwait(false);
        return worked;
    }

    private async Task<bool> SaveAsync(FileView file, CancellationToken cancellationToken)
    {
        for (int tries = 1; ; tries++)
        {
            try
            {
                (ReportLine line, bool worked) = await keeper.SaveAndSayAsync(connection.Client, file, cancellationToken).ConfigureAwait(false);
                say(line);
                return worked;
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested && tries < MostTries && exception is HttpRequestException or HttpIOException)
            {
                await connection.ReopenAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested
                && (AgentControl.IsLost(exception) || exception is AgentException or UnauthorizedAccessException))
            {
                say(new("Not saved", $"{file.Name}: {exception.Message} Try again with: modelr save", GaugeTone.Bad));
                return false;
            }
        }
    }
}
