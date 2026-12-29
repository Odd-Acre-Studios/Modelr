using Modelr.Core.Health;

namespace Modelr.Agent.Mac;

/// <summary>What the agent asks of the computer it runs on. Tests pass a fake.</summary>
public interface IMachine
{
    /// <summary>macOS's thermal pressure level: 0 is normal. Null where there is no such thing.</summary>
    Task<int?> ReadHeatAsync(CancellationToken cancellationToken);

    /// <summary>Everything else on the gauges. What can't be read is left null.</summary>
    Task<HealthReading> ReadHealthAsync(string folder, CancellationToken cancellationToken);

    /// <summary>Every program running, with the processor time it has used so far. Null where that can't be read.</summary>
    Task<IReadOnlyList<ProgramTime>?> ReadProgramsAsync(CancellationToken cancellationToken);

    /// <summary>The first of these found in a running program's command line, or null.</summary>
    string? FindRunning(IReadOnlyList<string> programs);

    long FreeBytes(string folder);
}

/// <param name="Processor">Added up over all processors, so two busy ones make two seconds each second.</param>
public sealed record ProgramTime(int Id, int Parent, TimeSpan Processor);

/// <summary>Ollama's models, which share the Mac's memory with every module.</summary>
public interface ILanguageModels
{
    /// <summary>The models in memory. Empty if Ollama isn't running.</summary>
    Task<IReadOnlyList<string>> LoadedAsync(CancellationToken cancellationToken);

    /// <summary>Unloads every model and waits until they are gone.</summary>
    Task UnloadAsync(Action<string> say, CancellationToken cancellationToken);
}
