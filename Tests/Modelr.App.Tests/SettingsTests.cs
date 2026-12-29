using System.Net;
using System.Net.Sockets;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Modelr.App.ViewModels;
using Modelr.Core.Settings;
using Modelr.Platform;
using Modelr.TestSupport;

namespace Modelr.App.Tests;

public sealed class SettingsTests
{
    [Fact]
    public Task TheWindowComesBackWhereItWasAtTheSizeItWas() => TestApp.Run(async () =>
    {
        var store = new MemoryStore();
        await using (UiHarness first = UiHarness.Start(store: store))
        {
            first.Window.Position = new PixelPoint(140, 90);
            first.Window.Width = 980;
            first.Window.Height = 700;
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        }
        store.Saved.Window.Should().BeEquivalentTo(new WindowPlacement(140, 90, 980, 700));

        await using UiHarness again = UiHarness.Start(store: store);
        (again.Window.Position, again.Window.Width, again.Window.Height).Should().Be((new PixelPoint(140, 90), 980d, 700d));
    });

    /// <summary>An update ends the app without closing its window, so it has to be saved by then.</summary>
    [Fact]
    public Task AMaximizedWindowComesBackMaximizedThoughItWasNeverClosed() => TestApp.Run(async () =>
    {
        var normal = new WindowPlacement(140, 90, 980, 700);
        var store = new MemoryStore { Saved = new AppSettings { Window = normal } };
        await using UiHarness ui = UiHarness.Start(store: store);
        // Windows can tell the size of a maximized window before it says that it is one.
        (ui.Window.Width, ui.Window.Height) = (1900, 1000);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        ui.Window.WindowState = WindowState.Maximized;
        await ui.UntilAsync(() => store.Saved.Window is { Maximized: true }, "it is saved while it is open");
        store.Saved.Window.Should().Be(normal with { Maximized = true }, "its normal size is still the one before");

        await using (UiHarness updated = UiHarness.Start(store: new MemoryStore { Saved = store.Saved }))
        {
            updated.Window.WindowState.Should().Be(WindowState.Maximized);
            updated.Window.WindowState = WindowState.Minimized;
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            updated.Window.Close();
            updated.Store.Saved.Window.Should().Be(normal with { Maximized = true }, "minimized is only for now");
        }

        ui.Window.WindowState = WindowState.Normal;
        await ui.UntilAsync(() => store.Saved.Window is { Maximized: false }, "it is normal again");
    });

    [Fact]
    public Task StartWithWindowsIsSetFromHere() => TestApp.Run(async () =>
    {
        await using UiHarness ui = UiHarness.Start();
        ui.Click("SettingsTab");
        ui.Click("StartWithWindowsBox");
        (ui.Store.Saved.StartWithWindows, UiHarness.StartsWithWindows).Should().Be((true, true));
        ui.Click("StartWithWindowsBox");
        (ui.Store.Saved.StartWithWindows, UiHarness.StartsWithWindows).Should().Be((false, false));
    });

    [Fact]
    public Task TheLogAndSettingsFoldersOpenFromHere() => TestApp.Run(async () =>
    {
        await using UiHarness ui = UiHarness.Start();
        ui.Click("SettingsTab");
        ui.Click("OpenLogsButton");
        ui.Click("OpenSettingsFolderButton");
        ui.Shell.Opened.Should().HaveCount(2).And.OnlyContain(o => o.StartsWith("open ", StringComparison.Ordinal));
        ui.Shell.Opened[0].Should().EndWith("logs");
    });

    [Fact]
    public Task TheDownloadLimitIsSavedOnTheMac() => TestApp.Run(async () =>
    {
        await using LocalAgent agent = await LocalAgent.StartAsync();
        await using UiHarness ui = UiHarness.Start(new AppSettings { Connection = UiHarness.Details }, agent);
        ui.Click("SettingsTab");
        await ui.UntilAsync(() => ui.Named<TextBox>("DownloadLimitBox").Text == "800", "it shows the Mac's setting");
        ui.Type("DownloadLimitBox", "250");
        ui.Click("SaveDownloadLimitButton");
        await ui.UntilAsync(() => agent.Client().SettingsAsync(CancellationToken.None).Result.DownloadLimitMbps == 250, "the Mac has it");

        ui.Type("DownloadLimitBox", "fast");
        ui.Click("SaveDownloadLimitButton");
        ui.Text("ProblemText").Should().Contain("whole number");
        ui.Click("DismissProblemButton");
        ui.Named<Control>("ProblemBar").IsEffectivelyVisible.Should().BeFalse();
    });

    /// <summary>
    /// An agent from before a feature: it doesn't know the request. The app says to update it, and carries on (Matt,
    /// 2026-12-17: saving a token to an older agent crashed the app).
    /// </summary>
    [Fact]
    public Task AnOlderAgentThatDoesntKnowARequestGetsAMessageNotACrash() => TestApp.Run(async () =>
    {
        using var old = new OldAgent();
        await using UiHarness ui = UiHarness.Start(new AppSettings { Connection = UiHarness.Details }, agentPort: old.Port);
        await ui.UntilAsync(() => ui.Text("LinkText") == "Connected to the Mac", "it connects");
        ui.Click("SettingsTab");

        ui.Type("TokenBox", "hf_notarealtoken");
        ui.Click("SaveTokenButton");
        await ui.UntilAsync(() => ui.Text("ProblemText") == AgentException.TooOld, "it says to update the agent");
        ui.Click("DismissProblemButton");

        ui.Type("DownloadLimitBox", "100");
        ui.Click("SaveDownloadLimitButton");
        await ui.UntilAsync(() => ui.Text("ProblemText") == AgentException.TooOld, "the same for any request it doesn't know");
        ui.Text("LinkText").Should().Be("Connected to the Mac", "still connected, and still running");
    });

    /// <summary>Just enough of an agent from before secrets and settings: anything newer it answers with 404.</summary>
    private sealed class OldAgent : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();

        public OldAgent()
        {
            _listener.Start();
            _ = AcceptAsync();
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public void Dispose()
        {
            _stop.Cancel();
            _listener.Stop();
        }

        private async Task AcceptAsync()
        {
            while (!_stop.IsCancellationRequested)
            {
                try
                {
                    _ = AnswerAsync(await _listener.AcceptTcpClientAsync(_stop.Token));
                }
                catch (Exception exception) when (exception is OperationCanceledException or SocketException or ObjectDisposedException)
                {
                    return;
                }
            }
        }

        private async Task AnswerAsync(TcpClient client)
        {
            using (client)
            {
                var reader = new StreamReader(client.GetStream());
                Stream stream = client.GetStream();
                try
                {
                    while (await reader.ReadLineAsync(_stop.Token) is { } request)
                    {
                        int length = 0;
                        while (await reader.ReadLineAsync(_stop.Token) is { Length: > 0 } header)
                        {
                            if (header.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                                length = int.Parse(header[15..].Trim(), System.Globalization.CultureInfo.InvariantCulture);
                        }
                        char[] body = new char[length];
                        if (length > 0)
                            await reader.ReadBlockAsync(body, _stop.Token);
                        string path = request.Split(' ')[1];
                        if (path == "/events")
                        {
                            await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\n\r\n"), _stop.Token);
                            while (!_stop.IsCancellationRequested)
                            {
                                await stream.WriteAsync(Encoding.ASCII.GetBytes("data: {\"queue\":{\"paused\":false}}\n\n"), _stop.Token);
                                await Task.Delay(500, _stop.Token);
                            }
                            return;
                        }
                        string? answer = path switch
                        {
                            "/update" => """{"current":"0.4.0","state":"idle","available":false}""",
                            "/status" => """{"update":{"current":"0.4.0","state":"idle","available":false},"queue":{"paused":false},"heat":0,"heatLimit":2,"freeDiskBytes":1,"languageModels":[]}""",
                            "/health" or "/modules" => "[]",
                            "/jobs" => """{"queued":[],"finished":[]}""",
                            _ => null,
                        };
                        string reply = answer is null
                            ? "HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\n\r\n"
                            : $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {Encoding.UTF8.GetByteCount(answer)}\r\n\r\n{answer}";
                        await stream.WriteAsync(Encoding.UTF8.GetBytes(reply), _stop.Token);
                    }
                }
                catch (Exception exception) when (exception is IOException or OperationCanceledException or ObjectDisposedException)
                {
                    // The app hung up, or the test is over.
                }
            }
        }
    }
}
