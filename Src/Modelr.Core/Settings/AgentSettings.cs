namespace Modelr.Core.Settings;

/// <summary>The agent's settings, kept on the Mac and changed in the app.</summary>
public sealed record AgentSettings
{
    /// <summary>macOS's thermal pressure level at which a job is stopped. 0 is normal.</summary>
    public int HeatLimit { get; init; } = 2;

    /// <summary>Start nothing while a program whose command line contains one of these is running.</summary>
    public IReadOnlyList<string> WaitForPrograms { get; init; } = [];

    /// <summary>Where Ollama listens on this computer.</summary>
    public int OllamaPort { get; init; } = 11434;

    /// <summary>The same settings with anything out of range put back to something that works.</summary>
    public AgentSettings Valid() => this with
    {
        HeatLimit = Math.Clamp(HeatLimit, 1, 4),
        WaitForPrograms = [.. (WaitForPrograms ?? []).Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()).Distinct()],
        OllamaPort = OllamaPort is > 0 and < 65536 ? OllamaPort : 11434,
    };
}
