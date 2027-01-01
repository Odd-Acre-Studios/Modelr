using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Modelr.App.Services;
using Modelr.App.ViewModels;
using Modelr.App.Views;
using Modelr.Core.AppUpdates;
using Modelr.Core.Connection;
using Modelr.Core.Diagnostics;
using Modelr.Core.Settings;
using Modelr.Platform;
using Modelr.TestSupport;

namespace Modelr.App.Tests;

/// <summary>The real app's styles on Avalonia's headless platform, with real drawing.</summary>
public static class TestApp
{
    private static readonly Lazy<HeadlessUnitTestSession> Session = new(() => HeadlessUnitTestSession.StartNew(typeof(TestApp)));

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia()
        .WithInterFont()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    public static Task Run(Func<Task> test) => Session.Value.Dispatch(async () =>
    {
        await test();
        return true;
    }, TestContext.Current.CancellationToken);
}

/// <summary>The real window, used as a person would: real clicks and typing. ssh is a fake; the agent is the real one.</summary>
internal sealed class UiHarness : IAsyncDisposable
{
    private UiHarness(AppHost host, MainWindow window, FakeSsh ssh, MemoryStore store, MemorySink sink)
    {
        Host = host;
        Window = window;
        Ssh = ssh;
        Store = store;
        Sink = sink;
    }

    public AppHost Host { get; }

    public MainWindow Window { get; }

    public FakeSsh Ssh { get; }

    public MemoryStore Store { get; }

    public MemorySink Sink { get; }

    /// <summary>Where a harness keeps its own files: nowhere it would leave anything behind.</summary>
    private static string Scratch { get; } = Path.Combine(Path.GetTempPath(), "Modelr.Tests", "ui-" + Environment.ProcessId);

    public static ConnectionSettings Details { get; } = new()
    {
        Address = "192.0.2.10", User = "someone", Alias = "my-mac", SshProgram = @"C:\ssh\ssh.exe", SshConfig = @"C:\ssh\config",
    };

    public static UiHarness Start(AppSettings? saved = null, LocalAgent? agent = null, FakeUpdater? updater = null, int? agentPort = null,
        MemoryStore? store = null)
    {
        var ssh = new FakeSsh();
        store ??= new MemoryStore { Saved = saved ?? new AppSettings() };
        var sink = new MemorySink();
        // This test's own window thread, found now: looked up later, from another thread, it could be claimed by that one.
        Dispatcher thread = Dispatcher.UIThread;
        var host = new AppHost(sink, store, _ => ssh, (_, _) => agentPort is { } port ? new DirectTunnel(port) : agent is null ? Refused() : new DirectTunnel(agent.Port),
            updater ?? new FakeUpdater(), TimeProvider.System, action => thread.Post(action), devCopy: true,
            new ResultFiles(Path.Combine(Scratch, "results.json")), new FakeShell(), on => StartsWithWindows = on, Scratch);
        var window = new MainWindow(host) { DataContext = new MainWindowViewModel(host) };
        // Here a tooltip is drawn inside the window, under the pointer. On a slow computer one opens in the middle of a click and
        // takes it. On a real screen it is beside the pointer, in a window of its own.
        ToolTip.SetServiceEnabled(window, false);
        window.Show();
        host.Start();
        Dispatcher.UIThread.RunJobs();
        return new UiHarness(host, window, ssh, store, sink);
    }

    /// <summary>By its name, or for a module's own inputs, by their id.</summary>
    public T Named<T>(string name) where T : Control =>
        // Of several with one name, such as a button each input has, the first that shows.
        Window.GetVisualDescendants().OfType<T>().Where(c => c.Name == name || AutomationProperties.GetAutomationId(c) == name)
            .OrderByDescending(c => c.IsEffectivelyVisible).FirstOrDefault()
        ?? throw new InvalidOperationException("Not shown: " + name);

    public FakeShell Shell => (FakeShell)Host.Shell;

    /// <summary>What Start with Windows was last set to, as Windows would have been told.</summary>
    public static bool? StartsWithWindows { get; private set; }

    /// <summary>Several lines, with Enter between them, as a person types them.</summary>
    public void TypeLines(string name, params string[] lines)
    {
        Type(name, lines[0]);
        foreach (string line in lines.Skip(1))
        {
            Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Window.KeyTextInput(line);
        }
        Dispatcher.UIThread.RunJobs();
    }

    public string Text(string name) => Named<TextBlock>(name).Text ?? "";

    /// <summary>A real click, where the control really is. One that is covered, hidden or off the window fails.</summary>
    public void Click(string name) => Click(Named<Control>(name));

    public void Click(Control control)
    {
        string name = control.Name ?? control.GetType().Name;
        control.IsEffectivelyVisible.Should().BeTrue(name + " should be visible");
        control.BringIntoView();
        Point at = default;
        List<Visual> hit = [];
        // As a person would, waits to see it where it is going to click. Something on top of it would take the click instead.
        for (int drawn = 0; drawn < 20 && !hit.Contains(control); drawn++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            at = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), Root(control))!.Value;
            hit = [.. (Root(control).InputHitTest(at) as Visual)?.GetSelfAndVisualAncestors() ?? []];
        }
        hit.Contains(control).Should().BeTrue("{0} at {1} should be under the pointer, but this is: {2}", name, at,
            string.Join(" in ", hit.Take(6).Select(v => v.GetType().Name + " " + v.Name)));
        // On the window, or on a menu's own popup, which is a little window of its own.
        Root(control).MouseMove(at);
        Root(control).MouseDown(at, MouseButton.Left);
        Root(control).MouseUp(at, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>
    /// A click once the button can be: one that asks the Mac is off until its answer is back, which on a slow computer can be
    /// after the result it asked for is already here.
    /// </summary>
    public async Task ClickWhenReadyAsync(string name)
    {
        await UntilAsync(() => Named<Control>(name).IsEffectivelyEnabled, name + " can be clicked");
        Click(name);
    }

    private static TopLevel Root(Control control) => TopLevel.GetTopLevel(control) ?? throw new InvalidOperationException("It isn't showing.");

    public void Type(string name, string text)
    {
        Click(name);
        Window.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
        Window.KeyTextInput(text);
        Dispatcher.UIThread.RunJobs();
    }

    public async Task UntilAsync(Func<bool> condition, string what, int seconds = 20)
    {
        DateTime until = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > until)
                throw new TimeoutException($"Waited too long until {what}. {Situation()}");
            await Task.Delay(20);
            Dispatcher.UIThread.RunJobs();
        }
    }

    /// <summary>How things stood when a wait ran out: a failure on another computer can't be looked at any other way.</summary>
    private string Situation()
    {
        var window = (MainWindowViewModel)Window.DataContext!;
        string agent = "not asked";
        try
        {
            if (Host.Link.Client is { } client)
            {
                Core.Api.JobsView jobs = Task.Run(() => client.JobsAsync(CancellationToken.None)).WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
                agent = $"{(jobs.Running is null ? 0 : 1)} running, {jobs.Queued.Count} queued, finished: {string.Join(", ", jobs.Finished.Select(j => $"{j.Job.State} with {j.Results.Count}"))}";
            }
        }
        catch (Exception exception)
        {
            agent = exception.Message; // whatever it is, it is part of the answer
        }
        return $"""
            Link: {window.Link}, {window.Make.Modules.Count} modules. Problem: '{window.ProblemText}'. Make says '{window.Make.Message}'.
            The window has {(window.Queue.Running is null ? 0 : 1)} running, {window.Queue.Waiting.Count} waiting, {window.Queue.Finished.Count} finished, and {window.Results.Results.Count} results, {window.Results.Results.Count(r => r.IsSaved)} saved. Results says '{window.Results.Message}'.
            The agent has {agent}.
            The log ends:
            {string.Join("\n", Sink.Text.Split('\n').TakeLast(15))}
            """;
    }

    /// <summary>Saves a picture of the window when MODELR_SCREENSHOTS names a folder.</summary>
    public void Picture(string name)
    {
        if (Environment.GetEnvironmentVariable("MODELR_SCREENSHOTS") is { Length: > 0 } folder)
            Window.CaptureRenderedFrame()!.Save(Path.Combine(folder, name + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }

    public async ValueTask DisposeAsync()
    {
        Window.Close();
        ((MainWindowViewModel)Window.DataContext!).Results.Dispose(); // stops watching its folder
        await Task.Run(async () => await Host.DisposeAsync());
        await TestFolder.DeleteAsync(Scratch);
    }

    private static DirectTunnel Refused()
    {
        var tunnel = new DirectTunnel(1);
        tunnel.Break(SshText.Explain("Permission denied (publickey)."));
        return tunnel;
    }
}

/// <summary>The app's own updates: not an installed copy unless a test offers it a version.</summary>
internal sealed class FakeUpdater : IUpdater
{
    public string? Offered { get; init; }

    public bool Restarted { get; private set; }

    public bool IsInstalled => Offered is not null;

    public Task<string?> CheckAsync(CancellationToken cancellationToken) => Task.FromResult(Offered);

    public Task DownloadAsync(Action<int> progress, CancellationToken cancellationToken) => Task.CompletedTask;

    public void ApplyAndRestart() => Restarted = true;

    public void ApplyOnExit()
    {
    }
}

internal sealed class FakeShell : IShell
{
    public List<string> Opened { get; } = [];

    public void Open(string path) => Opened.Add("open " + path);

    public void ShowInFolder(string path) => Opened.Add("show " + path);

    public bool HasBambuStudio { get; set; } = true;

    public bool OpenInBambuStudio(string path)
    {
        if (HasBambuStudio)
            Opened.Add("studio " + path);
        return HasBambuStudio;
    }
}

internal sealed class FakeSsh : ISshTools
{
    /// <summary>What the config file would hold.</summary>
    public string Config { get; set; } = "Host other\n";

    public string? TestProblem { get; set; }

    public List<string> Done { get; } = [];

    public IReadOnlyList<SshChoice> Find() =>
        [new("Windows", @"C:\ssh\ssh.exe", @"C:\ssh\config"), new("MSYS2", @"C:\msys\ssh.exe", @"C:\msys\config")];

    public SshConfigChange PlanAlias(ConnectionSettings settings) => SshConfigEditor.Plan(Config, settings);

    public void WriteAlias(ConnectionSettings settings, SshConfigChange change)
    {
        Config = change.Text;
        Done.Add("alias");
    }

    public Task<string?> TestAsync(ConnectionSettings settings, CancellationToken cancellationToken) => Task.FromResult(TestProblem);

    public Task<string?> CreateKeyAsync(ConnectionSettings settings, CancellationToken cancellationToken) => Note("key " + settings.KeyFile);

    public string? OpenTerminal(ConnectionSettings settings) => Note("terminal " + settings.Alias).Result;

    public string? InstallAgent(ConnectionSettings settings) => Note("install").Result;

    private Task<string?> Note(string what)
    {
        Done.Add(what);
        return Task.FromResult<string?>(null);
    }
}

internal sealed class MemoryStore : IAppSettingsStore
{
    public AppSettings Saved { get; set; } = new();

    public AppSettings Load() => Saved;

    public void Save(AppSettings settings) => Saved = settings;
}

internal sealed class MemorySink : IDiagSink
{
    private readonly List<string> _lines = [];

    public string Text
    {
        get
        {
            lock (_lines)
                return string.Join('\n', _lines);
        }
    }

    public void Write(DiagLevel level, string scope, string message)
    {
        lock (_lines)
            _lines.Add($"[{level}] {scope}: {message}");
    }
}
