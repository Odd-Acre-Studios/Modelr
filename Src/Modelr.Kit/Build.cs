using Modelr.Core.Modules;

namespace Modelr.Kit;

/// <summary>
/// Apple's compiler, for building tools from their source code. It comes with Apple's command line tools, which need the
/// Mac's password to install, so Modelr only checks for it.
/// </summary>
public sealed class AppleCompiler : IRequirement
{
    public static readonly AppleCompiler Instance = new();

    public string Id => "apple-compiler";

    public string Plan => "Check that Apple's compiler works";

    public long DownloadBytes => 0;

    public async Task<bool> IsMetAsync(IModuleContext context, CancellationToken cancellationToken)
    {
        string source = Path.Combine(context.WorkFolder, "check.cpp");
        await File.WriteAllTextAsync(source, "#include <array>\n#include <cstdint>\nint main() { return 0; }\n", cancellationToken).ConfigureAwait(false);
        try
        {
            return await context.RunProgramAsync(new ProgramStart("clang++", ["-std=c++17", source, "-o", Path.Combine(context.WorkFolder, "check")]),
                cancellationToken, _ => { }).ConfigureAwait(false) == 0;
        }
        catch (ModuleFailedException)
        {
            return false; // not there at all
        }
        finally
        {
            File.Delete(source);
        }
    }

    public Task EnsureAsync(IModuleContext context, CancellationToken cancellationToken) =>
        throw new ModuleFailedException("Apple's compiler isn't working. In Terminal on the Mac, run: xcode-select --install, then set this up again.");
}

/// <summary>A program built from source code with cmake and ninja. Built again if its source changes.</summary>
public sealed class CMakeBuild(GitSource source, string target, IReadOnlyList<string> options, Homebrew cmake, Homebrew ninja, string plan) : IRequirement
{
    public string Id => source.Id + "-" + target;

    public string Plan => plan;

    public long DownloadBytes => 1_000_000_000;

    private const string Marker = ".modelr-built";

    public string Program(IModuleContext context) => Path.Combine(source.Folder(context), "build", target);

    /// <summary>Built from this code: by Modelr for this commit, or by the old script, from code Modelr hasn't moved.</summary>
    public Task<bool> IsMetAsync(IModuleContext context, CancellationToken cancellationToken) => Task.FromResult(File.Exists(Program(context))
        && (source.Untouched(context) || ReadMarker(context) == source.Commit));

    public string Describe(IModuleContext context) => File.Exists(Program(context)) ? $"Build {target} again, in {source.Folder(context)}, from the updated code" : Plan;

    private string? ReadMarker(IModuleContext context) =>
        Path.Combine(source.Folder(context), "build", Marker) is var marker && File.Exists(marker) ? File.ReadAllText(marker).Trim() : null;

    public async Task EnsureAsync(IModuleContext context, CancellationToken cancellationToken)
    {
        string folder = source.Folder(context);
        var environment = new Dictionary<string, string?>
        {
            // So cmake finds ninja, which is also from Homebrew.
            ["PATH"] = Path.GetDirectoryName(ninja.Program(context)) + ":" + Environment.GetEnvironmentVariable("PATH"),
        };
        string[][] steps =
        [
            ["--fresh", "-S", ".", "-B", "build", "-G", "Ninja", "-DCMAKE_BUILD_TYPE=Release", .. options],
            ["--build", "build", "--target", target],
        ];
        foreach (string[] step in steps)
        {
            int exit = await context.RunProgramAsync(new ProgramStart(cmake.Program(context), step) { WorkingFolder = folder, Environment = environment },
                cancellationToken).ConfigureAwait(false);
            if (exit != 0)
                throw new ModuleFailedException($"Building {target} failed (cmake ended with {exit}). The lines above say why.");
        }
        if (!File.Exists(Program(context)))
            throw new ModuleFailedException($"The build finished, but {target} isn't there.");
        await File.WriteAllTextAsync(Path.Combine(source.Folder(context), "build", Marker), source.Commit, cancellationToken).ConfigureAwait(false);
    }
}
