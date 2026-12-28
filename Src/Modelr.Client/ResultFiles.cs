using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Modelr.Core.Api;
using Modelr.Files;

namespace Modelr.Client;

/// <summary>
/// The results on this PC, by the id the Mac gave them. A result is downloaded once, never over another file, and is found
/// again by its id even if a file of the same name was already there. One removed from the list, or whose file was deleted
/// from the folder, is remembered as removed and never downloaded again. Files in the folder that Modelr didn't put there
/// are never looked at. The app and the command line can both have it open: each reads what the other wrote before changing it.
/// </summary>
public sealed class ResultFiles(string indexFile)
{
    /// <summary>Of this many jobs is remembered where their results go: far more than can be waiting.</summary>
    private const int JobsKept = 1000;

    private readonly Lock _gate = new();
    private Index? _index;
    private (DateTime Written, long Length) _read;

    /// <summary>Where a result is on this PC, if it has been saved and is still there.</summary>
    public string? PathOf(string id)
    {
        lock (_gate)
            return Load().Saved.GetValueOrDefault(id) is { Path: var path } && File.Exists(path) ? path : null;
    }

    /// <summary>The results saved here and still in the folder, as they were when saved: some may be gone from the Mac.</summary>
    public IReadOnlyList<FileView> Saved()
    {
        lock (_gate)
            return [.. Load().Saved.Where(p => File.Exists(p.Value.Path)).Select(p => p.Value.File(p.Key))];
    }

    /// <summary>
    /// Whether it is no longer wanted here: taken off the list, or its file deleted from the folder since it was saved. Once
    /// gone, always gone: one way only.
    /// </summary>
    public bool IsRemoved(string id)
    {
        lock (_gate)
        {
            Index index = Load();
            if (index.Removed.Contains(id))
                return true;
            if (index.Saved.GetValueOrDefault(id) is not { } saved || File.Exists(saved.Path))
                return false;
        }
        // Its file was deleted: so is it. Looked at again, as another program may have saved it since.
        return Change(index =>
        {
            if (index.Saved.GetValueOrDefault(id) is { } saved && !File.Exists(saved.Path))
            {
                index.Removed.Add(id);
                index.Saved.Remove(id);
            }
            return index.Removed.Contains(id);
        });
    }

    /// <summary>Takes results off the list. Their files, if saved, stay where they are.</summary>
    public void Remove(IEnumerable<string> ids)
    {
        Change(index =>
        {
            foreach (string id in ids)
            {
                index.Removed.Add(id);
                index.Saved.Remove(id);
            }
            return true;
        });
    }

    /// <summary>Whether it is still shown beside Make, among the newest.</summary>
    public bool IsRecent(FileView file)
    {
        lock (_gate)
        {
            Index index = Load();
            return !index.NotRecent.Contains(file.Id) && (index.RecentClearedUtc is not { } cleared || file.CreatedUtc > cleared);
        }
    }

    public void HideFromRecent(string id) => Change(index => index.NotRecent.Add(id));

    /// <summary>Empties the newest beside Make: only what is made from now on shows there.</summary>
    public void ClearRecent(DateTimeOffset now) => Change(index =>
    {
        index.RecentClearedUtc = now;
        index.NotRecent.Clear();
        return true;
    });

    /// <summary>Remembers which folder these jobs' results go to once they are made. Empty is the results folder.</summary>
    public void SendTo(string folder, IEnumerable<string> jobIds) => Change(index =>
    {
        foreach (string id in jobIds)
            index.Folders[id] = folder;
        // A job's id starts with when it was made, so the first in order are the oldest.
        foreach (string old in index.Folders.Keys.Order(StringComparer.Ordinal).SkipLast(JobsKept).ToList())
            index.Folders.Remove(old);
        return true;
    });

    /// <summary>
    /// Held while jobs are queued and it is recorded where their results go. A quick job can be done before that is recorded, and
    /// another program would then save its results in the wrong folder.
    /// </summary>
    public Task<IDisposable> QueuingAsync(CancellationToken cancellationToken) => FileLock.TakeAsync(indexFile + ".queuing", cancellationToken);

    /// <summary>The folder chosen when this job was queued, empty for the results folder, or null if it wasn't queued here.</summary>
    public string? FolderOf(string? jobId)
    {
        lock (_gate)
            return jobId is null ? null : Load().Folders.GetValueOrDefault(jobId);
    }

    /// <summary>
    /// Saves a result into the folder if it isn't there yet. Returns where it is, or null if it was removed. If another program
    /// is saving the same one, it waits, then finds it there.
    /// </summary>
    public async Task<string?> SaveAsync(AgentClient client, FileView file, string folder, CancellationToken cancellationToken)
    {
        if (PathOf(file.Id) is { } already)
            return already;
        string turn = indexFile + ".saving-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(file.Id)))[..16];
        using IDisposable mine = await FileLock.TakeAsync(turn, cancellationToken).ConfigureAwait(false);
        if (PathOf(file.Id) is { } meanwhile)
            return meanwhile;
        if (IsRemoved(file.Id))
            return null;
        Directory.CreateDirectory(folder);
        string to = ClaimName(folder, file.Name);
        await client.DownloadAsync(file.Id, to, cancellationToken).ConfigureAwait(false);
        Change(index => index.Saved[file.Id] = new SavedResult(to, file.Name, file.Bytes, file.CreatedUtc, file.Module, file.About));
        return to;
    }

    /// <summary>The name, or name-2 and so on if it is taken.</summary>
    public static string FreeName(string folder, string name)
    {
        // Only the name: a name from the Mac can't choose another folder.
        string safe = Path.GetFileName(name.Replace('/', Path.DirectorySeparatorChar));
        string stem = Path.GetFileNameWithoutExtension(safe), type = Path.GetExtension(safe);
        string path = Path.Combine(folder, safe);
        for (int n = 2; File.Exists(path) || File.Exists(path + ".download"); n++)
            path = Path.Combine(folder, $"{stem}-{n}{type}");
        return path;
    }

    /// <summary>What the system says when a file to be started is there already.</summary>
    private const int AlreadyThere = unchecked((int)0x80070050), AlreadyThereOnUnix = 17;

    /// <summary>
    /// A free name, taken at once by starting its file: two results of one name can be saved at the same moment, and both would
    /// find it free.
    /// </summary>
    private static string ClaimName(string folder, string name)
    {
        while (true)
        {
            string to = FreeName(folder, name);
            try
            {
                new FileStream(to + ".download", FileMode.CreateNew).Dispose();
                if (!File.Exists(to))
                    return to;
                // One that was being saved got its name between the two looks of FreeName.
                File.Delete(to + ".download");
            }
            catch (IOException exception) when (exception.HResult is AlreadyThere or AlreadyThereOnUnix)
            {
                // Taken since it was looked for: look again. It may be free by now, so whether it is still there says nothing.
            }
        }
    }

    /// <summary>Changes the record, starting from what is in the file now, with no other program changing it meanwhile.</summary>
    private T Change<T>(Func<Index, T> change)
    {
        lock (_gate)
        {
            using IDisposable held = FileLock.Take(indexFile + ".lock");
            _index = null;
            Index index = Load();
            T answer = change(index);
            Write(index);
            return answer;
        }
    }

    /// <summary>When the file was written and how long it is, which changes when another program writes it.</summary>
    private (DateTime, long) Stamp() => new FileInfo(indexFile) is { Exists: true } file ? (file.LastWriteTimeUtc, file.Length) : default;

    private Index Load()
    {
        (DateTime, long) now = Stamp();
        if (_index is not null && now == _read)
            return _index;
        _read = now;
        try
        {
            string text = File.Exists(indexFile) ? File.ReadAllText(indexFile) : "{}";
            _index = JsonSerializer.Deserialize<Index>(text, ApiJson.Options) ?? new Index();
            // From before results could be removed: the index was just where each was saved.
            if (_index.Saved.Count == 0 && JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(text) is { Count: > 0 } old
                && old.Values.All(v => v.ValueKind == JsonValueKind.String))
                _index = new Index { Saved = old.ToDictionary(p => p.Key, p => SavedResult.From(p.Value.GetString()!)) };
        }
        catch (JsonException)
        {
            _index = new Index(); // they are downloaded again, under new names: nothing is lost
        }
        return _index;
    }

    private void Write(Index index)
    {
        WholeFile.Write(indexFile, JsonSerializer.Serialize(index, ApiJson.Options));
        _read = Stamp();
    }

    /// <summary>A result as it was when saved here, so it can be shown even once it is gone from the Mac.</summary>
    private sealed record SavedResult(string Path, string Name, long Bytes, DateTimeOffset CreatedUtc, string? Module, string? About)
    {
        public FileView File(string id) => new(id, Name, Bytes, CreatedUtc) { Module = Module, About = About };

        /// <summary>From an index of before, which only had where.</summary>
        public static SavedResult From(string path) =>
            new(path, System.IO.Path.GetFileName(path), 0, System.IO.File.Exists(path) ? System.IO.File.GetCreationTimeUtc(path) : DateTimeOffset.MinValue, null, null);
    }

    private sealed class Index
    {
        public Dictionary<string, SavedResult> Saved { get; set; } = [];

        public HashSet<string> Removed { get; set; } = [];

        /// <summary>Where each job's results go, by the job's id.</summary>
        public Dictionary<string, string> Folders { get; set; } = [];

        public HashSet<string> NotRecent { get; set; } = [];

        public DateTimeOffset? RecentClearedUtc { get; set; }
    }
}
