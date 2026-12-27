using Modelr.Core.Api;
using Modelr.Core.Diagnostics;
using Modelr.Core.Jobs;

namespace Modelr.Client;

/// <param name="OnMac">Whether the Mac still has it. If not, it is only here.</param>
public sealed record KeptResult(FileView File, bool OnMac);

/// <param name="Path">Where it is on this PC, or null if it is no longer wanted here.</param>
/// <param name="Note">What to tell the person, such as that it had to go somewhere else.</param>
public sealed record SavedHere(string? Path, string? Note);

/// <summary>What has been made, and getting it onto this PC: which results there are, and where each belongs.</summary>
public sealed class ResultKeeper(Preferences preferences, ResultFiles files, DiagLog log)
{
    /// <summary>The usual folder on this PC. Empty until chosen.</summary>
    public string Folder => preferences.Current.ResultsFolder;

    /// <summary>The Mac's files that are results: not those sent to it.</summary>
    public static IReadOnlyList<FileView> From(IEnumerable<FileView> onMac) => [.. onMac.Where(f => !f.FromPc && f.Module is not null)];

    /// <summary>For an agent from before it listed its files: the results of the jobs it still has.</summary>
    public static IReadOnlyList<FileView> From(JobsView jobs) =>
        From(jobs.Finished.Where(j => j.Job.State == JobState.Succeeded).SelectMany(job => job.Results.Select(file => file with
        {
            Module = file.Module ?? job.Job.Module,
            About = file.About ?? job.Job.Values.GetValueOrDefault("prompt"),
        })));

    /// <summary>
    /// What is on the Mac, and what was saved here even if it has since gone from the Mac, newest first. What was removed from the
    /// list here, or deleted from its folder, stays gone.
    /// </summary>
    public IReadOnlyList<KeptResult> List(IReadOnlyList<FileView> onMac)
    {
        HashSet<string> there = [.. onMac.Select(f => f.Id)];
        return [.. onMac.Concat(files.Saved().Where(f => !there.Contains(f.Id)))
            .Where(f => !files.IsRemoved(f.Id))
            .OrderByDescending(f => f.CreatedUtc)
            .Select(f => new KeptResult(f, there.Contains(f.Id)))];
    }

    /// <summary>Where a result goes: the folder chosen when it was queued, or else the one its module last used, or else the usual.</summary>
    public string FolderFor(FileView file)
    {
        string chosen = files.FolderOf(file.JobId) ?? preferences.Current.SaveTo.GetValueOrDefault(file.Module ?? "", "");
        return chosen.Length > 0 ? chosen : Folder;
    }

    /// <summary>Saves a result where it belongs, if it isn't here yet.</summary>
    public async Task<SavedHere> SaveAsync(AgentClient client, FileView file, CancellationToken cancellationToken)
    {
        string folder = FolderFor(file), usual = Folder;
        try
        {
            return new(await Task.Run(() => files.SaveAsync(client, file, folder, cancellationToken), cancellationToken), null);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException && usual.Length > 0 && folder != usual)
        {
            // Its drive may be gone, say. Better in the usual place than nowhere, or holding up the rest.
            string? path = await Task.Run(() => files.SaveAsync(client, file, usual, cancellationToken), cancellationToken);
            return new(path, $"{file.Name} couldn't be saved in {folder}, so it is in the results folder: {exception.Message}");
        }
    }

    /// <summary>Takes results off the list. Their files stay, here and on the Mac.</summary>
    public void Remove(IReadOnlyCollection<string> ids)
    {
        log.UserAction($"remove {ids.Count} result(s) from the list");
        files.Remove(ids);
    }

    /// <summary>Deletes results on the Mac, until one can't be. Those saved here stay. Returns the ids deleted, and any problem.</summary>
    public async Task<(IReadOnlyList<string> Deleted, string? Problem)> DeleteOnMacAsync(
        AgentClient client, IReadOnlyList<FileView> results, CancellationToken cancellationToken)
    {
        log.UserAction($"delete {results.Count} result(s) on the Mac");
        List<string> deleted = [];
        foreach (FileView result in results)
        {
            try
            {
                await client.DeleteFileAsync(result.Id, cancellationToken);
                deleted.Add(result.Id);
            }
            catch (Exception exception) when (exception is HttpRequestException or IOException or OperationCanceledException)
            {
                return (deleted, $"{result.Name} couldn't be deleted on the Mac: {exception.Message}");
            }
        }
        return (deleted, null);
    }
}
