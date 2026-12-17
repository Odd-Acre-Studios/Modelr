using System.Reflection;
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
    private readonly IAppSettingsStore _store;
    private readonly IDisposable? _sink;

    /// <param name="post">Runs something on the UI thread.</param>
    public AppHost(IDiagSink sink, IAppSettingsStore store, Func<DiagLog, ISshTools> ssh, Func<ConnectionSettings, ITunnel> open,
        IUpdater updater, TimeProvider time, Action<Action> post, bool devCopy, ResultFiles results, IShell shell)
    {
        Results = results;
        Shell = shell;
        _store = store;
        _sink = sink as IDisposable;
        Post = post;
        DevCopy = devCopy;
        Log = new DiagLog(sink, new LogRedactor());
        Settings = store.Load();
        HideDetails();
        Ssh = ssh(Log);
        Link = new AgentLink(open, Log);
        Updates = new UpdateService(updater, time, Log);
    }

    public static string Version { get; } =
        typeof(AppHost).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";

    public Action<Action> Post { get; }

    public bool DevCopy { get; }

    public DiagLog Log { get; }

    public AppSettings Settings { get; private set; }

    public ISshTools Ssh { get; }

    public AgentLink Link { get; }

    public ResultFiles Results { get; }

    public IShell Shell { get; }

    public UpdateService Updates { get; }

    public static AppHost CreateReal(Action<Action> post, bool devCopy)
    {
        AppPaths paths = AppPaths.ForCurrentUser(devCopy);
        return new AppHost(new FileDiagSink(paths.Logs, "modelr"), new AppSettingsFile(paths.Settings), log => new SshTools(log),
            SshTunnel.Open, new VelopackUpdater(), TimeProvider.System, post, devCopy, new ResultFiles(paths.Results), new WindowsShell());
    }

    public void Start()
    {
        Log.AppStarted(Version, DevCopy);
        Updates.Start();
        Link.Use(Settings.Connection);
    }

    /// <summary>Changes the settings and saves them. Returns why they couldn't be saved, or null.</summary>
    public string? Change(Func<AppSettings, AppSettings> change)
    {
        AppSettings next = change(Settings);
        if (next == Settings)
            return null;
        bool reconnect = next.Connection != Settings.Connection;
        Settings = next;
        HideDetails();
        if (reconnect)
            Link.Use(next.Connection);
        try
        {
            _store.Save(next);
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.SettingsNotSaved(exception.Message);
            return "The settings couldn't be saved: " + exception.Message;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await Link.DisposeAsync().ConfigureAwait(false);
        Updates.OnQuit();
        Updates.Dispose();
        Log.AppStopped();
        _sink?.Dispose();
    }

    /// <summary>Keeps this Mac's details out of the log.</summary>
    private void HideDetails() =>
        Log.Redactor.Hide([Settings.Connection.Address, Settings.Connection.User, Settings.Connection.Alias]);
}
