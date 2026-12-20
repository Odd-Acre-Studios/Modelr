using Modelr.Core.Connection;

namespace Modelr.Core.Settings;

/// <summary>The app's settings, kept on this PC.</summary>
public sealed record AppSettings
{
    public ConnectionSettings Connection { get; init; } = new();

    /// <summary>Where results are saved on this PC. Empty until chosen: nothing is downloaded until then.</summary>
    public string ResultsFolder { get; init; } = "";

    public WindowPlacement? Window { get; init; }

    public bool StartWithWindows { get; init; }

    /// <summary>The model last chosen for each module, by module id, so it is chosen again next time.</summary>
    public IReadOnlyDictionary<string, string> Models { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// The same settings, the model choices compared by what is in them rather than which list holds them. A new setting
    /// must be added here too.
    /// </summary>
    public bool Equals(AppSettings? other) =>
        other is not null && Connection == other.Connection && ResultsFolder == other.ResultsFolder && Window == other.Window
        && StartWithWindows == other.StartWithWindows
        && Models.Count == other.Models.Count && Models.All(m => other.Models.TryGetValue(m.Key, out string? id) && id == m.Value);

    public override int GetHashCode() => HashCode.Combine(Connection, ResultsFolder, Window, StartWithWindows, Models.Count);

        public AppSettings Valid() => this with
    {
        Connection = Connection ?? new(),
        ResultsFolder = ResultsFolder ?? "",
        Window = WindowPlacementRules.Normalize(Window),
        Models = Models ?? new Dictionary<string, string>(),
    };
}

/// <summary>Where the app's settings live: a file in the app, memory in tests.</summary>
public interface IAppSettingsStore
{
    AppSettings Load();

    void Save(AppSettings settings);
}
