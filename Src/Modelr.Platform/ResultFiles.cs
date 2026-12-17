using System.Text.Json;
using Modelr.Core.Api;
using Modelr.Files;

namespace Modelr.Platform;

/// <summary>
/// The results saved on this PC, by the id the Mac gave them. A result is downloaded once, never over another file, and
/// is found again by its id even if a file of the same name was already there.
/// </summary>
public sealed class ResultFiles(string indexFile)
{
    private readonly Lock _gate = new();
    private Dictionary<string, string>? _saved;

    /// <summary>Where a result is on this PC, if it has been saved and is still there.</summary>
    public string? PathOf(string id)
    {
        lock (_gate)
            return Saved().GetValueOrDefault(id) is { } path && File.Exists(path) ? path : null;
    }

    /// <summary>Saves a result into the folder if it isn't there yet. Returns where it is.</summary>
    public async Task<string> SaveAsync(AgentClient client, FileView file, string folder, CancellationToken cancellationToken)
    {
        if (PathOf(file.Id) is { } already)
            return already;
        Directory.CreateDirectory(folder);
        string to = FreeName(folder, file.Name);
        await client.DownloadAsync(file.Id, to, cancellationToken).ConfigureAwait(false);
        lock (_gate)
        {
            Saved()[file.Id] = to;
            WholeFile.Write(indexFile, JsonSerializer.Serialize(Saved()));
        }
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

    private Dictionary<string, string> Saved()
    {
        if (_saved is not null)
            return _saved;
        try
        {
            _saved = File.Exists(indexFile) ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(indexFile)) ?? [] : [];
        }
        catch (JsonException)
        {
            _saved = []; // they are downloaded again, under new names: nothing is lost
        }
        return _saved;
    }
}
