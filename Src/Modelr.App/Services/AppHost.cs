using System.Reflection;
using Modelr.Client;
using Modelr.Client.Lab;
using Modelr.Client.Prints;
using Modelr.Core.AppUpdates;
using Modelr.Core.Connection;
using Modelr.Core.Diagnostics;
using Modelr.Core.Settings;
using Modelr.Files;
using Modelr.Platform;

namespace Modelr.App.Services;

/// <summary>The app's parts, wired once by hand. Tests pass fakes.</summary>
public sealed class AppHost : IAsyncDisposable
{
    private readonly Action<bool>? _startWithWindows;
    private readonly Action? _addCommand;
    private readonly IDisposable? _sink;

    /// <param name="post">Runs something on the UI thread.</param>
    public AppHost(IDiagSink sink, IAppSettingsStore store, Func<DiagLog, ISshTools> ssh, Func<ConnectionSettings, TimeSpan, ITunnel> open,
        IUpdater updater, TimeProvider time, Action<Action> post, bool devCopy, ResultFiles results, IShell shell,
        Action<bool>? startWithWindows = null, string dataFolder = "", Action? addCommand = null)
    {
        _startWithWindows = startWithWindows;
        _addCommand = addCommand;
        DataFolder = dataFolder;
        Results = results;
        Shell = shell;
        _sink = sink as IDisposable;
        Post = post;
        DevCopy = devCopy;
        Log = new DiagLog(sink, new LogRedactor());
        Preferences = new Preferences(store, Log);
        Preferences.Changed += FollowSettings;
        Ssh = ssh(Log);
        Link = new AgentLink(open, Log);
        Agent = new AgentControl(() => Link.Client, Log);
        Making = new Making(Preferences, results, Log);
        Keeper = new ResultKeeper(Preferences, results, Log);
        string lab = Path.Combine(dataFolder, "lab");
        Lab = new LabSession(new LabRunner(Making, Keeper, Agent, time, Path.Combine(lab, "results")), lab, program => new LabProgram(program));
        Prints = new PrintList(Path.Combine(dataFolder, "prints"), time);
        Updates = new UpdateService(updater, time, Log);
    }

    public static string Version { get; } =
        typeof(AppHost).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";

    public Action<Action> Post { get; }

    public bool DevCopy { get; }

    public DiagLog Log { get; }

    public Preferences Preferences { get; }

    public AppSettings Settings => Preferences.Current;

    public ISshTools Ssh { get; }

    public AgentLink Link { get; }

    public ResultFiles Results { get; }

    /// <summary>What the app can do, shared with the command line: the window only shows it.</summary>
    public AgentControl Agent { get; }

    public Making Making { get; }

    public ResultKeeper Keeper { get; }

    /// <summary>Trying heroes and rules of a game that describes them.</summary>
    public LabSession Lab { get; }

    /// <summary>What to print on the 3D printer, and what was.</summary>
    public PrintList Prints { get; }

    /// <summary>Something went wrong that the person should know about. Shown in the window's message bar.</summary>
    public event Action<string>? Problem;

    public void Report(string problem) => Post(() => Problem?.Invoke(problem));

    public IShell Shell { get; }

    /// <summary>Where the settings and logs are.</summary>
    public string DataFolder { get; }

    /// <summary>Only an installed copy can start with Windows: another would point Windows at a build folder.</summary>
    public bool CanStartWithWindows => _startWithWindows is not null;

    public UpdateService Updates { get; }

    public static AppHost CreateReal(Action<Action> post, bool devCopy)
    {
        AppPaths paths = AppPaths.ForCurrentUser(devCopy);
        var updater = new VelopackUpdater();
        Action<bool>? startWithWindows = updater.IsInstalled && Environment.ProcessPath is { } exe ? on => new AutoStart().Apply(on, exe) : null;
        return new AppHost(new FileDiagSink(paths.Logs, "modelr"), new AppSettingsFile(paths.Settings), log => new SshTools(log),
            SshTunnel.Open, updater, TimeProvider.System, post, devCopy, new ResultFiles(paths.Results), new WindowsShell(), startWithWindows, paths.Root,
            updater.IsInstalled ? () => new CommandPath().Add(CommandPath.FolderIn(AppContext.BaseDirectory)) : null);
    }

    public void Start()
    {
        Log.AppStarted(Version, DevCopy);
        // Every time, so an update that moves the program re-points Windows at it.
        _startWithWindows?.Invoke(Settings.StartWithWindows);
        // Also every time: a new Windows user, or something that rewrote the list, only needs the app opened once.
        _addCommand?.Invoke();
        Updates.Start();
        Link.Use(Settings.Connection);
    }

    /// <summary>Changes the settings and saves them. Returns why they couldn't be saved, or null.</summary>
    public string? Change(Func<AppSettings, AppSettings> change) => Preferences.Change(change);

    public async ValueTask DisposeAsync()
    {
        Lab.Dispose();
        await Link.DisposeAsync().ConfigureAwait(false);
        Updates.OnQuit();
        Updates.Dispose();
        Log.AppStopped();
        _sink?.Dispose();
    }

    private void FollowSettings(AppSettings before)
    {
        if (Settings.StartWithWindows != before.StartWithWindows)
            _startWithWindows?.Invoke(Settings.StartWithWindows);
        if (Settings.Connection != before.Connection)
            Link.Use(Settings.Connection);
    }
}
