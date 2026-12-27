using System.Text.Json;
using Modelr.Core.Api;
using Modelr.Core.Settings;
using Modelr.Files;

namespace Modelr.Client;

/// <summary>
/// Where Modelr keeps its settings and logs, for the app and the command line alike: <c>%APPDATA%\Modelr\App</c>, or <c>\Dev</c> for a copy run from the code.
/// Never <c>%LOCALAPPDATA%\Modelr</c>: that is Velopack's, which deletes it on uninstall.
/// </summary>
public sealed class AppPaths(string root)
{
    public static AppPaths ForCurrentUser(bool dev) =>
        new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Modelr", dev ? "Dev" : "App"));

    public string Root { get; } = root;

    public string Settings { get; } = Path.Combine(root, "settings.json");

    public string Logs { get; } = Path.Combine(root, "logs");

    /// <summary>Which results have been saved to this PC, and where.</summary>
    public string Results { get; } = Path.Combine(root, "results.json");
}

public sealed class AppSettingsFile(string path) : IAppSettingsStore
{
    private static readonly JsonSerializerOptions Json = new(ApiJson.Options) { WriteIndented = true };

    /// <summary>What the file held when last read or written here.</summary>
    private string? _known;

    /// <summary>The saved settings. A file that can't be read is set aside, not lost, and the app starts afresh.</summary>
    public AppSettings Load()
    {
        if (!File.Exists(path))
            return new AppSettings();
        try
        {
            return Read(_known = File.ReadAllText(path));
        }
        catch (JsonException)
        {
            File.Move(path, path + ".unreadable", overwrite: true);
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        string text = JsonSerializer.Serialize(settings, Json);
        WholeFile.Write(path, text);
        _known = text;
    }

    public AppSettings? ChangedElsewhere()
    {
        try
        {
            if (!File.Exists(path) || File.ReadAllText(path) is not { } text || text == _known)
                return null;
            AppSettings settings = Read(text);
            _known = text;
            return settings;
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return null; // nothing usable: what is known here stands
        }
    }

    public IDisposable Hold() => FileLock.Take(path + ".lock");

    private static AppSettings Read(string text) => (JsonSerializer.Deserialize<AppSettings>(text, Json) ?? new AppSettings()).Valid();
}
