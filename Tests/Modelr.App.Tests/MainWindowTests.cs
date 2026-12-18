using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Modelr.App.ViewModels;
using Modelr.App.Views;
using Modelr.Core.Settings;
using Modelr.TestSupport;

namespace Modelr.App.Tests;

public sealed class MainWindowTests
{
    [Fact]
    public Task AFirstRunOpensOnSettingsAndSaysWhatIsMissing() => TestApp.Run(async () =>
    {
        await using UiHarness ui = UiHarness.Start();
        ui.Named<TabControl>("Tabs").SelectedIndex.Should().Be(MainWindowViewModel.SettingsTab);
        ui.Text("LinkText").Should().Be("Not set up yet");
        ui.Named<TextBox>("AddressBox").Text.Should().BeEmpty("no real address is ever filled in");

        ui.Click("SaveButton");

        ui.Text("AddressProblem").Should().Contain("IP address");
        ui.Text("UserProblem").Should().NotBeEmpty();
        ui.Store.Saved.Connection.Address.Should().BeEmpty("nothing is saved until it is right");
        ui.Picture("first-run");
    });

    [Fact]
    public Task TypedDetailsAreSavedAndTheAliasIsShownBeforeItIsAdded() => TestApp.Run(async () =>
    {
        await using UiHarness ui = UiHarness.Start();
        ui.Type("AddressBox", "192.0.2.10");
        ui.Type("UserBox", "someone");
        ui.Type("AliasBox", "my-mac");
        ui.Click("AliasButton");

        ui.Store.Saved.Connection.Should().Be(UiHarness.Details);
        ui.Named<SelectableTextBlock>("AliasText").Text.Should().Contain("Host my-mac").And.Contain("HostName 192.0.2.10");
        ui.Ssh.Done.Should().BeEmpty("it only shows it so far");
        ui.Picture("alias");

        ui.Click("CancelAliasButton");
        ui.Ssh.Config.Should().Be("Host other\n");
        ui.Click("AliasButton");
        ui.Click("AddAliasButton");
        ui.Ssh.Config.Should().StartWith("Host other\n").And.Contain("Host my-mac");
        ui.Text("Message").Should().Contain("ssh my-mac");
    });

    [Fact]
    public Task AKeyIsMadeOnlyOnceTheAliasKnowsAboutIt() => TestApp.Run(async () =>
    {
        await using UiHarness ui = UiHarness.Start(new AppSettings { Connection = UiHarness.Details });
        ui.Click("SettingsTab");
        ui.Click("KeyButton");
        ui.Ssh.Done.Should().BeEmpty();
        ui.Named<SelectableTextBlock>("AliasText").Text.Should().Contain("IdentityFile \"C:/ssh/modelr_ed25519\"");

        ui.Click("AddAliasButton");
        ui.Click("KeyButton");
        ui.Ssh.Done.Should().Equal("alias", @"key C:\ssh\modelr_ed25519");
    });

    [Fact]
    public Task TheOtherButtonsDoWhatTheySay() => TestApp.Run(async () =>
    {
        await using UiHarness ui = UiHarness.Start(new AppSettings { Connection = UiHarness.Details });
        ui.Click("SettingsTab");
        ui.Click("TerminalButton");
        ui.Click("InstallButton");
        ui.Ssh.Done.Should().Equal("terminal my-mac", "install");

        ui.Ssh.TestProblem = "The Mac didn't answer.";
        ui.Click("TestButton");
        ui.Text("Message").Should().Be("The Mac didn't answer.");
        ui.Ssh.TestProblem = null;
        ui.Click("TestButton");
        ui.Text("Message").Should().Contain("It works");
    });

    [Fact]
    public Task SaveAndConnectReallyConnects() => TestApp.Run(async () =>
    {
        await using LocalAgent agent = await LocalAgent.StartAsync();
        await using UiHarness ui = UiHarness.Start(agent: agent);
        ui.Type("AddressBox", "192.0.2.10");
        ui.Type("UserBox", "someone");
        ui.Type("AliasBox", "my-mac");
        ui.Text("LinkText").Should().Be("Not set up yet");
        ui.Click("SaveButton");
        await ui.UntilAsync(() => ui.Text("LinkText") == "Connected to the Mac", "it connects");
    });

    [Fact]
    public Task TheSshProgramKeyAndFilesCanBeChosen() => TestApp.Run(async () =>
    {
        await using UiHarness ui = UiHarness.Start(new AppSettings { Connection = UiHarness.Details });
        ui.Click("SettingsTab");
        // Its heading: the rest of it isn't there until it opens.
        ui.Click(ui.Named<Expander>("Advanced").GetVisualDescendants().OfType<ToggleButton>().First());
        await ui.UntilAsync(() => ui.Window.GetVisualDescendants().OfType<Button>().Any(b => b.Name == "BrowseKeyButton" && b.IsEffectivelyVisible), "it opens");

        ui.Click("SshChoice");
        ui.Window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
        ui.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        ui.Named<TextBox>("SshProgramBox").Text.Should().Be(@"C:\msys\ssh.exe");
        ui.Named<TextBox>("SshConfigBox").Text.Should().Be(@"C:\msys\config", "each ssh has its own config");

        ui.Window.GetVisualDescendants().OfType<SettingsView>().Single().AskForFile = title => Task.FromResult<string?>(@"C:\picked\" + title.Split(' ')[^1]);
        ui.Picture("advanced");
        ui.Click("BrowseProgramButton");
        ui.Click("BrowseConfigButton");
        ui.Click("BrowseKeyButton");
        ui.Click("SaveButton");
        ui.Store.Saved.Connection.Should().Be(UiHarness.Details with
        {
            SshProgram = @"C:\picked\program", SshConfig = @"C:\picked\file", KeyFile = @"C:\picked\file",
        });
    });

    [Fact]
    public Task AnAgentUpdateIsStartedFromHereAndSaysWhatWentWrong() => TestApp.Run(async () =>
    {
        await using LocalAgent agent = await LocalAgent.StartAsync(offered: "9.9.9");
        await using UiHarness ui = UiHarness.Start(new AppSettings { Connection = UiHarness.Details }, agent);
        ui.Click("SettingsTab");
        await ui.UntilAsync(() => ui.Named<Button>("CheckAgentButton").IsEffectivelyEnabled, "it is connected");
        ui.Click("CheckAgentButton");
        await ui.UntilAsync(() => ui.Text("AgentText").Contains("9.9.9, ready to install", StringComparison.Ordinal), "it finds the new version");
        ui.Click("UpdateAgentButton");
        await ui.UntilAsync(() => ui.Text("AgentText").Contains("The update didn't go in", StringComparison.Ordinal), "it says why not");
    });

    [Fact]
    public Task AHuggingFaceTokenGoesToTheMacAndIsNeverShownAgain() => TestApp.Run(async () =>
    {
        const string Token = "hf_notarealtoken";
        await using LocalAgent agent = await LocalAgent.StartAsync();
        await using UiHarness ui = UiHarness.Start(new AppSettings { Connection = UiHarness.Details }, agent);
        ui.Click("SettingsTab");
        await ui.UntilAsync(() => ui.Text("TokenText").Contains("need a free", StringComparison.Ordinal), "it says none is saved");
        ui.Type("TokenBox", Token);
        ui.Click("SaveTokenButton");

        await ui.UntilAsync(() => ui.Text("TokenText").StartsWith("A token is saved", StringComparison.Ordinal), "it is saved");
        (await agent.Client().SecretsAsync(CancellationToken.None)).Should().Equal("huggingface");
        ui.Named<TextBox>("TokenBox").Text.Should().BeEmpty("it isn't kept here");
        ui.Sink.Text.Should().NotContain(Token);
        System.Text.Json.JsonSerializer.Serialize(ui.Store.Saved).Should().NotContain(Token);

        ui.Click("RemoveTokenButton");
        await ui.UntilAsync(() => ui.Text("TokenText").Contains("need a free", StringComparison.Ordinal), "it is gone");
    });

    [Fact]
    public Task TheAppOffersItsOwnUpdateAndRestartsIntoIt() => TestApp.Run(async () =>
    {
        var updater = new FakeUpdater { Offered = "9.9.9" };
        await using UiHarness ui = UiHarness.Start(updater: updater);
        ui.Click("CheckAppButton");
        await ui.UntilAsync(() => ui.Text("AppUpdateText").Contains("v9.9.9 is ready", StringComparison.Ordinal), "it is downloaded");
        updater.Restarted.Should().BeFalse("only when asked");
        ui.Click("InstallAppButton");
        updater.Restarted.Should().BeTrue();
    });

    [Fact]
    public Task WhenTheMacCantBeReachedItSaysWhyAndShowsNoOldGauges() => TestApp.Run(async () =>
    {
        await using LocalAgent agent = await LocalAgent.StartAsync();
        await using UiHarness ui = UiHarness.Start(new AppSettings { Connection = UiHarness.Details }, agent);
        ui.Click("HealthTab");
        await ui.UntilAsync(() => ui.Named<Control>("GaugeStrip").IsEffectivelyVisible, "the gauges are live");
        double top = ui.Named<Control>("Tabs").Bounds.Y;
        await agent.StopAsync();
        await ui.UntilAsync(() => ui.Text("LinkText").StartsWith("Can't reach", StringComparison.Ordinal), "it notices");
        ui.Named<Control>("GaugeStrip").IsEffectivelyVisible.Should().BeFalse();
        ui.Named<Control>("Tabs").Bounds.Y.Should().Be(top, "the page doesn't jump when the connection changes");
        ui.Named<Control>("NoReadings").IsEffectivelyVisible.Should().BeTrue();

        await using UiHarness refused = UiHarness.Start(new AppSettings { Connection = UiHarness.Details });
        await refused.UntilAsync(() => refused.Text("LinkDetail").Contains("Create key", StringComparison.Ordinal), "it says what to do");
        refused.Sink.Text.Should().NotContain("192.0.2.10").And.NotContain("my-mac");
    });

    [Fact]
    public Task TheGaugesAreLiveAndTheAgentSaysItsVersion() => TestApp.Run(async () =>
    {
        await using LocalAgent agent = await LocalAgent.StartAsync();
        await using UiHarness ui = UiHarness.Start(new AppSettings { Connection = UiHarness.Details }, agent);
        var vm = (MainWindowViewModel)ui.Window.DataContext!;
        await ui.UntilAsync(() => vm.Health.Gauges[1].History.Count > 30, "there is some history");

        ui.Text("LinkText").Should().Be("Connected to the Mac");
        vm.Health.Gauges.Select(g => g.Name).Should().Equal("Heat", "Processor", "Graphics", "Memory", "Swap", "Disk");
        vm.Health.Gauges[3].Text.Should().Be("41.0 GB of 64.0 GB used, running short");
        ui.Picture("health");

        agent.Mac.Heat = 2;
        await ui.UntilAsync(() => vm.Health.Gauges[0].Text.Contains("TOO HOT", StringComparison.Ordinal), "the heat shows");

        ui.Click("SettingsTab");
        await ui.UntilAsync(() => ui.Text("AgentText").Contains("Version   " + Agent.AgentHost.Version, StringComparison.Ordinal), "the version shows");
        ui.Named<Button>("UpdateAgentButton").IsEffectivelyEnabled.Should().BeFalse("there is nothing to install");
        ui.Click("CheckAgentButton");
        await ui.UntilAsync(() => ui.Sink.Text.Contains("check for an agent update", StringComparison.Ordinal), "it asked");
        ui.Picture("settings");
    });
}
