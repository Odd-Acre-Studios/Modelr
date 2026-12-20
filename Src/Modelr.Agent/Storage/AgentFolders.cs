namespace Modelr.Agent.Storage;

/// <summary>The data folder's layout, and the rules for what counts as a result.</summary>
public sealed class AgentFolders
{
    private static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public AgentFolders(string root)
    {
        Root = root;
        Output = Create("output");
        Inputs = Create("inputs");
        Tools = Create("tools");
        Work = Create("work");
    }

    public string Root { get; }

    public string Output { get; }

    /// <summary>Files sent from the PC.</summary>
    public string Inputs { get; }

    public string Tools { get; }

    public string Work { get; }

    /// <summary>A path in the output folder that isn't in use: name.png, name-2.png and so on. Nothing is overwritten.</summary>
    public string NewOutput(string name, string extension)
    {
        string safe = string.Concat(name.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '_'));
        string path = Path.Combine(Output, $"{safe}.{extension}");
        for (int n = 2; File.Exists(path) || Directory.Exists(path); n++)
            path = Path.Combine(Output, $"{safe}-{n}.{extension}");
        return path;
    }

    /// <summary>The real path of a file in the output folder, with every link followed, or null if it is elsewhere.</summary>
    public string? InsideOutput(string path)
    {
        string real = RealPath(path);
        return real.StartsWith(RealPath(Output) + Path.DirectorySeparatorChar, PathComparison) ? real : null;
    }

    /// <summary>The real path if it is inside the folder of files sent from the PC, or null.</summary>
    public string? InsideInputs(string path)
    {
        string real = RealPath(path);
        return real.StartsWith(RealPath(Inputs) + Path.DirectorySeparatorChar, PathComparison) ? real : null;
    }

    /// <summary>Follows links anywhere in a path; .NET's own method only looks at the last part.</summary>
    internal static string RealPath(string path)
    {
        string full = Path.GetFullPath(path);
        string real = Path.GetPathRoot(full)!;
        foreach (string part in full[real.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            real = Path.Combine(real, part);
            FileSystemInfo entry = Directory.Exists(real) ? new DirectoryInfo(real) : new FileInfo(real);
            // The target can itself be reached through links.
            if (entry.LinkTarget is not null && entry.ResolveLinkTarget(returnFinalTarget: true) is { } target)
                real = RealPath(target.FullName);
        }
        return real;
    }

    private string Create(string name) => Directory.CreateDirectory(Path.Combine(Root, name)).FullName;
}
