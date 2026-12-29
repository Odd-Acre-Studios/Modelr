using Avalonia.Controls;
using Avalonia.VisualTree;
using Modelr.App.ViewModels;
using Modelr.Core.Api;
using Modelr.Core.Jobs;
using Modelr.Core.Settings;
using Modelr.TestSupport;

namespace Modelr.App.Tests;

/// <summary>
/// Cleaning up every part of the app, one thing at a time or all at once, back to empty lists (Matt, 2026-12-20).
/// </summary>
public sealed class CleanUpTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "Modelr.Tests", Guid.NewGuid().ToString("N"), "results");

    /// <summary>One way only: a result whose file is deleted from the folder goes, and a file the app didn't make is ignored.</summary>
    [Fact]
    public Task AResultDeletedFromTheFolderGoesAndIsntSavedAgain() => TestApp.Run(async () =>
    {
        await using LocalAgent agent = await LocalAgent.StartAsync();
        await using UiHarness ui = await ConnectedAsync(agent);
        await MakeAsync(ui, "fox", "a red fox", "a blue fox");
        File.WriteAllBytes(Path.Combine(_folder, "not-from-modelr.png"), Modelr.Modules.Fake.FakeModule.Picture);

        ResultViewModel red = Results(ui).Results.Single(r => r.File.About == "a red fox");
        File.Delete(red.LocalPath!);
        await ui.UntilAsync(() => Results(ui).Results.Count == 1, "it goes as soon as its file is deleted");

        await MakeAsync(ui, "more", "a green fox");
        Results(ui).Results.Select(r => r.File.About).Should().BeEquivalentTo(["a green fox", "a blue fox"], "the deleted one stays gone, and the stranger is never shown");
        Directory.GetFiles(_folder).Select(Path.GetFileName).Should().NotContain("fox.png", "it isn't downloaded again");
    });

    [Fact]
    public Task ResultsAreRemovedFromTheListOrDeletedOnTheMac() => TestApp.Run(async () =>
    {
        await using LocalAgent agent = await LocalAgent.StartAsync();
        await using UiHarness ui = await ConnectedAsync(agent);
        await MakeAsync(ui, "fox", "one", "two", "three", "four");
        ui.Click("ResultsTab");

        ui.Click(await InListAsync<ResultViewModel>(ui, "ResultList", r => r.File.About == "one", "RemoveResultButton"));
        Results(ui).Results.Select(r => r.File.About).Should().NotContain("one");
        File.Exists(Path.Combine(_folder, "fox.png")).Should().BeTrue("its file stays in the folder");

        ui.Click(await InListAsync<ResultViewModel>(ui, "ResultList", r => r.File.About == "two", "DeleteOnMacButton"));
        await ui.UntilAsync(() => Results(ui).Results.Single(r => r.File.About == "two").Where == "Only on this PC", "it is still listed, as only here");
        (await agent.Client().FilesAsync(CancellationToken.None)).Select(f => f.About).Should().NotContain("two");

        ui.Click("FreeMacButton");
        Results(ui).Question.Should().StartWith("Delete 2 result(s) on the Mac", "only what is listed and saved here");
        ui.Click("CancelResultsButton");
        (await agent.Client().FilesAsync(CancellationToken.None)).Should().HaveCount(3, "nothing was deleted yet");
        ui.Click("FreeMacButton");
        ui.Click("ConfirmResultsButton");
        await ui.UntilAsync(() => agent.Client().FilesAsync(CancellationToken.None).Result.Count == 1, "what is listed and saved here is deleted on the Mac");
        (await agent.Client().FilesAsync(CancellationToken.None)).Single().About.Should().Be("one", "taken off the list here, but kept on the Mac");
        Results(ui).Results.Should().HaveCount(3).And.OnlyContain(r => !r.OnMac);
        ui.Click("MakeTab");
        ui.Named<ComboBox>("picture").Items.Cast<FileChoice>().Select(c => c.OnMac!.About).Should().Equal(["one"], "Make offers only what the Mac still has");

        ui.Click("ResultsTab");
        ui.Click("ClearResultsButton");
        Results(ui).Results.Should().BeEmpty();
    });

    [Fact]
    public Task TheRecentResultsBesideMakeAreClearedOneByOneOrAll() => TestApp.Run(async () =>
    {
        await using LocalAgent agent = await LocalAgent.StartAsync();
        await using UiHarness ui = await ConnectedAsync(agent);
        await MakeAsync(ui, "fox", "one", "two", "three");
        Results(ui).Recent.Should().HaveCount(3);

        ui.Click(await InListAsync<ResultViewModel>(ui, "RecentList", r => r.File.About == "two", "HideRecentButton"));
        Results(ui).Recent.Select(r => r.File.About).Should().BeEquivalentTo(["one", "three"]);
        ui.Click("ClearRecentButton");
        Results(ui).Recent.Should().BeEmpty();
        Results(ui).Results.Should().HaveCount(3, "they are still results");

        await MakeAsync(ui, "more", "four");
        Results(ui).Recent.Select(r => r.File.About).Should().Equal("four");
    });

    [Fact]
    public Task FinishedJobsAreClearedFromTheQueueOneByOneOrAll() => TestApp.Run(async () =>
    {
        await using LocalAgent agent = await LocalAgent.StartAsync();
        await using UiHarness ui = await ConnectedAsync(agent);
        await MakeAsync(ui, "fox", "one", "two", "three");
        ui.Click("QueueTab");

        ui.Click(await InListAsync<JobRowViewModel>(ui, "FinishedList", j => j.View.Job.Values["prompt"] == "two", "RemoveFinishedButton"));
        await ui.UntilAsync(() => Queue(ui).Finished.Count == 2, "it is taken from the history");
        ui.Click("ClearFinishedButton");
        await ui.UntilAsync(() => Queue(ui).Finished.Count == 0, "the history is empty");
        Results(ui).Results.Should().HaveCount(3, "what they made stays");
    });

    [Fact]
    public Task FilesOnTheMacAreMarkedAndDeleted() => TestApp.Run(async () =>
    {
        await using LocalAgent agent = await LocalAgent.StartAsync();
        await using UiHarness ui = await ConnectedAsync(agent);
        await MakeAsync(ui, "fox", "one", "two");
        ui.Click("HealthTab");
        await ui.UntilAsync(() => Window(ui).MacFiles.Files.Count == 2, "the Mac's files are listed");

        ui.Click("DeleteMarkedButton");
        ui.Text("MacFilesMessage").Should().Be("Mark the files to delete first.");
        ui.Click("MarkAllButton");
        ui.Text("MacFilesSummary").Should().Contain("Marked: 2");
        ui.Click("DeleteMarkedButton");
        ui.Click("CancelMacFilesButton");
        (await agent.Client().FilesAsync(CancellationToken.None)).Should().HaveCount(2);
        ui.Click("DeleteMarkedButton");
        ui.Click("ConfirmMacFilesButton");
        await ui.UntilAsync(() => Window(ui).MacFiles.Files.Count == 0, "they are deleted");
        (await agent.Client().FilesAsync(CancellationToken.None)).Should().BeEmpty();
        ui.Text("MacFilesMessage").Should().Be("Deleted 2.");
        ui.Click("MakeTab");
        ui.Named<ComboBox>("picture").Items.Should().BeEmpty("nothing left on the Mac to offer");
    });

    public void Dispose()
    {
        string root = Path.GetDirectoryName(_folder)!;
        if (Directory.Exists(root))
            Directory.Delete(root, recursive: true);
    }

    private async Task<UiHarness> ConnectedAsync(LocalAgent agent)
    {
        Directory.CreateDirectory(_folder);
        UiHarness ui = UiHarness.Start(new AppSettings { Connection = UiHarness.Details, ResultsFolder = _folder }, agent);
        await ui.UntilAsync(() => ui.Text("LinkText") == "Connected to the Mac" && Window(ui).Make.Modules.Count > 0, "it connects");
        return ui;
    }

    /// <summary>Makes a picture for each prompt, and waits until they are all saved here.</summary>
    private static async Task MakeAsync(UiHarness ui, string name, params string[] prompts)
    {
        ui.Click("MakeTab");
        ListBox list = ui.Named<ListBox>("ModuleList");
        ui.Click(list.GetVisualDescendants().OfType<ListBoxItem>().First(i => ((ModuleItemViewModel)i.DataContext!).Name == "Fake"));
        int before = Results(ui).Results.Count(r => r.IsSaved);
        ui.TypeLines("prompt", prompts);
        ui.Type("name", name);
        ui.Named<ComboBox>("do").SelectedItem = "picture";
        await ui.ClickWhenReadyAsync("QueueButton");
        await ui.UntilAsync(() => Results(ui).Results.Count(r => r.IsSaved) >= before + prompts.Length, "they are made and saved");
        // Its card goes away then, and what is below it moves up: a click could just miss.
        await ui.UntilAsync(() => Queue(ui).Running is null, "nothing runs any more");
    }

    /// <summary>A button of one row, once that row is drawn: the list can be shown again at any moment.</summary>
    private static async Task<Button> InListAsync<T>(UiHarness ui, string list, Func<T, bool> which, string name)
    {
        Button? Find() => ui.Named<ItemsControl>(list).GetVisualDescendants().OfType<Button>()
            .FirstOrDefault(b => b.Name == name && b.DataContext is T item && which(item));
        await ui.UntilAsync(() => Find() is not null, $"{name} is in {list}");
        return Find()!;
    }

    private static MainWindowViewModel Window(UiHarness ui) => (MainWindowViewModel)ui.Window.DataContext!;

    private static ResultsViewModel Results(UiHarness ui) => Window(ui).Results;

    private static QueueViewModel Queue(UiHarness ui) => Window(ui).Queue;
}
