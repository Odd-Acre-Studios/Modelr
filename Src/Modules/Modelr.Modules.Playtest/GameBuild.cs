using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.Json;
using Modelr.Core.Modules;

namespace Modelr.Modules.Playtest;

/// <summary>A game unpacked from its zip and ready to start.</summary>
internal sealed record GameBuild(string Name, string Version, string Program)
{
    private const UnixFileMode MayRun = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;

    /// <summary>What a build must be made for to run on this computer.</summary>
    public static string Here { get; } =
        (OperatingSystem.IsMacOS() ? "macos" : OperatingSystem.IsWindows() ? "windows" : "linux")
        + "-" + RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant();

    public static async Task<GameBuild> UnpackAsync(IModuleRun run, string zip, CancellationToken cancellationToken)
    {
        string folder = Path.Combine(run.WorkFolder, "game");
        Manifest manifest;
        try
        {
            using ZipArchive archive = ZipFile.OpenRead(zip);
            manifest = await ReadManifestAsync(archive, cancellationToken).ConfigureAwait(false);
            Check(manifest);
            long needed = archive.Entries.Sum(e => e.Length);
            long free = new DriveInfo(Path.GetFullPath(run.WorkFolder)).AvailableFreeSpace;
            // As much again for what the runs write.
            if (needed * 2 > free)
                throw new ModuleFailedException($"There isn't enough free space to unpack the game. It needs {Gigabytes(needed * 2)}, "
                    + $"and {Gigabytes(free)} is free.");
            run.Say($"Unpacking {manifest.Name} {manifest.Version}...");
            archive.ExtractToDirectory(folder); // refuses a file that would land outside the folder
        }
        catch (InvalidDataException)
        {
            throw new ModuleFailedException("The zip file is damaged. Make the build again, or send it again.");
        }

        string program = Path.GetFullPath(Path.Combine(folder, manifest.Program!));
        if (!program.StartsWith(Path.GetFullPath(folder) + Path.DirectorySeparatorChar, StringComparison.Ordinal) || !File.Exists(program))
            throw new ModuleFailedException($"The build says its program is '{manifest.Program}', but that isn't in the zip. Make the build again.");
        // A zip made on Windows doesn't say which files are programs.
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(program, File.GetUnixFileMode(program) | MayRun);
        if (OperatingSystem.IsMacOS())
            await SignAsync(run, folder, program, cancellationToken).ConfigureAwait(false);
        return new GameBuild(manifest.Name!, manifest.Version ?? "", program);
    }

    private static async Task<Manifest> ReadManifestAsync(ZipArchive archive, CancellationToken cancellationToken)
    {
        if (archive.GetEntry(Contract.ManifestName) is not { } entry)
            throw new ModuleFailedException($"This isn't a build for playtests: there is no {Contract.ManifestName} at the top of the zip. "
                + "A normal build of a game can't play itself.");
        try
        {
            await using Stream stream = await entry.OpenAsync(cancellationToken).ConfigureAwait(false);
            return await JsonSerializer.DeserializeAsync<Manifest>(stream, Contract.Json, cancellationToken).ConfigureAwait(false)
                ?? throw new JsonException("it is empty");
        }
        catch (JsonException exception)
        {
            throw new ModuleFailedException($"The build's {Contract.ManifestName} can't be read: {exception.Message}");
        }
    }

    private static void Check(Manifest manifest)
    {
        if (manifest.Contract > Contract.Version)
            throw new ModuleFailedException("This build is made for a newer Modelr. Update the app and the agent, then try again.");
        if (manifest.Contract < Contract.Version)
            throw new ModuleFailedException("This build is too old for this Modelr. Make it again from the newest version of the game.");
        if (string.IsNullOrWhiteSpace(manifest.Name) || string.IsNullOrWhiteSpace(manifest.Program))
            throw new ModuleFailedException($"The build's {Contract.ManifestName} doesn't say what the game is called or which program to start.");
        if (manifest.Platform != Here)
            throw new ModuleFailedException($"This build is for {manifest.Platform ?? "an unknown computer"}, but this one needs {Here}. "
                + "Make the build for that instead.");
    }

    /// <summary>
    /// An Apple chip only runs code with a signature, even one that names nobody, and a build made on a PC may have none. What
    /// has a good one keeps it. The program goes last, because it can vouch for the others.
    /// </summary>
    private static async Task SignAsync(IModuleRun run, string folder, string program, CancellationToken cancellationToken)
    {
        const string Codesign = "/usr/bin/codesign";
        IEnumerable<string> libraries = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Where(f => Path.GetExtension(f) is ".dylib" or ".so");
        int signed = 0;
        foreach (string file in libraries.Append(program))
        {
            if (await run.RunProgramAsync(new(Codesign, ["--verify", file]), cancellationToken, _ => { }).ConfigureAwait(false) == 0)
                continue;
            List<string> said = [];
            if (await run.RunProgramAsync(new(Codesign, ["--force", "--sign", "-", file]), cancellationToken, said.Add).ConfigureAwait(false) != 0)
            {
                said.ForEach(run.Say);
                throw new ModuleFailedException($"The Mac wouldn't sign {Path.GetFileName(file)}, and won't run it without. The lines above say why. "
                    + "If they mention developer tools, run xcode-select --install on the Mac once, then try again.");
            }
            signed++;
        }
        if (signed > 0)
            run.Say($"Signed {signed} files that had no signature, so the Mac will run them.");
    }

    private static string Gigabytes(long bytes) => FormattableString.Invariant($"{bytes / 1e9:0.0} GB");
}
