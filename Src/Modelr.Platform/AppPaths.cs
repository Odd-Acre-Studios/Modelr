using System.Text.Json;
using Modelr.Core.Api;
using Modelr.Core.Settings;
using Modelr.Files;

namespace Modelr.Platform;

/// <summary>
/// Where the app keeps its settings and logs: <c>%APPDATA%\Modelr\App</c>, or <c>\Dev</c> for a copy run from the code.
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

    /// <summary>The saved settings. A file that can't be read is set aside, not lost, and the app starts afresh.</summary>
    public AppSettings Load()
    {
        if (!File.Exists(path))
            return new AppSettings();
        try
        {
            return (JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Json) ?? new AppSettings()).Valid();
        }
        catch (JsonException)
        {
            File.Move(path, path + ".unreadable", overwrite: true);
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings) => WholeFile.Write(path, JsonSerializer.Serialize(settings, Json));
}
