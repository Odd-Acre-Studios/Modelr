using Modelr.Core.Connection;

namespace Modelr.Core.Settings;

/// <summary>The app's settings, kept on this PC.</summary>
public sealed record AppSettings
{
    public ConnectionSettings Connection { get; init; } = new();

    /// <summary>Where results are saved on this PC. Empty until chosen: nothing is downloaded until then.</summary>
    public string ResultsFolder { get; init; } = "";

    public WindowPlacement? Window { get; init; }

    /// <summary>Whether the window comes back where it was, at the size it was.</summary>
    public bool RememberWindow { get; init; } = true;

    public bool StartWithWindows { get; init; }

    public AppSettings Valid() => this with { Connection = Connection ?? new(), ResultsFolder = ResultsFolder ?? "", Window = WindowPlacementRules.Normalize(Window) };
}

/// <summary>Where the app's settings live: a file in the app, memory in tests.</summary>
public interface IAppSettingsStore
{
    AppSettings Load();

    void Save(AppSettings settings);
}
