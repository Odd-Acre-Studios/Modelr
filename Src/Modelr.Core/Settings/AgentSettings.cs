namespace Modelr.Core.Settings;

/// <summary>The agent's settings, kept on the Mac and changed in the app.</summary>
public sealed record AgentSettings
{
    /// <summary>macOS's thermal pressure level at which a job is stopped. 0 is normal.</summary>
    public int HeatLimit { get; init; } = 2;

    /// <summary>Start nothing while a program whose command line contains one of these is running.</summary>
    public IReadOnlyList<string> WaitForPrograms { get; init; } = [];

    /// <summary>
    /// The folder the old script installed tools into, from the home folder. What is already there is used, not installed
    /// again. Its name is the script's own default, not anything about this Mac.
    /// </summary>
    public string EarlierInstall { get; init; } = "ai-studio";

    /// <summary>
    /// The most all downloads on the Mac that Modelr starts may use together, in megabits a second, or 0 for no limit. A
    /// download at full speed can crowd out everything else on the network.
    /// </summary>
    public int DownloadLimitMbps { get; init; } = 800;

    /// <summary>Where Ollama listens on this computer.</summary>
    public int OllamaPort { get; init; } = 11434;

    /// <summary>The same settings with anything out of range put back to something that works.</summary>
    public AgentSettings Valid() => this with
    {
        HeatLimit = Math.Clamp(HeatLimit, 1, 4),
        WaitForPrograms = [.. (WaitForPrograms ?? []).Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()).Distinct()],
        OllamaPort = OllamaPort is > 0 and < 65536 ? OllamaPort : 11434,
        DownloadLimitMbps = Math.Clamp(DownloadLimitMbps, 0, 100_000),
        EarlierInstall = string.IsNullOrWhiteSpace(EarlierInstall) || EarlierInstall.Contains("..", StringComparison.Ordinal) ? "ai-studio" : EarlierInstall.Trim(),
    };
}
