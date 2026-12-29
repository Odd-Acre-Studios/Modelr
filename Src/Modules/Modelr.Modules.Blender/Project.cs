using System.IO.Compression;
using System.Text.RegularExpressions;
using Modelr.Core.Modules;

namespace Modelr.Modules.Blender;

/// <summary>What was sent, unpacked in the work folder, and what a script then made or changed in it.</summary>
internal sealed partial class Project
{
    /// <summary>What Blender and Python leave beside the real files.</summary>
    private static readonly string[] Leftovers = [".pyc", ".blend1", ".tmp"];

    private readonly Dictionary<string, (long Length, DateTime Changed)> _before;

    private Project(string folder, string made, string script)
    {
        (Folder, Made, Script) = (folder, made, script);
        _before = Files(folder).ToDictionary(f => f.FullName, f => (f.Length, f.LastWriteTimeUtc));
    }

    public string Folder { get; }

    /// <summary>An empty folder for results, which a script is told of as {out}.</summary>
    public string Made { get; }

    /// <summary>The script to run, or the .blend to render.</summary>
    public string Script { get; }

    /// <param name="graphics">The graphics chip Cycles can use here, if not the one a script written elsewhere asks for.</param>
    public static Project Open(IModuleRun run, string? graphics)
    {
        string sent = run.Values.FilePath("files")!;
        string folder = Directory.CreateDirectory(Path.Combine(run.WorkFolder, "project")).FullName;
        string made = Directory.CreateDirectory(Path.Combine(run.WorkFolder, "out")).FullName;
        string type = Path.GetExtension(sent).ToLowerInvariant();
        string? asked = run.Values.Optional("script")?.Trim().Replace('\\', '/');
        string script;
        if (type != ".zip")
        {
            script = Path.Combine(folder, (run.Values.Optional("name") ?? "script") + type);
            File.Copy(sent, script);
        }
        else
        {
            try
            {
                ZipFile.ExtractToDirectory(sent, folder); // refuses a file that would land outside the folder
            }
            catch (InvalidDataException)
            {
                throw new ModuleFailedException("The zip file is damaged. Send it again.");
            }
            script = Find(folder, asked is { Length: > 0 } ? asked : null);
        }
        if (graphics is not null)
            UseGraphics(run, folder, graphics);
        return new(folder, made, script);
    }

    /// <summary>What the script made or changed, with the place to give each in a zip, that can be unpacked over the project.</summary>
    public IReadOnlyList<(string Path, string Place)> Changes()
    {
        List<(string, string)> all = [.. Files(Made).Select(f => (f.FullName, Place(Made, f)))];
        HashSet<string> taken = [.. all.Select(a => a.Item2)];
        foreach (FileInfo file in Files(Folder).Where(f => !_before.TryGetValue(f.FullName, out var was) || was != (f.Length, f.LastWriteTimeUtc)))
        {
            string place = Place(Folder, file);
            all.Add((file.FullName, taken.Add(place) ? place : "project/" + place));
        }
        return all;
    }

    private static string Place(string root, FileInfo file) => Path.GetRelativePath(root, file.FullName).Replace('\\', '/');

    private static IEnumerable<FileInfo> Files(string folder) =>
        new DirectoryInfo(folder).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint })
            .Where(f => f.Length > 0 && !Leftovers.Contains(f.Extension) && f.Name is not ".DS_Store").OrderBy(f => f.FullName, StringComparer.Ordinal);

    private static string Find(string folder, string? asked)
    {
        string[] scripts = [.. Files(folder).Where(f => f.Extension is ".py").Select(f => Place(folder, f))];
        if (asked is null)
        {
            return scripts is [var only] ? Path.Combine(folder, only)
                : throw new ModuleFailedException(scripts.Length == 0 ? "There is no Python script in what was sent."
                    : $"Say which script to run. There are: {string.Join(", ", scripts.Take(12))}{(scripts.Length > 12 ? ", ..." : "")}");
        }
        string path = Path.GetFullPath(Path.Combine(folder, asked));
        return path.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.Ordinal) && File.Exists(path) ? path
            : throw new ModuleFailedException($"There is no {asked} in what was sent."
                + (scripts.Length > 0 ? $" There are: {string.Join(", ", scripts.Take(12))}{(scripts.Length > 12 ? ", ..." : "")}" : ""));
    }

    /// <summary>
    /// A script written for an NVIDIA card names its way of working, and Blender on a Mac refuses the name. Changed only in the
    /// copy being run.
    /// </summary>
    private static void UseGraphics(IModuleRun run, string folder, string graphics)
    {
        foreach (FileInfo file in Files(folder).Where(f => f.Extension is ".py").ToList())
        {
            string text = File.ReadAllText(file.FullName), changed = OtherGraphics().Replace(text, $"$1{graphics}$1");
            if (changed == text)
                continue;
            File.WriteAllText(file.FullName, changed);
            run.Say($"{Place(folder, file)} asks Cycles for an NVIDIA card: using {graphics} here instead.");
        }
    }

    [GeneratedRegex("""(["'])(?:OPTIX|CUDA)\1""")]
    private static partial Regex OtherGraphics();
}
