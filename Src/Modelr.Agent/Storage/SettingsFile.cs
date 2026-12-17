using System.Text.Json;
using Modelr.Core.Api;
using Modelr.Core.Diagnostics;
using Modelr.Core.Settings;
using Modelr.Files;

namespace Modelr.Agent.Storage;

/// <summary>The agent's settings.</summary>
public sealed class SettingsFile
{
    private static readonly JsonSerializerOptions Json = new(ApiJson.Options) { WriteIndented = true };

    private readonly Lock _gate = new();
    private readonly string _path;
    private volatile AgentSettings _current;

    public SettingsFile(string path, DiagLog log)
    {
        _path = path;
        _current = Load(path, log);
    }

    public AgentSettings Current => _current;

    public AgentSettings Save(AgentSettings settings)
    {
        AgentSettings valid = settings.Valid();
        lock (_gate)
        {
            WholeFile.Write(_path, JsonSerializer.Serialize(valid, Json));
            _current = valid;
        }
        return valid;
    }

    private static AgentSettings Load(string path, DiagLog log)
    {
        if (!File.Exists(path))
            return new AgentSettings();
        try
        {
            return (JsonSerializer.Deserialize<AgentSettings>(File.ReadAllText(path), Json) ?? new AgentSettings()).Valid();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            log.SettingsUnreadable(exception.Message);
            return new AgentSettings();
        }
    }
}
