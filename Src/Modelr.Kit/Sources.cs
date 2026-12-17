using Modelr.Core.Modules;

namespace Modelr.Kit;

/// <summary>Source code from a git repository, at an exact commit, checked after fetching.</summary>
public sealed class GitSource(string name, string url, string commit, string plan) : IRequirement
{
    private const string Marker = ".modelr-commit";

    public string Id => $"{name}-{commit[..12]}";

    public string Plan => plan;

    public long DownloadBytes => 200_000_000;

    public string Folder(IModuleContext context) => ToolFolders.Of(context, name, commit[..12]);

    public Task<bool> IsMetAsync(IModuleContext context, CancellationToken cancellationToken)
    {
        string marker = Path.Combine(Folder(context), Marker);
        return Task.FromResult(File.Exists(marker) && File.ReadAllText(marker).Trim() == commit);
    }

    public async Task EnsureAsync(IModuleContext context, CancellationToken cancellationToken)
    {
        string folder = Folder(context);
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
        Directory.CreateDirectory(folder);
        string? head = null;
        foreach (string[] step in (string[][])[
            ["init", "-q"],
            ["fetch", "-q", "--depth", "1", url, commit],
            ["-c", "advice.detachedHead=false", "checkout", "-q", "FETCH_HEAD"],
            ["rev-parse", "HEAD"]])
        {
            int exit = await context.RunProgramAsync(new ProgramStart("git", step) { WorkingFolder = folder }, cancellationToken,
                line => head = line.Trim()).ConfigureAwait(false);
            if (exit != 0)
                throw new ModuleFailedException($"Couldn't get {name} from {new Uri(url).Host}: git {step[0]} ended with {exit}.");
        }
        if (head != commit)
            throw new ModuleFailedException($"{name} isn't the version that was checked, so it wasn't used.");
        await File.WriteAllTextAsync(Path.Combine(folder, Marker), commit, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>A Python of its own, with exactly the packages in a lock file, each checked by its hash.</summary>
public sealed class PythonEnvironment(Uv uv, string name, string python, Func<IModuleContext, string> lockFile, long bytes) : IRequirement
{
    private const string Marker = ".modelr-lock";

    public string Id => $"{name}-python{python}";

    public string Plan => $"Install Python {python} and the exact packages {name} needs";

    public long DownloadBytes => bytes;

    public string Folder(IModuleContext context) => ToolFolders.Of(context, name + "-python", python);

    public string Python(IModuleContext context) => Path.Combine(Folder(context), "bin", "python");

    public async Task<bool> IsMetAsync(IModuleContext context, CancellationToken cancellationToken)
    {
        string marker = Path.Combine(Folder(context), Marker);
        // A changed lock file means other packages: then it is set up again.
        return File.Exists(Python(context)) && File.Exists(marker)
            && await File.ReadAllTextAsync(marker, cancellationToken).ConfigureAwait(false) == await File.ReadAllTextAsync(lockFile(context), cancellationToken).ConfigureAwait(false);
    }

    public async Task EnsureAsync(IModuleContext context, CancellationToken cancellationToken)
    {
        string folder = Folder(context);
        Dictionary<string, string?> environment = ToolFolders.PythonEnvironment(context);
        await RunAsync(context, ["venv", "--quiet", "--clear", "--python", python, folder], environment, cancellationToken).ConfigureAwait(false);
        environment["VIRTUAL_ENV"] = folder;
        await RunAsync(context, ["pip", "sync", "--require-hashes", lockFile(context)], environment, cancellationToken).ConfigureAwait(false);
        File.Copy(lockFile(context), Path.Combine(folder, Marker), overwrite: true);
    }

    private async Task RunAsync(IModuleContext context, string[] arguments, Dictionary<string, string?> environment, CancellationToken cancellationToken)
    {
        int exit = await context.RunProgramAsync(new ProgramStart(uv.Program(context), arguments) { Environment = environment }, cancellationToken)
            .ConfigureAwait(false);
        if (exit != 0)
            throw new ModuleFailedException($"uv {arguments[0]} failed for {name} (it ended with {exit}). The lines above say why.");
    }
}

/// <summary>One file of an AI model on Hugging Face, with its size and checksum at the pinned version.</summary>
public sealed record ModelFile(string Path, long Bytes, string Sha256);

/// <summary>
/// Files of an AI model from Hugging Face, at an exact version, each checked as it arrives. Kept in the shared model
/// folder by repository and version, so modules that use the same ones share one copy.
/// </summary>
public sealed class HuggingFaceFiles(string repository, string revision, IReadOnlyList<ModelFile> files, string plan) : IRequirement
{
    public string Id => $"{repository.Replace('/', '-')}-{revision[..12]}";

    public string Plan => plan;

    public long DownloadBytes => files.Sum(f => f.Bytes);

    public string PathOf(IModuleContext context, string file) =>
        System.IO.Path.Combine(ToolFolders.Models(context), "modelr", repository.Replace('/', System.IO.Path.DirectorySeparatorChar), revision, file);

    public Task<bool> IsMetAsync(IModuleContext context, CancellationToken cancellationToken) =>
        Task.FromResult(files.All(f => new FileInfo(PathOf(context, f.Path)) is { Exists: true } info && info.Length == f.Bytes));

    /// <summary>Where the files come from. Tests stand in for Hugging Face.</summary>
    internal string Site { get; init; } = "https://huggingface.co";

    public async Task EnsureAsync(IModuleContext context, CancellationToken cancellationToken)
    {
        foreach ((ModelFile file, int number) in files.Select((f, i) => (f, i + 1)))
        {
            string to = PathOf(context, file.Path);
            if (new FileInfo(to) is { Exists: true } info && info.Length == file.Bytes)
                continue;
            context.Say($"Downloading {file.Path}, {file.Bytes / 1e9:0.0} GB ({number} of {files.Count})");
            await Download.FileAsync(context, new Uri($"{Site}/{repository}/resolve/{revision}/{file.Path}"), to, file.Sha256,
                cancellationToken).ConfigureAwait(false);
        }
    }
}

/// <summary>A program from Homebrew. Not pinned: Homebrew keeps one version of each, and other things on the Mac may use it.</summary>
public sealed class Homebrew(string formula, string command, string plan) : IRequirement
{
    private static readonly string[] Prefixes = ["/opt/homebrew", "/usr/local"];

    public string Id => "homebrew-" + formula;

    public string Plan => plan;

    public long DownloadBytes => 100_000_000;

    public string Program(IModuleContext context) =>
        Prefixes.Select(prefix => Path.Combine(prefix, "bin", command)).FirstOrDefault(File.Exists) ?? command;

    public Task<bool> IsMetAsync(IModuleContext context, CancellationToken cancellationToken) =>
        Task.FromResult(Prefixes.Any(prefix => File.Exists(Path.Combine(prefix, "bin", command))));

    public async Task EnsureAsync(IModuleContext context, CancellationToken cancellationToken)
    {
        string brew = Prefixes.Select(prefix => Path.Combine(prefix, "bin", "brew")).FirstOrDefault(File.Exists)
            ?? throw new ModuleFailedException($"{formula} comes from Homebrew, which isn't on this Mac. Install it from brew.sh, then try again.");
        int exit = await context.RunProgramAsync(new ProgramStart(brew, ["install", formula])
        {
            Environment = new Dictionary<string, string?> { ["HOMEBREW_NO_AUTO_UPDATE"] = "1", ["HOMEBREW_NO_ANALYTICS"] = "1" },
        }, cancellationToken).ConfigureAwait(false);
        if (exit != 0)
            throw new ModuleFailedException($"Homebrew couldn't install {formula} (it ended with {exit}). Try: brew update");
    }
}
