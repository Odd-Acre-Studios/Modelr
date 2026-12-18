using Modelr.Core.Modules;

namespace Modelr.Kit;

/// <summary>
/// Source code from a git repository, at an exact commit, checked after fetching, with any parts it brings in. The old
/// script's copy is used if it is at this commit, and moved to it, where it is, if not.
/// </summary>
/// <param name="earlier">Its folder in the old script's install.</param>
public sealed class GitSource(string name, string url, string commit, string plan, bool withSubmodules = false, string? earlier = null) : IRequirement
{
    /// <summary>Written by Modelr once it has fetched a copy, or moved the old script's one, to its commit.</summary>
    public const string Marker = ".modelr-commit";

    public string Id => $"{name}-{commit[..12]}";

    public string Commit => commit;

    public string Plan => plan;

    public long DownloadBytes => 200_000_000;

    /// <summary>The copy in use: Modelr's own, or the old script's.</summary>
    public string Folder(IModuleContext context) => IsOurs(context) ? Ours(context) : Earlier(context) ?? Ours(context);

    public string Describe(IModuleContext context) => !IsOurs(context) && Earlier(context) is { } folder && Head(folder) != commit
        ? $"Update {name} in {folder} to the version that was checked"
        : plan;

    public Task<bool> IsMetAsync(IModuleContext context, CancellationToken cancellationToken) =>
        Task.FromResult(IsOurs(context) || Earlier(context) is { } folder && Head(folder) == commit);

    /// <summary>Whether the copy in use is the old script's.</summary>
    public bool IsEarlier(IModuleContext context) => !IsOurs(context) && Earlier(context) is not null;

    /// <summary>
    /// Whether what was built or installed from this copy can be trusted to match it: it has never been moved by Modelr,
    /// so whatever the old script made from it came from this same code.
    /// </summary>
    public bool Untouched(IModuleContext context) => !File.Exists(Path.Combine(Folder(context), Marker));

    public async Task EnsureAsync(IModuleContext context, CancellationToken cancellationToken)
    {
        string folder;
        if (!IsOurs(context) && Earlier(context) is { } existing)
        {
            folder = existing; // moved where it is, so what else uses it there keeps working
        }
        else
        {
            folder = Ours(context);
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
            Directory.CreateDirectory(folder);
            await GitAsync(context, folder, ["init", "-q"], cancellationToken).ConfigureAwait(false);
        }
        await GitAsync(context, folder, ["fetch", "-q", "--depth", "1", url, commit], cancellationToken).ConfigureAwait(false);
        await GitAsync(context, folder, ["-c", "advice.detachedHead=false", "checkout", "-q", "--force", "FETCH_HEAD"], cancellationToken).ConfigureAwait(false);
        if (Head(folder) != commit)
            throw new ModuleFailedException($"{name} isn't the version that was checked, so it wasn't used.");
        if (withSubmodules)
            await GitAsync(context, folder, ["submodule", "update", "-q", "--init", "--recursive", "--depth", "1"], cancellationToken).ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(folder, Marker), commit, cancellationToken).ConfigureAwait(false);
    }

    private async Task GitAsync(IModuleContext context, string folder, string[] arguments, CancellationToken cancellationToken)
    {
        int exit = await context.RunProgramAsync(new ProgramStart("git", arguments) { WorkingFolder = folder }, cancellationToken).ConfigureAwait(false);
        if (exit != 0)
            throw new ModuleFailedException($"Couldn't get {name} from {new Uri(url).Host}: git {arguments[0]} ended with {exit}.");
    }

    private string Ours(IModuleContext context) => ToolFolders.Of(context, name, commit[..12]);

    private bool IsOurs(IModuleContext context) =>
        File.Exists(Path.Combine(Ours(context), Marker)) && File.ReadAllText(Path.Combine(Ours(context), Marker)).Trim() == commit;

    private string? Earlier(IModuleContext context) =>
        earlier is not null && ToolFolders.Earlier(context, earlier) is { } folder && Head(folder) is not null ? folder : null;

    /// <summary>The commit checked out: git writes it in HEAD when it isn't on a branch, which is how these are fetched.</summary>
    internal static string? Head(string folder)
    {
        string head = Path.Combine(folder, ".git", "HEAD");
        return File.Exists(head) && File.ReadAllText(head).Trim() is { Length: 40 } sha && sha.All(char.IsAsciiHexDigitLower) ? sha : null;
    }
}

/// <summary>A Python of its own, with exactly the packages in a lock file, each checked by its hash.</summary>
/// <param name="earlier">Where the old script's Python for this is, if it set one up, and whether it can be used as it is.</param>
public sealed class PythonEnvironment(Uv uv, string name, string python, Func<IModuleContext, string> lockFile, long bytes,
    Func<IModuleContext, (string Python, bool AsItIs)?>? earlier = null) : IRequirement
{
    private const string Marker = ".modelr-lock";

    public string Id => $"{name}-python{python}";

    public string Plan => $"Install Python {python} and the exact packages {name} needs";

    public long DownloadBytes => bytes;

    public string Folder(IModuleContext context) => ToolFolders.Of(context, name + "-python", python);

    public string Python(IModuleContext context) => Earlier(context) is { } found ? found.Python : Path.Combine(Folder(context), "bin", "python");

    public async Task<bool> IsMetAsync(IModuleContext context, CancellationToken cancellationToken) => Earlier(context) is { } found
        ? found.AsItIs || await SameLockAsync(VirtualEnvironment(found.Python), context, cancellationToken).ConfigureAwait(false)
        : File.Exists(Path.Combine(Folder(context), "bin", "python")) && await SameLockAsync(Folder(context), context, cancellationToken).ConfigureAwait(false);

    public string Describe(IModuleContext context) => Earlier(context) is { } found
        ? $"Update the packages in {VirtualEnvironment(found.Python)} to the exact versions {name} needs"
        : Plan;

    private (string Python, bool AsItIs)? Earlier(IModuleContext context) => earlier?.Invoke(context) is { } found && File.Exists(found.Python) ? found : null;

    private static string VirtualEnvironment(string pythonPath) => Path.GetDirectoryName(Path.GetDirectoryName(pythonPath))!;

    private async Task<bool> SameLockAsync(string folder, IModuleContext context, CancellationToken cancellationToken)
    {
        string marker = Path.Combine(folder, Marker);
        // A changed lock file means other packages: then it is set up again.
        return File.Exists(marker)
            && await File.ReadAllTextAsync(marker, cancellationToken).ConfigureAwait(false) == await File.ReadAllTextAsync(lockFile(context), cancellationToken).ConfigureAwait(false);
    }

    public async Task EnsureAsync(IModuleContext context, CancellationToken cancellationToken)
    {
        Dictionary<string, string?> environment = ToolFolders.PythonEnvironment(context);
        // The old script's, updated where it is; otherwise a new one of its own.
        string folder = Earlier(context) is { } found ? VirtualEnvironment(found.Python) : Folder(context);
        if (Earlier(context) is null)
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

/// <summary>One file of an AI model on Hugging Face, with its size and, where known in advance, its checksum.</summary>
public sealed record ModelFile(string Path, long Bytes, string? Sha256 = null);

/// <summary>
/// Files of an AI model from Hugging Face, at an exact version, each checked as it arrives. Kept in the shared model
/// folder by repository and version, so modules that use the same ones share one copy. For a model that needs an
/// account, the token saved on the Mac is used, and the checksums come from Hugging Face's own list at that version.
/// </summary>
/// <param name="earlier">Where the old script kept these files, laid out as in the repository, if it downloaded them.</param>
public sealed class HuggingFaceFiles(string repository, string revision, IReadOnlyList<ModelFile> files, string plan, bool needsAccount = false,
    Func<IModuleContext, string?>? earlier = null)
    : IRequirement
{
    public const string TokenName = "huggingface";

    public string Id => $"{repository.Replace('/', '-')}-{revision[..12]}";

    public string Plan => plan;

    public long DownloadBytes => files.Sum(f => f.Bytes);

    public bool NeedsAccount => needsAccount;

    public IReadOnlyList<ModelFile> Files => files;

    /// <summary>Where the files come from. Tests stand in for Hugging Face.</summary>
    internal string Site { get; init; } = "https://huggingface.co";

    /// <summary>Where the files are: this copy, or the old script's, if it has all of them.</summary>
    public string Folder(IModuleContext context) => IsOurs(context) ? Ours(context) : Earlier(context) ?? Ours(context);

    public string PathOf(IModuleContext context, string file) => System.IO.Path.Combine(Folder(context), file);

    public Task<bool> IsMetAsync(IModuleContext context, CancellationToken cancellationToken) =>
        Task.FromResult(IsOurs(context) || Earlier(context) is not null);

    private string Ours(IModuleContext context) =>
        System.IO.Path.Combine(ToolFolders.Models(context), "modelr", repository.Replace('/', System.IO.Path.DirectorySeparatorChar), revision);

    private bool IsOurs(IModuleContext context) =>
        files.All(f => new FileInfo(System.IO.Path.Combine(Ours(context), f.Path)) is { Exists: true } info && info.Length == f.Bytes);

    // The old script checked each file as it downloaded, and may have linked them, so here being there is enough.
    private string? Earlier(IModuleContext context) =>
        earlier?.Invoke(context) is { } folder && files.All(f => File.Exists(System.IO.Path.Combine(folder, f.Path))) ? folder : null;

    public async Task EnsureAsync(IModuleContext context, CancellationToken cancellationToken)
    {
        string? token = context.Secret(TokenName);
        if (needsAccount && token is null)
            throw new ModuleFailedException(AccountNeeded("save a Hugging Face token in the app's Settings"));
        try
        {
            IReadOnlyDictionary<string, string> listed = files.All(f => f.Sha256 is not null)
                ? new Dictionary<string, string>()
                : await ListAsync(token, cancellationToken).ConfigureAwait(false);
            foreach ((ModelFile file, int number) in files.Select((f, i) => (f, i + 1)))
            {
                string to = System.IO.Path.Combine(Ours(context), file.Path);
                if (new FileInfo(to) is { Exists: true } info && info.Length == file.Bytes)
                    continue;
                context.Say($"Downloading {file.Path}, {file.Bytes / 1e9:0.0} GB ({number} of {files.Count})");
                await Download.FileAsync(context, new Uri($"{Site}/{repository}/resolve/{revision}/{file.Path}"), to,
                    path => CheckAsync(path, file, listed, cancellationToken), cancellationToken, token).ConfigureAwait(false);
            }
        }
        catch (AccessDeniedException)
        {
            throw new ModuleFailedException(token is null
                ? AccountNeeded("save a Hugging Face token in the app's Settings")
                : AccountNeeded("check that the saved token can read gated models, and is from the account that agreed"));
        }
    }

    private string AccountNeeded(string then) =>
        $"This model needs a free Hugging Face account that has agreed to its terms at huggingface.co/{repository}. Then {then}.";

    /// <summary>
    /// The file is the right one: by its known checksum, or by Hugging Face's own record of it at this version (a
    /// SHA-256 for large files, a git blob SHA-1 for small ones).
    /// </summary>
    private static async Task<bool> CheckAsync(string path, ModelFile file, IReadOnlyDictionary<string, string> listed, CancellationToken cancellationToken)
    {
        if (new FileInfo(path).Length != file.Bytes)
            return false;
        if (file.Sha256 is { } sha256)
            return await Download.HasSha256Async(path, sha256, cancellationToken).ConfigureAwait(false);
        if (!listed.TryGetValue(file.Path, out string? id))
            return false;
        if (id.Length == 64)
            return await Download.HasSha256Async(path, id, cancellationToken).ConfigureAwait(false);
        using var blob = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA1);
        blob.AppendData(System.Text.Encoding.ASCII.GetBytes($"blob {file.Bytes}\0"));
        blob.AppendData(await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false));
        return Convert.ToHexStringLower(blob.GetHashAndReset()) == id;
    }

    /// <summary>Hugging Face's list of the files at this version, with what identifies each.</summary>
    private async Task<IReadOnlyDictionary<string, string>> ListAsync(string? token, CancellationToken cancellationToken)
    {
        using var http = new HttpClient();
        http.DefaultRequestHeaders.UserAgent.ParseAdd("modelr-agent");
        if (token is not null)
            http.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        using HttpResponseMessage response = await http.GetAsync($"{Site}/api/models/{repository}/tree/{revision}?recursive=true", cancellationToken)
            .ConfigureAwait(false);
        if (response.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden)
            throw new AccessDeniedException(response.StatusCode);
        response.EnsureSuccessStatusCode();
        using System.Text.Json.JsonDocument list = await System.Text.Json.JsonDocument.ParseAsync(
            await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false), cancellationToken: cancellationToken).ConfigureAwait(false);
        Dictionary<string, string> found = [];
        foreach (System.Text.Json.JsonElement entry in list.RootElement.EnumerateArray())
        {
            string path = entry.GetProperty("path").GetString()!;
            if (entry.TryGetProperty("lfs", out System.Text.Json.JsonElement lfs) && lfs.TryGetProperty("oid", out System.Text.Json.JsonElement sha))
                found[path] = sha.GetString()!;
            else if (entry.TryGetProperty("oid", out System.Text.Json.JsonElement oid))
                found[path] = oid.GetString()!;
        }
        return found;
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

/// <summary>A Python project's own packages, exactly as its lock file has them, in its own folder.</summary>
public sealed class UvProject(Uv uv, GitSource source, string python, string command, long bytes) : IRequirement
{
    public string Id => source.Id + "-python";

    public string Plan => $"Install the exact Python {python} packages it was released with";

    public long DownloadBytes => bytes;

    private const string Marker = ".modelr-synced";

    public string Program(IModuleContext context) => Path.Combine(source.Folder(context), ".venv", "bin", command);

    /// <summary>Its packages match its code: synced by Modelr for this commit, or the old script's, from code Modelr hasn't moved.</summary>
    public Task<bool> IsMetAsync(IModuleContext context, CancellationToken cancellationToken) => Task.FromResult(File.Exists(Program(context))
        && (source.Untouched(context) || ReadMarker(context) == source.Commit));

    public string Describe(IModuleContext context) =>
        File.Exists(Program(context)) ? $"Update its Python packages in {source.Folder(context)} to match the code" : Plan;

    private string? ReadMarker(IModuleContext context) =>
        Path.Combine(source.Folder(context), ".venv", Marker) is var marker && File.Exists(marker) ? File.ReadAllText(marker).Trim() : null;

    public async Task EnsureAsync(IModuleContext context, CancellationToken cancellationToken)
    {
        int exit = await context.RunProgramAsync(new ProgramStart(uv.Program(context), ["sync", "--frozen", "--no-dev", "--python", python])
        {
            WorkingFolder = source.Folder(context),
            Environment = ToolFolders.PythonEnvironment(context),
        }, cancellationToken).ConfigureAwait(false);
        if (exit != 0)
            throw new ModuleFailedException($"Its packages didn't install (uv ended with {exit}). The lines above say why.");
        if (!File.Exists(Program(context)))
            throw new ModuleFailedException($"Its packages installed, but {command} isn't there.");
        await File.WriteAllTextAsync(Path.Combine(source.Folder(context), ".venv", Marker), source.Commit, cancellationToken).ConfigureAwait(false);
    }
}
