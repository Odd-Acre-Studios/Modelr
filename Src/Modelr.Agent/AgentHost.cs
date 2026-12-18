using System.Net;
using System.Reflection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Modelr.Agent.Diagnostics;
using Modelr.Agent.Health;
using Modelr.Agent.Jobs;
using Modelr.Agent.Mac;
using Modelr.Agent.Modules;
using Modelr.Agent.Network;
using Modelr.Agent.Programs;
using Modelr.Agent.Storage;
using Modelr.Agent.Updates;
using Modelr.Core.Api;
using Modelr.Core.Diagnostics;

namespace Modelr.Agent;

/// <summary>The agent's parts, wired once by hand. Tests pass a fake computer.</summary>
public sealed class AgentHost : IAsyncDisposable
{
    private readonly WebApplication _web;

    public AgentHost(AgentOptions options, IDiagSink sink, IMachine machine, Func<SettingsFile, ILanguageModels> languageModels)
    {
        var redactor = new LogRedactor();
        Log = new DiagLog(sink, redactor);
        Folders = new AgentFolders(options.DataFolder);
        Settings = new SettingsFile(Path.Combine(options.DataFolder, "settings.json"), Log);
        Store = new JobStore(Path.Combine(options.DataFolder, "jobs.db"), TimeProvider.System);
        Machine = machine;
        LanguageModels = languageModels(Settings);
        Events = new EventHub();
        Proxy = new LimitedProxy(Log);
        var programs = new ProgramRunner(Log, () => Proxy.Environment);
        Modules = ModuleCatalog.Load([AppContext.BaseDirectory, .. options.ModuleFolders], Log);
        Secrets = new SecretStore(Path.Combine(options.DataFolder, "secrets"));
        Engine = new JobEngine(Store, Modules, Folders, Settings, programs, machine, LanguageModels, Events, Log, redactor, options, Secrets);
        Checks = new ModuleChecks(Folders, programs, Engine.EarlierInstall);
        Health = new HealthMonitor(machine, Folders, Engine, Events, Log, options);
        var http = new HttpClient();
        http.DefaultRequestHeaders.UserAgent.ParseAdd("modelr-agent"); // GitHub wants a name, and gets nothing else
        Updates = new Updater(http, options.InstallFolder is { } folder ? new InstallFolder(folder) : null, Engine, Log, Version, options);
        _web = BuildWeb(options);
    }

    /// <summary>The agent's version, as Directory.Build.props set it.</summary>
    public static string Version { get; } =
        typeof(AgentHost).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";

    public DiagLog Log { get; }

    public AgentFolders Folders { get; }

    public SettingsFile Settings { get; }

    public JobStore Store { get; }

    public IMachine Machine { get; }

    public ILanguageModels LanguageModels { get; }

    public EventHub Events { get; }

    public ModuleCatalog Modules { get; }

    public ModuleChecks Checks { get; }

    public JobEngine Engine { get; }

    public SecretStore Secrets { get; }

    /// <summary>The way out for every program it starts, under the download limit.</summary>
    public LimitedProxy Proxy { get; }

    public HealthMonitor Health { get; }

    public Updater Updates { get; }

    /// <summary>Where it is listening, once started.</summary>
    public IReadOnlyCollection<string> Addresses =>
        [.. _web.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses];

    public int Port => new Uri(Addresses.First()).Port;

    public static AgentHost CreateReal(AgentOptions options, IDiagSink sink) =>
        new(options, sink, new Machine(), settings => new Ollama(new HttpClient(), () => settings.Current.OllamaPort));

    public async Task StartAsync()
    {
        // Listening first: if another agent has the port, this one stops here and leaves that one's job alone.
        await _web.StartAsync().ConfigureAwait(false);
        Proxy.Start();
        ApplyLimit();
        foreach (string left in Directory.EnumerateDirectories(Folders.Work))
            Directory.Delete(left, recursive: true);
        Engine.Start();
        Health.Start();
        Updates.Start();
        Log.AgentStarted(Version, Port);
    }

    public async ValueTask DisposeAsync()
    {
        Events.Close();
        await _web.StopAsync().ConfigureAwait(false);
        await Updates.DisposeAsync().ConfigureAwait(false);
        await Health.DisposeAsync().ConfigureAwait(false);
        await Engine.DisposeAsync().ConfigureAwait(false);
        await _web.DisposeAsync().ConfigureAwait(false);
        await Proxy.DisposeAsync().ConfigureAwait(false);
        Store.Dispose();
        Log.AgentStopped();
    }

    /// <summary>The download limit, from the settings, for every download on the Mac at once.</summary>
    internal void ApplyLimit() => Kit.Bandwidth.BytesPerSecond = Settings.Current.DownloadLimitMbps * 125_000L;

    private WebApplication BuildWeb(AgentOptions options)
    {
        // The empty builder reads no settings files or environment, so nothing can add another address to listen on.
        WebApplicationBuilder builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.Logging.AddProvider(new FrameworkLog(Log));
        builder.Services.AddRoutingCore();
        builder.Services.ConfigureHttpJsonOptions(json => ApiJson.Apply(json.SerializerOptions));
        builder.WebHost.UseKestrelCore().ConfigureKestrel(kestrel =>
        {
            kestrel.AddServerHeader = false;
            kestrel.Listen(IPAddress.Loopback, options.Port);
        });
        WebApplication web = builder.Build();
        AgentApi.Map(web, this);
        return web;
    }
}
