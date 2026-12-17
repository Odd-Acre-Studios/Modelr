using System.Globalization;

namespace Modelr.Agent;

/// <summary>How the agent was started.</summary>
/// <param name="DataFolder">Everything it keeps: jobs, results, installed tools, settings and logs.</param>
public sealed record AgentOptions(string DataFolder)
{
    public const int DefaultPort = 5280;

    public const string Usage = "Usage: modelr-agent --data <folder> [--port <number>] [--modules <extra folder>]...";

    /// <summary>The port on 127.0.0.1; 0 picks a free one.</summary>
    public int Port { get; init; } = DefaultPort;

    /// <summary>Folders to look for modules in, as well as the agent's own.</summary>
    public IReadOnlyList<string> ModuleFolders { get; init; } = [];

    /// <summary>How often to look again while something holds the queue up.</summary>
    public TimeSpan RecheckEvery { get; init; } = TimeSpan.FromSeconds(5);

    public TimeSpan HeatEvery { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>How long a module has to stop once its job is canceled.</summary>
    public TimeSpan StopLimit { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>The options, or null if the arguments don't make sense.</summary>
    public static AgentOptions? Parse(IReadOnlyList<string> args)
    {
        string? data = null;
        int port = DefaultPort;
        List<string> modules = [];
        for (int i = 0; i < args.Count; i += 2)
        {
            if (i + 1 >= args.Count)
                return null;
            string value = args[i + 1];
            switch (args[i])
            {
                case "--data":
                    data = value;
                    break;
                case "--port":
                    if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out port) || port > 65535)
                        return null;
                    break;
                case "--modules":
                    modules.Add(Path.GetFullPath(value));
                    break;
                default:
                    return null;
            }
        }
        return string.IsNullOrWhiteSpace(data)
            ? null
            : new AgentOptions(Path.GetFullPath(data)) { Port = port, ModuleFolders = modules };
    }
}
