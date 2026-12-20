using System.Globalization;
using System.Text.RegularExpressions;
using Modelr.Core.Modules;
using Modelr.Kit;

namespace Modelr.Modules.GameReady;

/// <summary>
/// A light copy of a 3D model for a game: fewer triangles, a new texture layout with the original's look baked onto it,
/// facing forward with its feet at the origin, saved as the same type it came as (GLB or FBX). Blender does it, with the old
/// script's own Blender script.
/// </summary>
public sealed class GameReadyModule : IModule
{
    private const string Ours = "[game-ready]";

    /// <summary>
    /// How far the script has got by what it says, roughly by how long each part takes: rebuilding the surface and baking
    /// are the long ones. The script doesn't change, so neither do these.
    /// </summary>
    private static readonly (string Start, int Percent)[] Milestones =
    [
        ("original:", 5), ("filled the hollow", 15), ("rebuilt the surface", 35), ("light version", 42), ("texture layout", 55),
        ("baking the colors", 60), ("baked BaseColor", 70), ("baked Metallic", 77), ("baked Roughness", 84), ("baked Normal", 92),
        ("finished:", 100),
    ];
    private const int LinesKeptForAProblem = 15;

    public ModuleDescription Description { get; } = new("game-ready", "Make 3D model game-ready",
    [
        new("model", "3D model (GLB or FBX: the result is the same type)", InputType.File) { Required = true, Accepts = ["glb", "fbx"] },
        new("name", "File name", InputType.Name) { Required = true, NameFrom = "model", NameSuffix = "-game" },
        new("triangles", "Triangles", InputType.Integer) { Default = "30000", Min = 500, Max = 500_000 },
        new("height", "Height in meters (0 leaves the size alone)", InputType.Number) { Default = "0", Min = 0, Max = 1000 },
    ])
    { Makes = ["glb", "fbx"] };

    public IReadOnlyList<IRequirement> Requirements { get; } = [Blender.Instance];

    public async Task RunAsync(IModuleRun run, CancellationToken cancellationToken)
    {
        long triangles = run.Values.Integer("triangles");
        // The same type as it was given, so a model goes back to wherever it came from.
        string model = run.Values.FilePath("model")!;
        string output = run.NewOutput(run.Values.Text("name"), Path.GetExtension(model).TrimStart('.').ToLowerInvariant());
        var lastLines = new Queue<string>();
        int exit = 0;
        for (int attempt = 1; attempt <= Attempts; attempt++)
        {
            lastLines.Clear();
            exit = await BlenderAsync(run, model, output, triangles, lastLines, cancellationToken).ConfigureAwait(false);
            if (!Crashed(exit) || attempt == Attempts)
                break;
            // Blender's surface rebuilding (OpenVDB) now and then crashes, at random: a second go usually works.
            run.Say("Blender crashed. Trying once more.");
            File.Delete(output);
        }
        if (exit != 0 || !File.Exists(output))
        {
            foreach (string line in lastLines)
                run.Say(line);
            throw new ModuleFailedException(exit != 0 ? $"Blender couldn't do it (it ended with {exit}). The lines above say why." : "It finished, but made no model.");
        }
        run.Keep(output);
    }

    private const int Attempts = 2;

    /// <summary>
    /// Blender itself stopped, rather than the script saying it couldn't: the script's own problems end it with 1, as asked.
    /// A crash is a signal on a Mac (139 and the like) or an exception code on Windows (negative).
    /// </summary>
    public static bool Crashed(int exit) => exit is not (0 or 1);

    private static Task<int> BlenderAsync(IModuleRun run, string model, string output, long triangles, Queue<string> lastLines,
        CancellationToken cancellationToken) =>
        run.RunProgramAsync(new ProgramStart(Blender.Instance.Program,
        [
            "-b", "--factory-startup", "--python-exit-code", "1", "--python", Path.Combine(run.ModuleFolder, "Modelr.Modules.GameReady.py"), "--",
            model, output, $"{triangles}", triangles < 10_000 ? "1024" : "2048",
            run.Values.Number("height").ToString(CultureInfo.InvariantCulture),
        ])
        {
            Environment = new Dictionary<string, string?> { ["PYTHONPATH"] = null, ["PYTHONHOME"] = null },
        }, cancellationToken, line =>
        {
            // Blender says a great deal. Show the script's own lines, and keep the rest in case it fails.
            if (line.StartsWith(Ours, StringComparison.Ordinal))
            {
                string said = line[Ours.Length..].Trim();
                run.Say(said);
                if (Milestones.FirstOrDefault(m => said.StartsWith(m.Start, StringComparison.Ordinal)) is { Start: not null } reached)
                    run.Progress(reached.Percent);
            }
            lastLines.Enqueue(line);
            if (lastLines.Count > LinesKeptForAProblem)
                lastLines.Dequeue();
        });
}

/// <summary>Blender 5.3 or newer, which the script was tried with. Installed with Homebrew, into Applications.</summary>
internal sealed partial class Blender : IRequirement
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
    internal static Version? Parse(string line) =>
        Named().Match(line) is { Success: true } match && Version.TryParse(match.Groups[1].Value, out Version? version) ? version : null;

    [GeneratedRegex(@"^Blender (\d+\.\d+(?:\.\d+)?)")]
    private static partial Regex Named();
}
