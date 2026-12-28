using System.Text.Json;
using Modelr.Files;

namespace Modelr.Client.Lab;

/// <summary>What the Fight lab remembers on this PC. The fights themselves are in a file of their own, as that is a long one.</summary>
public sealed record LabState
{
    /// <summary>The build last opened.</summary>
    public string Build { get; init; } = "";

    public LabSetup? Setup { get; init; }

    /// <summary>Heroes kept under a name.</summary>
    public IReadOnlyList<LabHero> Heroes { get; init; } = [];

    /// <summary>The spare gear of the last save that was opened.</summary>
    public IReadOnlyList<LabPiece> Spares { get; init; } = [];

    /// <summary>How long the Mac took for a fight last time, to guess the next.</summary>
    public double? SecondsAFight { get; init; }
}

/// <summary>Keeps something of the lab in a file. Losing it loses no results, so a file that can't be read is simply started afresh.</summary>
public sealed class LabFile<T>(string path) where T : class, new()
{
    public T Load()
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), LabJson.Options) ?? new() : new();
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return new();
        }
    }

    /// <summary>Returns why it couldn't be saved, or null.</summary>
    public string? Save(T what)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            WholeFile.Write(path, JsonSerializer.Serialize(what, LabJson.Options));
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return "What is in the Fight lab couldn't be saved: " + exception.Message;
        }
    }
}
