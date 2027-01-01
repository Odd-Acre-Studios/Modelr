using System.Text.Json;
using Modelr.Core.Api;
using Modelr.Files;

namespace Modelr.Client.Prints;

/// <summary>
/// What to print and what was printed, kept on this PC with a copy of each file. It is all typed by hand and exists nowhere
/// else, so a list that can't be read is never written over. Those waiting are in the order they are to be printed.
/// </summary>
public sealed class PrintList(string folder, TimeProvider time)
{
    private static readonly JsonSerializerOptions Json = new(ApiJson.Options) { WriteIndented = true };

    private readonly Lock _gate = new();
    private readonly string _index = Path.Combine(folder, "prints.json");
    private IReadOnlyList<PrintItem> _known = [];

    /// <summary>Everything, and why the list couldn't be read if it couldn't: then it is as last known.</summary>
    public (IReadOnlyList<PrintItem> Items, string? Problem) Read()
    {
        lock (_gate)
        {
            try
            {
                return (_known = Load(), null);
            }
            catch (Exception exception) when (IsExpected(exception))
            {
                return (_known, Explain(exception));
            }
        }
    }

    public string PathOf(PrintItem item) => Path.Combine(FolderOf(item.Id), Path.GetFileName(item.File));

    /// <summary>Copies files in, to wait last. Those that can't be are said, and the others still added.</summary>
    public async Task<(IReadOnlyList<PrintItem> Added, string? Problem)> AddAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        List<PrintItem> added = [];
        List<string> problems = [];
        foreach (string path in paths)
        {
            string name = Path.GetFileName(path);
            if (!ModelFile.Takes(path))
            {
                problems.Add($"{name} isn't a {string.Join(", ", ModelFile.Types)} file.");
                continue;
            }
            DateTimeOffset now = time.GetUtcNow();
            string id = $"{now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}";
            try
            {
                Directory.CreateDirectory(FolderOf(id));
                string copy = Path.Combine(FolderOf(id), name);
                await using (var from = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 20, useAsync: true))
                await using (var to = new FileStream(copy, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20, useAsync: true))
                    await from.CopyToAsync(to, cancellationToken).ConfigureAwait(false);
                var item = new PrintItem
                {
                    Id = id, Name = Path.GetFileNameWithoutExtension(name), File = name, AddedUtc = now, Design = ModelFile.Design(copy),
                };
                Change(items => [.. items, item]);
                added.Add(item);
            }
            catch (Exception exception) when (IsExpected(exception) || exception is OperationCanceledException)
            {
                DeleteFolder(id);
                if (exception is OperationCanceledException)
                    throw;
                problems.Add($"{name} couldn't be added: {Explain(exception)}");
            }
        }
        return (added, problems.Count == 0 ? null : string.Join("\n", problems));
    }

    /// <summary>Changes what is written about it. Returns why it couldn't be saved, or null.</summary>
    public string? Edit(string id, Func<PrintItem, PrintItem> change) => Try(items => [.. items.Select(i => i.Id == id ? change(i) : i)]);

    public string? Start(string id) => Edit(id, i => i with { State = PrintState.Printing, StartedUtc = time.GetUtcNow() });

    /// <summary>It was printed. It needn't have been said to be printing first: then only when it was done is known.</summary>
    public string? Finish(string id, bool worked) => Edit(id, i => i with
    {
        State = PrintState.Done,
        StartedUtc = null,
        Runs = [.. i.Runs, new PrintRun(i.StartedUtc, time.GetUtcNow(), worked)],
    });

    /// <summary>Back to those waiting, last. How it went before is kept.</summary>
    public string? Again(string id) => Move(id, i => i with { State = PrintState.Waiting, StartedUtc = null }, first: false);

    /// <summary>To be printed before all others.</summary>
    public string? First(string id) => Move(id, i => i, first: true);

    /// <summary>Forgets it and deletes Modelr's copy. The file it was copied from is left alone.</summary>
    public string? Remove(string id)
    {
        if (Try(items => [.. items.Where(i => i.Id != id)]) is { } problem)
            return problem;
        return DeleteFolder(id) ? null : "It is off the list, but its copy couldn't be deleted. Is it open in Bambu Studio? It is in " + FolderOf(id);
    }

    private string? Move(string id, Func<PrintItem, PrintItem> change, bool first) => Try(items =>
    {
        if (items.FirstOrDefault(i => i.Id == id) is not { } item)
            return items;
        IEnumerable<PrintItem> others = items.Where(i => i.Id != id);
        return first ? [change(item), .. others] : [.. others, change(item)];
    });

    private string? Try(Func<IReadOnlyList<PrintItem>, IReadOnlyList<PrintItem>> change)
    {
        try
        {
            Change(change);
            return null;
        }
        catch (Exception exception) when (IsExpected(exception))
        {
            return "That couldn't be saved: " + Explain(exception);
        }
    }

    /// <summary>Starts from what is in the file now, with no other program changing it meanwhile.</summary>
    private void Change(Func<IReadOnlyList<PrintItem>, IReadOnlyList<PrintItem>> change)
    {
        lock (_gate)
        {
            using IDisposable held = FileLock.Take(_index + ".lock");
            IReadOnlyList<PrintItem> next = change(Load());
            WholeFile.Write(_index, JsonSerializer.Serialize(next, Json));
            _known = next;
        }
    }

    private IReadOnlyList<PrintItem> Load() =>
        File.Exists(_index) ? JsonSerializer.Deserialize<List<PrintItem>>(File.ReadAllText(_index), Json) ?? [] : [];

    private string FolderOf(string id) => Path.Combine(folder, "files", Path.GetFileName(id));

    private bool DeleteFolder(string id)
    {
        try
        {
            if (Directory.Exists(FolderOf(id)))
                Directory.Delete(FolderOf(id), recursive: true);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool IsExpected(Exception exception) => exception is IOException or UnauthorizedAccessException or JsonException;

    private string Explain(Exception exception) =>
        exception is JsonException ? $"the list of prints is damaged, and was left as it is: {_index}" : exception.Message;
}
