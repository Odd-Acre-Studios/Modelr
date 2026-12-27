using System.Text.Json;

namespace Modelr.Modules.Playtest;

// The files a game and this module share. Only the game knows what a scenario and its numbers mean, so any game that reads
// and writes these works. A change that an older game couldn't handle raises Contract.Version, here and there.

internal static class Contract
{
    public const int Version = 1;

    public const string ManifestName = "playtest.json";
    public const string ResultName = "result.json";

    /// <summary>A folder a game may make next to its result. What is in it goes into the zip with the results.</summary>
    public const string KeepName = "keep";

    /// <summary>What the lines meant for us start with. The game's other output is only kept in case it goes wrong.</summary>
    public const string Ours = "[playtest] ";

    public static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web) { WriteIndented = true };
}

/// <summary>playtest.json, at the top of the zip: what the build is.</summary>
/// <param name="Platform">macos-arm64, linux-x64 or windows-x64.</param>
/// <param name="Program">What to start, from the top of the zip.</param>
internal sealed record Manifest(int Contract, string? Name, string? Version, string? Platform, string? Program);

/// <summary>What one run should play. The game gets it as a file.</summary>
/// <param name="Minutes">Of the game, not real ones.</param>
internal sealed record Plan(int Contract, int Seed, double Minutes, string Scenario);

/// <summary>result.json, which the game writes when a run is over.</summary>
/// <param name="Fingerprint">The same for two runs that went exactly the same way.</param>
internal sealed record Result(string? Outcome, IReadOnlyList<string>? Errors, string? Fingerprint, IReadOnlyList<Number>? Numbers);

internal sealed record Number(string Name, double Value);
