using System.Formats.Tar;
using System.IO.Compression;
using Modelr.Core.Modules;

namespace Modelr.Kit;

/// <summary>
/// uv, which installs Python tools each with their own Python, so none of them touches another or the Mac's own Python.
/// A copy of a pinned version, kept in the tools folder: whatever uv is elsewhere on the Mac is left alone.
/// </summary>
public sealed class Uv(string version, string sha256) : IRequirement
{
    /// <summary>The newest when added, 2026-12-17, with the checksum from its release.</summary>
    public static readonly Uv Current = new("0.14.0", "9f29a3f22aff771cb5695eb5e3f77e359177e6d09ea0278b0aa3928ec6b63fb1");

    public string Id => "uv-" + version;

    public string Plan => $"Install uv {version}, which installs Python tools (about 20 MB)";

    public long DownloadBytes => 20_000_000;

    public string Program(IModuleContext context) => Path.Combine(ToolFolders.Of(context, "uv", version), "uv");

    public Task<bool> IsMetAsync(IModuleContext context, CancellationToken cancellationToken) => Task.FromResult(File.Exists(Program(context)));

    public async Task EnsureAsync(IModuleContext context, CancellationToken cancellationToken)
    {
        string folder = ToolFolders.Of(context, "uv", version);
        string archive = Path.Combine(ToolFolders.Cache(context), $"uv-{version}.tar.gz");
        await Download.FileAsync(context, new Uri($"https://github.com/astral-sh/uv/releases/download/{version}/uv-aarch64-apple-darwin.tar.gz"),
            archive, sha256, cancellationToken).ConfigureAwait(false);
        string unpacked = folder + ".partial";
        if (Directory.Exists(unpacked))
            Directory.Delete(unpacked, recursive: true);
        Directory.CreateDirectory(unpacked);
        await using (FileStream file = File.OpenRead(archive))
        await using (var unzipped = new GZipStream(file, CompressionMode.Decompress))
            await TarFile.ExtractToDirectoryAsync(unzipped, unpacked, overwriteFiles: true, cancellationToken).ConfigureAwait(false);
        // The archive holds a folder with uv in it.
        string uv = Directory.EnumerateFiles(unpacked, "uv", SearchOption.AllDirectories).FirstOrDefault()
            ?? throw new ModuleFailedException("The uv download didn't have uv in it.");
        Directory.CreateDirectory(folder);
        File.Move(uv, Program(context), overwrite: true);
        Directory.Delete(unpacked, recursive: true);
        File.Delete(archive);
    }
}

/// <summary>A Python tool from PyPI, at an exact version, with its own Python, installed by uv.</summary>
/// <param name="command">The program it puts in place, which shows it is installed.</param>
/// <param name="bytes">Roughly how much it and anything it fetches on first use take, to check for space first.</param>
public sealed class PythonTool(Uv uv, string package, string version, string python, string command, string sizeNote, long bytes) : IRequirement
{
    public string Id => $"{package}-{version}";

    public string Plan => $"Install {package} {version} with its own Python {python}{sizeNote}";

    public long DownloadBytes => bytes;

    public string Program(IModuleContext context) => Path.Combine(ToolFolders.Of(context, package, version), "bin", command);

    public Task<bool> IsMetAsync(IModuleContext context, CancellationToken cancellationToken) => Task.FromResult(File.Exists(Program(context)));

    public async Task EnsureAsync(IModuleContext context, CancellationToken cancellationToken)
    {
        string folder = ToolFolders.Of(context, package, version);
        Dictionary<string, string?> environment = ToolFolders.PythonEnvironment(context);
        environment["UV_TOOL_DIR"] = Path.Combine(folder, "tools");
        environment["UV_TOOL_BIN_DIR"] = Path.Combine(folder, "bin");
        int exit = await context.RunProgramAsync(new ProgramStart(uv.Program(context), ["tool", "install", "--python", python, $"{package}=={version}"])
        {
            Environment = environment,
        }, cancellationToken).ConfigureAwait(false);
        if (exit != 0)
            throw new ModuleFailedException($"{package} didn't install (uv ended with {exit}). The lines above say why.");
        exit = await context.RunProgramAsync(new ProgramStart(Program(context), ["--help"]) { Environment = environment }, cancellationToken, _ => { })
            .ConfigureAwait(false);
        if (exit != 0)
            throw new ModuleFailedException($"{package} installed, but doesn't start.");
    }
}
