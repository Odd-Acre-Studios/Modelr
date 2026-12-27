using Avalonia.Controls;
using Avalonia.VisualTree;
using Modelr.App.ViewModels;
using Modelr.Core.Settings;
using Modelr.TestSupport;

namespace Modelr.App.Tests;

/// <summary>What Results says stays long enough to read: the list is looked at again every few seconds, mostly with nothing new.</summary>
public sealed class ResultMessageTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "Modelr.Tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public Task WhatWentWrongIsStillSaidAfterTheListIsLookedAtAgain() => TestApp.Run(async () =>
    {
        string usual = Directory.CreateDirectory(Path.Combine(_root, "results")).FullName, gone = Path.Combine(_root, "gone");
        await using LocalAgent agent = await LocalAgent.StartAsync();
        using var proxy = new HoldingProxy(agent.Port);
        await using UiHarness ui = UiHarness.Start(new AppSettings { Connection = UiHarness.Details, ResultsFolder = usual }, agentPort: proxy.Port);
        var window = (MainWindowViewModel)ui.Window.DataContext!;
        await ui.UntilAsync(() => ui.Text("LinkText") == "Connected to the Mac" && window.Make.Modules.Count > 0, "it connects");
        // The folder is there when it is queued, and something else has its name once it is made.
        ui.Click("QueueTab");
        ui.Click("PauseButton");
        await ui.UntilAsync(() => window.Queue.IsPaused, "it pauses");
        ui.Click("MakeTab");
        ui.Click(ui.Named<ListBox>("ModuleList").GetVisualDescendants().OfType<ListBoxItem>().First(i => ((ModuleItemViewModel)i.DataContext!).Name == "Fake"));
        ui.Type("prompt", "a fox");
        ui.Type("SaveToBox", gone);
        await ui.ClickWhenReadyAsync("QueueButton");
        await ui.UntilAsync(() => window.Queue.Waiting.Count == 1 && ui.Named<Control>("QueueButton").IsEffectivelyEnabled, "it waits");
        Directory.Delete(gone);
        File.WriteAllText(gone, "in the way");
        ui.Click("QueueTab");
        ui.Click("PauseButton");
        await ui.UntilAsync(() => window.Results.Results.Any(r => r.IsSaved), "it is saved in the usual folder");
        await ui.UntilAsync(() => window.Results.Message.Length > 0, "it says so");

        window.Results.Recheck();
        window.Results.Message.Should().Contain("so it is in the results folder");

        proxy.Instead = (how, _) => how == "DELETE" ? (500, "") : null;
        await window.Results.DeleteOnMacAsync([.. window.Results.Results]);
        window.Results.Message.Should().Contain("couldn't be deleted on the Mac");
        window.Results.Recheck();
        window.Results.Message.Should().Contain("couldn't be deleted on the Mac");
    });

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }
}
