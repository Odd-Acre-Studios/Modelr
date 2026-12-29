using System.Text.RegularExpressions;
using Modelr.Core.Modules;

namespace Modelr.Kit;

/// <summary>Blender 5.3 or newer, which the scripts were tried with. Installed with Homebrew, into Applications.</summary>
public sealed partial class Blender : IRequirement
{
    public static readonly Blender Instance = new();

    private static readonly Version Oldest = new(5, 3);

    public string Program => Path.Combine("/Applications", "Blender.app", "Contents", "MacOS", "Blender");

    public string Id => "blender";

    public string Plan => "Install Blender 5.3 or newer with Homebrew, into Applications, if it isn't there already (about 2 GB)";

    public string Describe(IModuleContext context) =>
        File.Exists(Program) ? $"Update Blender to {Oldest} or newer, with Homebrew if that is how it was installed" : Plan;

    public long DownloadBytes => 2_000_000_000;

    public async Task<bool> IsMetAsync(IModuleContext context, CancellationToken cancellationToken) =>
        File.Exists(Program) && await VersionAsync(context, cancellationToken).ConfigureAwait(false) >= Oldest;

    public async Task EnsureAsync(IModuleContext context, CancellationToken cancellationToken)
    {
        string? brew = new[] { "/opt/homebrew/bin/brew", "/usr/local/bin/brew" }.FirstOrDefault(File.Exists);
        bool there = File.Exists(Program);
        // One that is already here is updated the way it came: with Homebrew if Homebrew installed it.
        if (there && (brew is null || await BrewAsync(context, brew, ["list", "--cask", "blender"], cancellationToken).ConfigureAwait(false) != 0))
            throw new ModuleFailedException($"Blender {await VersionAsync(context, cancellationToken).ConfigureAwait(false)} is already here, and this needs "
                + $"{Oldest} or newer. It wasn't installed with Homebrew, so update it the way it was installed.");
        if (brew is null)
            throw new ModuleFailedException("Blender comes from Homebrew, which isn't on this Mac. Install it from brew.sh, then try again.");
        int exit = await BrewAsync(context, brew, [there ? "upgrade" : "install", "--cask", "blender"], cancellationToken).ConfigureAwait(false);
        if (exit != 0)
            throw new ModuleFailedException($"Homebrew couldn't {(there ? "update" : "install")} Blender (it ended with {exit}).");
    }

    private static Task<int> BrewAsync(IModuleContext context, string brew, string[] arguments, CancellationToken cancellationToken) =>
        context.RunProgramAsync(new ProgramStart(brew, arguments)
        {
            Environment = new Dictionary<string, string?> { ["HOMEBREW_NO_AUTO_UPDATE"] = "1", ["HOMEBREW_NO_ANALYTICS"] = "1" },
        }, cancellationToken);

    private async Task<Version?> VersionAsync(IModuleContext context, CancellationToken cancellationToken)
    {
        Version? found = null;
        await context.RunProgramAsync(new ProgramStart(Program, ["--version"]), cancellationToken, line => found ??= Parse(line)).ConfigureAwait(false);
        return found;
    }

    /// <summary>From "Blender 5.3.1" or "Blender 5.3".</summary>
    public static Version? Parse(string line) =>
        Named().Match(line) is { Success: true } match && Version.TryParse(match.Groups[1].Value, out Version? version) ? version : null;

    [GeneratedRegex(@"^Blender (\d+\.\d+(?:\.\d+)?)")]
    private static partial Regex Named();
}
