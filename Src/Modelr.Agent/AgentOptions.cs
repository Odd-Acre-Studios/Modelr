using System.Globalization;

namespace Modelr.Agent;

/// <summary>How the agent was started.</summary>
/// <remarks>The release addresses are options so that tests can stand in for GitHub.</remarks>
/// <param name="DataFolder">Everything it keeps: jobs, results, installed tools, settings and logs.</param>
public sealed record AgentOptions(string DataFolder)
{
    public const int DefaultPort = 5280;

    public const string Usage = """
        Usage: modelr-agent --data <folder> [--port <number>] [--install <folder>] [--modules <extra folder>]...
               modelr-agent version
        """;

    /// <summary>Where it is installed, which is what lets it update itself. Null for a copy run from the code.</summary>
    public string? InstallFolder { get; init; }

    public string LatestRelease { get; init; } = "https://api.github.com/repos/Odd-Acre-Studios/Modelr/releases/latest";

    /// <summary>Where a release's files are: {0} is the version, {1} the file.</summary>
    public string ReleaseFiles { get; init; } = "https://github.com/Odd-Acre-Studios/Modelr/releases/download/v{0}/{1}";

    /// <summary>How long a new version has to run before it counts as working.</summary>
    public TimeSpan ConfirmAfter { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>The port on 127.0.0.1; 0 picks a free one.</summary>
    public int Port { get; init; } = DefaultPort;

    /// <summary>Folders to look for modules in, as well as the agent's own.</summary>
    public IReadOnlyList<string> ModuleFolders { get; init; } = [];

    /// <summary>How often to look again while something holds the queue up.</summary>
    public TimeSpan RecheckEvery { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>How often to read the Mac's heat and health when nobody is watching.</summary>
    public TimeSpan HealthEvery { get; init; } = TimeSpan.FromSeconds(5);

    public TimeSpan WatchedHealthEvery { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>How long a module has to stop once its job is canceled.</summary>
    public TimeSpan StopLimit { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>After the job beside another was stopped for heat: how long the Mac has to cool down before the other goes too.</summary>
    public TimeSpan CoolingTime { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>The options, or null if the arguments don't make sense.</summary>
    public static AgentOptions? Parse(IReadOnlyList<string> args)
    {
        string? data = null;
        string? install = null;
        string? releases = null;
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
                case "--install":
                    install = Path.GetFullPath(value);
                    break;
                // For Deploy/test-install.sh: a local folder of releases instead of GitHub.
                case "--releases" when Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) && uri.IsLoopback:
                    releases = value.TrimEnd('/');
                    break;
                case "--modules":
                    modules.Add(Path.GetFullPath(value));
                    break;
                default:
                    return null;
            }
        }
        if (string.IsNullOrWhiteSpace(data))
            return null;
        var options = new AgentOptions(Path.GetFullPath(data)) { Port = port, ModuleFolders = modules, InstallFolder = install };
        return releases is null
            ? options
            : options with { LatestRelease = releases + "/latest.json", ReleaseFiles = releases + "/v{0}/{1}" };
    }
}
