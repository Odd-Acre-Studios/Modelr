using System.Globalization;
using Modelr.Core.Api;
using Modelr.Core.Diagnostics;
using Modelr.Core.Settings;

namespace Modelr.Client;

/// <summary>How asking the agent for something went.</summary>
/// <param name="Problem">What to tell the person, or null if it worked or the connection was lost.</param>
/// <param name="Lost">There is no connection, or it went meanwhile.</param>
public sealed record Answer<T>(T? Value, string? Problem = null, bool Lost = false)
{
    public bool Worked => Problem is null && !Lost;
}

/// <summary>Looking after the agent: its queue, its files, its settings and its version.</summary>
/// <param name="client">The way to ask it, or null while there is no connection.</param>
public sealed class AgentControl(Func<AgentClient?> client, DiagLog log)
{
    private const string HuggingFace = "huggingface";

    /// <summary>Whether this says the connection went, rather than that the agent refused.</summary>
    public static bool IsLost(Exception exception) => exception is not AgentException
        && exception is HttpRequestException or OperationCanceledException or ObjectDisposedException or IOException;

    /// <summary>Asks the agent for anything. Whatever goes wrong comes back in the answer.</summary>
    public async Task<Answer<T>> AskAsync<T>(Func<AgentClient, Task<T>> ask)
    {
        if (client() is not { } agent)
            return new(default, Lost: true);
        try
        {
            return new(await ask(agent));
        }
        catch (AgentException exception)
        {
            return new(default, exception.Message);
        }
        catch (Exception exception) when (IsLost(exception))
        {
            return new(default, Lost: true);
        }
    }

    public Task<Answer<bool>> AskAsync(Func<AgentClient, Task> ask) => AskAsync(async agent =>
    {
        await ask(agent);
        return true;
    });

    public Task<Answer<bool>> PauseAsync(bool paused)
    {
        log.UserAction(paused ? "pause the queue" : "resume the queue");
        return AskAsync(agent => agent.PauseAsync(paused, CancellationToken.None));
    }

    public Task<Answer<bool>> CancelAsync(string job)
    {
        log.UserAction("cancel a job");
        return AskAsync(agent => agent.CancelAsync(job, CancellationToken.None));
    }

    /// <summary>Cancels the job running or waiting whose id ends in this, as the queue report shows it.</summary>
    public async Task<Answer<bool>> CancelByShortIdAsync(string typed)
    {
        Answer<JobsView> jobs = await AskAsync(agent => agent.JobsAsync(CancellationToken.None));
        if (!jobs.Worked)
            return new(false, jobs.Problem, jobs.Lost);
        List<string> found = [.. jobs.Value!.Queued.Append(jobs.Value.Running).OfType<JobView>().Select(j => j.Job.Id)
            .Where(id => typed.Length > 0 && id.EndsWith(typed, StringComparison.OrdinalIgnoreCase))];
        return found switch
        {
            [var job] => await CancelAsync(job),
            [] => new(false, $"No job that is running or waiting ends in '{typed}'."),
            _ => new(false, $"{found.Count} jobs end in '{typed}'. Type more of it."),
        };
    }

    /// <summary>The end of a job's output, by the end of its id: how to see why one failed without the app.</summary>
    public async Task<Answer<IReadOnlyList<string>>> OutputAsync(string typed)
    {
        Answer<JobsView> jobs = await AskAsync(agent => agent.JobsAsync(CancellationToken.None));
        if (!jobs.Worked)
            return new(null, jobs.Problem, jobs.Lost);
        List<string> found = [.. jobs.Value!.Queued.Append(jobs.Value.Running).OfType<JobView>().Concat(jobs.Value.Finished).Select(j => j.Job.Id)
            .Where(id => typed.Length > 0 && id.EndsWith(typed, StringComparison.OrdinalIgnoreCase)).Distinct()];
        if (found is not [var job])
            return new(null, found.Count == 0 ? $"No job ends in '{typed}'." : $"{found.Count} jobs end in '{typed}'. Type more of it.");
        Answer<JobDetailView> detail = await AskAsync(agent => agent.JobAsync(job, CancellationToken.None));
        return new(detail.Value?.Lines, detail.Problem, detail.Lost);
    }

    /// <summary>Moves a waiting job up (-1) or down (+1). At the end already, it stays.</summary>
    public async Task<Answer<bool>> MoveAsync(IReadOnlyList<string> waiting, string job, int by)
    {
        int at = waiting.ToList().IndexOf(job);
        if (at < 0 || at + by < 0 || at + by >= waiting.Count)
            return new(false);
        log.UserAction("move a job");
        return await AskAsync(agent => agent.MoveAsync(job, at + by, CancellationToken.None));
    }

    /// <summary>Takes a finished job off the history on the Mac. What it made stays.</summary>
    public Task<Answer<bool>> RemoveJobAsync(string job)
    {
        log.UserAction("remove a finished job from the history");
        return AskAsync(agent => agent.RemoveJobAsync(job, CancellationToken.None));
    }

    public Task<Answer<bool>> ClearFinishedAsync()
    {
        log.UserAction("clear the finished jobs");
        return AskAsync(agent => agent.ClearFinishedAsync(CancellationToken.None));
    }

    /// <summary>Deletes files on the Mac: all it can. Returns the ids deleted, and how it went, in words.</summary>
    public async Task<(IReadOnlyList<string> Deleted, string Message)> DeleteFilesAsync(IReadOnlyList<FileView> files)
    {
        log.UserAction($"delete {files.Count} file(s) on the Mac");
        List<string> deleted = [], kept = [];
        foreach (FileView file in files)
        {
            Answer<bool> answer = await AskAsync(agent => agent.DeleteFileAsync(file.Id, CancellationToken.None));
            if (answer.Worked)
                deleted.Add(file.Id);
            else
                kept.Add(answer.Problem ?? "The connection was lost."); // the problem: such as a file a waiting job needs
            if (answer.Lost)
                break;
        }
        return (deleted, kept.Count == 0 ? $"Deleted {deleted.Count}." : $"Deleted {deleted.Count}. Not deleted: " + string.Join(" ", kept.Distinct()));
    }

    /// <summary>Megabits a second for every download on the Mac together, or 0 for no limit. Its other settings stay as they are.</summary>
    public async Task<Answer<int>> LimitDownloadsAsync(string typed)
    {
        if (!int.TryParse(typed.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int mbps))
            return new(0, "The download limit should be a whole number of megabits a second, or 0 for no limit.");
        log.UserAction("change the download limit");
        return await AskAsync(async agent =>
        {
            AgentSettings now = await agent.SettingsAsync(CancellationToken.None);
            return (await agent.SaveSettingsAsync(now with { DownloadLimitMbps = mbps }, CancellationToken.None)).DownloadLimitMbps;
        });
    }

    /// <summary>Whether the Mac has a Hugging Face token. The token itself never comes back.</summary>
    public Task<Answer<bool>> HasTokenAsync() =>
        AskAsync(async agent => (await agent.SecretsAsync(CancellationToken.None)).Contains(HuggingFace));

    /// <summary>Sends a Hugging Face token to the Mac, which keeps it. Returns whether it now has one.</summary>
    public async Task<Answer<bool>> SaveTokenAsync(string token)
    {
        log.UserAction("save the Hugging Face token");
        Answer<string?> saved = await AskAsync(agent => agent.SaveSecretAsync(HuggingFace, token.Trim(), CancellationToken.None));
        return saved is { Worked: true, Value: null } ? await HasTokenAsync() : new(false, saved.Problem ?? saved.Value, saved.Lost);
    }

    public async Task<Answer<bool>> RemoveTokenAsync()
    {
        log.UserAction("remove the Hugging Face token");
        Answer<bool> removed = await AskAsync(agent => agent.RemoveSecretAsync(HuggingFace, CancellationToken.None));
        return removed.Worked ? await HasTokenAsync() : removed;
    }

    public static string TokenText(bool saved) => saved
        ? "A token is saved on the Mac, readable only there. It is used only to download models."
        : "Some models need a free Hugging Face account. Make a read token at huggingface.co, under Settings > Access Tokens.";

    public Task<Answer<UpdateView>> CheckForUpdateAsync()
    {
        log.UserAction("check for an agent update");
        return AskAsync(agent => agent.CheckForUpdateAsync(CancellationToken.None));
    }

    public Task<Answer<UpdateView>> InstallUpdateAsync()
    {
        log.UserAction("update the agent");
        return AskAsync(agent => agent.InstallUpdateAsync(CancellationToken.None));
    }
}
