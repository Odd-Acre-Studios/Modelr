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

    /// <summary>The folder on this PC last chosen for each module's results, by module id. None: the results folder.</summary>
    public IReadOnlyDictionary<string, string> SaveTo { get; init; } = new Dictionary<string, string>();

    /// <summary>What suits this clay and printer, for making molds.</summary>
    public MoldPreferences Molds { get; init; } = new();

    /// <summary>
    /// The same settings, the choices for each module compared by what is in them rather than which list holds them. A new setting
    /// must be added here too.
    /// </summary>
    public bool Equals(AppSettings? other) =>
        other is not null && Connection == other.Connection && ResultsFolder == other.ResultsFolder && Window == other.Window
        && StartWithWindows == other.StartWithWindows && Molds == other.Molds
        && Same(Models, other.Models) && Same(SaveTo, other.SaveTo);

    public override int GetHashCode() => HashCode.Combine(Connection, ResultsFolder, Window, StartWithWindows, Molds, Models.Count, SaveTo.Count);

    private static bool Same(IReadOnlyDictionary<string, string> one, IReadOnlyDictionary<string, string> other) =>
        one.Count == other.Count && one.All(p => other.TryGetValue(p.Key, out string? value) && value == p.Value);

        public AppSettings Valid() => this with
    {
        Connection = Connection ?? new(),
        ResultsFolder = ResultsFolder ?? "",
        Window = WindowPlacementRules.Normalize(Window),
        Molds = (Molds ?? new()) with { Bed = Molds?.Bed ?? new() },
        Models = Models ?? new Dictionary<string, string>(),
        SaveTo = SaveTo ?? new Dictionary<string, string>(),
    };
}

/// <summary>Where the app's settings live: a file in the app, memory in tests.</summary>
public interface IAppSettingsStore
{
    AppSettings Load();

    void Save(AppSettings settings);

    /// <summary>The settings as another program has saved them since they were last read or saved here, or null if none has.</summary>
    AppSettings? ChangedElsewhere() => null;

    /// <summary>Keeps other programs from changing them until it is let go, so neither loses what the other changed.</summary>
    IDisposable? Hold() => null;
}
