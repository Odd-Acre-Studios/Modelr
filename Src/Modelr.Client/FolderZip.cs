using System.IO.Compression;

namespace Modelr.Client;

/// <summary>
/// Files and folders on this PC, to send to the Mac as one zip. Each keeps its place inside the folder they were given from, so
/// a script that finds another file by "../models" still does.
/// </summary>
internal sealed class FolderZip
{
    /// <summary>The most the agent takes.</summary>
    private const long Largest = 2L * 1024 * 1024 * 1024;

    /// <summary>What programs leave behind, and no job needs.</summary>
    private static readonly HashSet<string> Skipped = new(StringComparer.OrdinalIgnoreCase) { ".git", ".vs", ".idea", ".venv", "__pycache__", "node_modules" };

    private readonly string[] _paths;
    private readonly string _root;

    public FolderZip(IReadOnlyList<string> paths, string from)
    {
        _paths = [.. paths.Select(p => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p)))];
        _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(from));
        // Given from somewhere else: the nearest folder that holds them all.
        if (!_paths.All(p => Inside(_root, p)))
        {
            _root = Path.GetDirectoryName(_paths[0]) ?? _paths[0];
            while (!_paths.All(p => Inside(_root, p)) && Path.GetDirectoryName(_root) is { } above)
                _root = above;
        }
        Name = Path.GetFileNameWithoutExtension(_paths[0]) + ".zip";
    }

    /// <summary>Named after the first of them.</summary>
    public string Name { get; }

    /// <summary>Writes the zip into a folder, and gives its path.</summary>
    /// <exception cref="IOException">Something can't be read, or it is more than the agent takes.</exception>
    public string Write(string folder, CancellationToken cancellationToken)
    {
        string path = Path.Combine(folder, Name);
        using FileStream file = File.Create(path);
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
        {
            HashSet<string> added = new(StringComparer.OrdinalIgnoreCase);
            foreach (string one in _paths)
                Add(zip, file, one, added, cancellationToken);
        }
        return path;
    }

    private void Add(ZipArchive zip, FileStream file, string path, HashSet<string> added, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string name = Path.GetRelativePath(_root, path).Replace('\\', '/');
        if (!Directory.Exists(path))
        {
            if (added.Add(name))
                zip.CreateEntryFromFile(path, name, CompressionLevel.Fastest);
            if (file.Length > Largest)
                throw new IOException("that is over 2 GB zipped, the most the Mac takes. Give only the files and folders it needs.");
            return;
        }
        // Kept even when empty: a script may write into it without making it first.
        if (name != "." && added.Add(name + "/"))
            zip.CreateEntry(name + "/");
        foreach (FileSystemInfo inside in new DirectoryInfo(path).EnumerateFileSystemInfos().OrderBy(i => i.Name, StringComparer.Ordinal))
        {
            // Not links: they can lead in circles, or out of the folder.
            if (!Skipped.Contains(inside.Name) && (inside.Attributes & FileAttributes.ReparsePoint) == 0)
                Add(zip, file, inside.FullName, added, cancellationToken);
        }
    }

    private static bool Inside(string folder, string path) =>
        path.Equals(folder, StringComparison.OrdinalIgnoreCase) || path.StartsWith(Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
}
