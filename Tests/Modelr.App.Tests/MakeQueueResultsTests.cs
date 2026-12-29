using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Modelr.App.ViewModels;
using Modelr.Core.Api;
using Modelr.Core.Jobs;
using Modelr.Core.Settings;
using Modelr.Platform;
using Modelr.TestSupport;

namespace Modelr.App.Tests;

/// <summary>Making things, watching them in the queue, and getting them back, through the real window and the real agent.</summary>
public sealed class MakeQueueResultsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "Modelr.Tests", Guid.NewGuid().ToString("N"), "results");

    [Fact]
    public Task SeveralPromptsBecomeSeveralJobsAndTheirResultsReachThisPc() => TestApp.Run(async () =>
    {
        await using LocalAgent agent = await LocalAgent.StartAsync();
        await using UiHarness ui = await ConnectedAsync(agent);
        Choose(ui, "Fake");
        ui.TypeLines("prompt", "a red fox", "a \"blue\" $fox");
        ui.Type("name", "fox");
        await ui.ClickWhenReadyAsync("QueueButton");
        await ui.UntilAsync(() => ui.Text("MakeMessage") == "Queued 2.", "both are queued");

        ui.Click("ResultsTab");
        ui.Text("NoFolder").Should().Contain("Choose a folder");
        Results(ui).AskForFolder = () => Task.FromResult<string?>(_folder);
        ui.Click("ChooseFolderButton");
        await ui.UntilAsync(() => Results(ui).Results.Count(r => r.IsSaved) == 2, "both are saved here");

        string[] saved = [.. Results(ui).Results.Select(r => File.ReadAllText(r.LocalPath!))];
        saved.Should().BeEquivalentTo("a red fox", "a \"blue\" $fox");
        Results(ui).Results.Select(r => r.Name).Should().BeEquivalentTo("fox.txt", "fox-2.txt");
        ui.Store.Saved.ResultsFolder.Should().Be(_folder);

        ui.Click("OpenResultButton");
        ui.Click("ShowResultButton");
        ui.Click("OpenFolderButton");
        ui.Shell.Opened.Should().Equal("open " + Results(ui).Results[0].LocalPath, "show " + Results(ui).Results[0].LocalPath, "open " + _folder);
        ui.Picture("results");
    });

    [Fact]
    public Task AResultCanBeUsedInAnotherModuleStraightFromResults() => TestApp.Run(async () =>
    {
        await using LocalAgent agent = await LocalAgent.StartAsync();
        await using UiHarness ui = await ConnectedAsync(agent, folder: _folder);
        Choose(ui, "Fake");
        ui.Type("prompt", "a fox");
        ui.Type("name", "fox");
        ui.Named<ComboBox>("do").SelectedItem = "picture"; // setup: what the job makes
        await ui.ClickWhenReadyAsync("QueueButton");
        ui.Click("ResultsTab");
        await ui.UntilAsync(() => Results(ui).Results.Any(r => r.IsSaved && r.Preview is not null), "the picture is here, with its preview");

        ui.Click("UseResultButton");
        MenuItem fake = await OpenedItemAsync(ui, "UseResultButton", "Fake");
        ui.Click(fake);

        ui.Named<TabControl>("Tabs").SelectedIndex.Should().Be(MainWindowViewModel.MakeTab);
        Make(ui).Selected!.Name.Should().Be("Fake");
        ui.Named<ComboBox>("picture").SelectedItem.Should().BeOfType<FileChoice>().Which.Name.Should().Be("fox.png");
        ui.Type("prompt", "now from the picture");
        await ui.ClickWhenReadyAsync("QueueButton");
        await ui.UntilAsync(() => Queue(ui).Finished.Count(f => f.View.Job.State == JobState.Succeeded) == 2, "it ran with the picture");
        (await agent.Client().JobsAsync(CancellationToken.None)).Finished[0].Job.Values["picture"]
            .Should().Be(Results(ui).Results.Single(r => r.Name == "fox.png").File.Id);
    });

    [Fact]
    public Task AFileFromThePcIsSentToTheMacAndUsed() => TestApp.Run(async () =>
    {
        Directory.CreateDirectory(_folder);
        string mine = Path.Combine(_folder, "Beaver Pelt.png"), wrong = Path.Combine(_folder, "notes.txt");
        File.WriteAllBytes(mine, Modelr.Modules.Fake.FakeModule.Picture);
        File.WriteAllText(wrong, "x");
        await using LocalAgent agent = await LocalAgent.StartAsync();
        await using UiHarness ui = await ConnectedAsync(agent);
        Choose(ui, "Fake");
        string answer = wrong;
        Make(ui).AskForFile = _ => Task.FromResult<string?>(answer);

        ui.Click("SendFromPcButton");
        Make(ui).Inputs.Single(i => i.Input.Id == "picture").Problem.Should().Be("This takes png files.");

        // Choosing it only chooses it (Matt, 2026-12-20: sending first made one step two).
        answer = mine;
        ui.Click("SendFromPcButton");
        FileChoice chosen = (FileChoice)ui.Named<ComboBox>("picture").SelectedItem!;
        (chosen.Name, chosen.NeedsSending, chosen.Where).Should().Be(("Beaver Pelt.png", true, "on this PC, sent when you make it"));

        // Still there after looking at another page.
        ui.Click("QueueTab");
        ui.Click("MakeTab");
        ui.Named<ComboBox>("picture").SelectedItem.Should().BeSameAs(chosen);

        ui.Type("prompt", "from my picture");
        ui.Named<ComboBox>("do").SelectedItem = "picture";
        await ui.ClickWhenReadyAsync("QueueButton");
        await ui.UntilAsync(() => ui.Text("MakeMessage") == "Queued.", "it is sent, then queued, in one go");
        chosen.NeedsSending.Should().BeFalse();
        string sent = chosen.OnMac!.Id;
        await ui.ClickWhenReadyAsync("QueueButton");
        await ui.UntilAsync(() => Queue(ui).Finished.Count == 2, "both ran");
        Queue(ui).Finished.Select(f => f.View.Job.Values["picture"]).Should().OnlyContain(id => id == sent, "it was sent once, and used by both");
        Queue(ui).Finished.Select(f => f.View.Job.Values["name"]).Should().OnlyContain(n => n == "beaver-pelt-fake", "named from the file, with the module's ending");
    });

    /// <summary>Its files may have changed since, so unlike a file it is sent again each time.</summary>
    [Fact]
    public Task AFolderIsSentEachTimeItIsUsed() => TestApp.Run(async () =>
    {
        string mine = Directory.CreateDirectory(Path.Combine(_folder, "barrel")).FullName;
        File.WriteAllText(Path.Combine(mine, "one.py"), "x");
        await using LocalAgent agent = await LocalAgent.StartAsync();
        await using UiHarness ui = await ConnectedAsync(agent);
        Choose(ui, "Fake");
        Make(ui).AskForInputFolder = () => Task.FromResult<string?>(mine);
        ui.Click("SendFolderButton");
        ui.Named<ComboBox>("folder").SelectedItem.Should().BeOfType<FileChoice>().Which.Name.Should().Be("barrel.zip");
        ui.Type("prompt", "x");
        ui.Named<ComboBox>("do").SelectedItem = "list";
        await ui.ClickWhenReadyAsync("QueueButton");
        await ui.UntilAsync(() => Queue(ui).Finished.Count == 1, "it ran");
        File.WriteAllText(Path.Combine(mine, "two.py"), "x");
        await ui.ClickWhenReadyAsync("QueueButton");
        await ui.UntilAsync(() => Queue(ui).Finished.Count == 2, "it ran again");
        Queue(ui).Finished.Select(f => f.View.Job.Values["folder"]).Should().OnlyHaveUniqueItems("what is in it had changed");
    });

    /// <summary>Asked for by Matt, 2026-12-24: a report went to the usual folder and had to be moved by hand.</summary>
    [Fact]
    public Task ResultsGoToTheFolderGivenOnTheFormAndItIsRememberedForThatModule() => TestApp.Run(async () =>
    {
        string mine = Path.Combine(_folder, "..", "mine", "reports");
        mine = Path.GetFullPath(mine);
        await using LocalAgent agent = await LocalAgent.StartAsync();
        await using UiHarness ui = await ConnectedAsync(agent, folder: _folder);
        Choose(ui, "Fake");
        ui.Named<TextBox>("SaveToBox").PlaceholderText.Should().Be(_folder, "that is where they go otherwise");
        ui.Type("prompt", "a fox");
        ui.Type("name", "fox");
        Make(ui).AskForFolder = () => Task.FromResult<string?>(mine);
        ui.Click("ChooseSaveToButton");
        ui.Named<TextBox>("SaveToBox").Text.Should().Be(mine);
        ui.Picture("make-save-to");
        await ui.ClickWhenReadyAsync("QueueButton");
        await ui.UntilAsync(() => Results(ui).Results.Any(r => r.IsSaved), "it is saved");
        Directory.GetFiles(mine).Select(Path.GetFileName).Should().Equal("fox.txt");

        // The next goes to the usual folder, and the first stays where it was asked for.
        ui.Store.Saved.SaveTo.Should().Contain("fake", mine);
        ui.Type("SaveToBox", " ");
        await ui.ClickWhenReadyAsync("QueueButton");
        await ui.UntilAsync(() => Results(ui).Results.Count(r => r.IsSaved) == 2, "the second is saved");
        Directory.GetFiles(_folder).Should().HaveCount(1);
        Directory.GetFiles(mine).Should().HaveCount(1);
        ui.Store.Saved.SaveTo.Should().BeEmpty();
    });

    [Fact]
    public Task AFolderThatCantBeUsedIsSaidBeforeAnythingIsQueued() => TestApp.Run(async () =>
    {
        Directory.CreateDirectory(_folder);
        string file = Path.Combine(_folder, "a-file");
        File.WriteAllText(file, "x");
        await using LocalAgent agent = await LocalAgent.StartAsync();
        await using UiHarness ui = await ConnectedAsync(agent, folder: _folder);
        Choose(ui, "Fake");
        ui.Type("prompt", "a fox");
        ui.Type("name", "fox");

        ui.Type("SaveToBox", "reports");
        await ui.ClickWhenReadyAsync("QueueButton");
        ui.Text("SaveToProblem").Should().StartWith("Give the whole path");
        ui.Type("SaveToBox", Path.Combine(file, "inside"));
        await ui.ClickWhenReadyAsync("QueueButton");
        ui.Text("SaveToProblem").Should().StartWith("That folder can't be used");
        ui.Text("MakeMessage").Should().Be("Nothing was queued.");
        (Queue(ui).Waiting.Count + Queue(ui).Finished.Count).Should().Be(0);
    });

    /// <summary>A drive unplugged while the Mac was working must not lose the result, or hold up the others.</summary>
    [Fact]
    public Task AResultWhoseFolderIsGoneGoesToTheUsualOneAndSaysSo() => TestApp.Run(async () =>
    {
        string mine = Path.Combine(Path.GetDirectoryName(_folder)!, "mine");
        await using LocalAgent agent = await LocalAgent.StartAsync();
        await using UiHarness ui = await ConnectedAsync(agent, folder: _folder);
        Choose(ui, "Fake");
        ui.Type("prompt", "a fox");
        ui.Type("name", "fox");
        ui.Named<ComboBox>("do").SelectedItem = "parent-leave"; // setup: takes two seconds
        ui.Type("SaveToBox", mine);
        await ui.ClickWhenReadyAsync("QueueButton");
        Directory.Delete(mine);
        File.WriteAllText(mine, "in the way");
        await ui.UntilAsync(() => Results(ui).Results.Any(r => r.IsSaved), "it is saved all the same");
        Directory.GetFiles(_folder).Select(Path.GetFileName).Should().Equal("fox.txt");
        Results(ui).Message.Should().Contain("fox.txt couldn't be saved in " + mine);
    });

    [Fact]
    public Task AFileOnThePcIsNeverOverwrittenAndNothingIsSavedTwice() => TestApp.Run(async () =>
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "fox.txt"), "mine");
        await using LocalAgent agent = await LocalAgent.StartAsync();
        await using (UiHarness ui = await ConnectedAsync(agent, folder: _folder))
        {
            Choose(ui, "Fake");
            ui.Type("prompt", "a fox");
            ui.Type("name", "fox");
            await ui.ClickWhenReadyAsync("QueueButton");
            ui.Click("ResultsTab");
            await ui.UntilAsync(() => Results(ui).Results.Any(r => r.IsSaved), "it is saved");
        }
        File.ReadAllText(Path.Combine(_folder, "fox.txt")).Should().Be("mine");
        File.ReadAllText(Path.Combine(_folder, "fox-2.txt")).Should().Be("a fox");
        Directory.GetFiles(_folder).Should().HaveCount(2, "nothing half downloaded is left");
    });

    [Fact]
    public Task ValuesThatCantBeUsedAreShownBesideTheirInput() => TestApp.Run(async () =>
    {
        await using LocalAgent agent = await LocalAgent.StartAsync();
        await using UiHarness ui = await ConnectedAsync(agent);
        Choose(ui, "Fake");
        ui.Type("name", "../escape");
        ui.Type("count", "9");
        await ui.ClickWhenReadyAsync("QueueButton");

        ui.Text("MakeMessage").Should().Contain("need attention");
        Make(ui).Inputs.Where(i => i.Problem is not null).Select(i => i.Input.Id).Should().BeEquivalentTo("prompt", "name", "count");
        ui.Window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Classes.Contains("problem") && t.IsEffectivelyVisible)
            .Select(t => t.Text).Should().Contain("Use up to 80 letters, digits, - and _.");
        (await agent.Client().JobsAsync(CancellationToken.None)).Queued.Should().BeEmpty();
        ui.Picture("make");
    });

    [Fact]
    public Task AModuleIsSetUpFromHereAndThenItsFormAppears() => TestApp.Run(async () =>
    {
        await using LocalAgent agent = await LocalAgent.StartAsync();
        await using UiHarness ui = await ConnectedAsync(agent);
        Choose(ui, "Needs setting up");
        ui.Text("SetupPlan").Should().Contain("- Put first-1.0 in place").And.Contain("2 KB in all");
        ui.Named<Control>("QueueButton").IsEffectivelyVisible.Should().BeFalse();

        ui.Click("SetUpButton");

        await ui.UntilAsync(() => ui.Named<Control>("QueueButton").IsEffectivelyVisible, "it is ready");
        ui.Named<Control>("SetUpButton").IsEffectivelyVisible.Should().BeFalse();
    });

    [Fact]
    public Task TheQueueCanBePausedReorderedAndCanceledAndShowsWhatIsRunning() => TestApp.Run(async () =>
    {
        await using LocalAgent agent = await LocalAgent.StartAsync();
        await using UiHarness ui = await ConnectedAsync(agent);
        ui.Click("QueueTab");
        ui.Click("PauseButton");
        await ui.UntilAsync(() => Queue(ui).IsPaused, "it pauses");
        Choose(ui, "Fake");
        ui.TypeLines("prompt", "first", "second", "third");
        ui.Type("name", "fox");
        ui.Named<ComboBox>("do").SelectedItem = "sleep"; // setup only: what the job does, not what is being tried
        await ui.ClickWhenReadyAsync("QueueButton");

        ui.Click("QueueTab");
        await ui.UntilAsync(() => Queue(ui).Waiting.Count == 3, "they wait");
        ui.Click(Button(ui, "first", "MoveDownButton"));
        await ui.UntilAsync(() => Titles(ui).SequenceEqual(["second", "first", "third"]), "the first moved down");
        ui.Click(Button(ui, "first", "MoveUpButton"));
        await ui.UntilAsync(() => Titles(ui).SequenceEqual(["first", "second", "third"]), "it moved back");
        ui.Click(Button(ui, "first", "CancelWaitingButton"));
        await ui.UntilAsync(() => Titles(ui).SequenceEqual(["second", "third"]), "the first is canceled");

        ui.Click("PauseButton");
        await ui.UntilAsync(() => Queue(ui).Lines.Any(l => l.StartsWith("sleeping", StringComparison.Ordinal)), "its output shows as it runs");
        ui.Text("RunningTitle").Should().Contain("second");
        ui.Picture("queue");
        ui.Click("CancelRunningButton");
        await ui.UntilAsync(() => Queue(ui).Finished.Any(f => f.View.Job.State == JobState.Canceled && f.Title.Contains("second", StringComparison.Ordinal)),
            "it is canceled");
    });

    /// <summary>
    /// The models a module can use come from the Mac, with what each is. Choosing one that isn't set up offers to set it up
    /// first; then jobs use it, and it is chosen again next time.
    /// </summary>
    [Fact]
    public Task AModelIsChosenFromTheMacsListSetUpIfNeededAndUsed() => TestApp.Run(async () =>
    {
        await using LocalAgent agent = await LocalAgent.StartAsync();
        await using UiHarness ui = await ConnectedAsync(agent, folder: _folder);
        Choose(ui, "Fake");
        ui.Named<ComboBox>("ModelChoice").Items.Cast<ModelChoiceViewModel>().Select(m => (m.Name, m.State))
            .Should().Equal(("Quick fake", "Set up"), ("Detailed fake", "Needs setting up, about 1 KB"));
        ui.Text("ModelAbout").Should().Be("Ready at once.");
        ui.Named<Control>("QueueButton").IsEffectivelyVisible.Should().BeTrue();

        ui.Type("prompt", "typed before setting up");
        ui.Named<ComboBox>("ModelChoice").SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();
        ui.Text("ModelAbout").Should().Be("Has to be set up first.");
        ui.Text("SetupPlan").Should().Contain("Put detailed-model-1.0 in place");
        ui.Named<Control>("QueueButton").IsEffectivelyVisible.Should().BeFalse("it isn't set up yet");
        ui.Click("SetUpButton");
        await ui.UntilAsync(() => ui.Text("ModelState") == "Set up", "it is set up");

        Make(ui).Inputs.Single(i => i.Input.Id == "prompt").Value.Should().Be("typed before setting up",
            "the form stays as it was when the Mac's modules are read again");
        ui.Type("prompt", "which model?");
        ui.Type("name", "which");
        ui.Named<ComboBox>("do").SelectedItem = "model";
        await ui.ClickWhenReadyAsync("QueueButton");
        ui.Click("ResultsTab");
        await ui.UntilAsync(() => Results(ui).Results.Any(r => r.IsSaved), "the result is here");
        File.ReadAllText(Results(ui).Results[0].LocalPath!).Should().Be("detailed");
        ui.Store.Saved.Models["fake"].Should().Be("detailed", "it is chosen again next time");
    });

    /// <summary>
    /// A file name is suggested, from the prompt or the chosen file, and used when none is typed: one for each prompt
    /// (Matt, 2026-12-20).
    /// </summary>
    [Fact]
    public Task ANameIsSuggestedAndUsedWhenNoneIsTyped() => TestApp.Run(async () =>
    {
        await using LocalAgent agent = await LocalAgent.StartAsync();
        await using UiHarness ui = await ConnectedAsync(agent, folder: _folder);
        Choose(ui, "Fake");
        ui.TypeLines("prompt", "A red fox, sitting", "the blue whale");
        var name = (NameInputViewModel)Make(ui).Inputs.Single(i => i.Input.Id == "name");
        name.Suggestion.Should().Be("red-fox-sitting", "from the first prompt");
        await ui.ClickWhenReadyAsync("QueueButton");
        await ui.UntilAsync(() => Queue(ui).Finished.Count == 2, "both ran");
        Queue(ui).Finished.Select(f => f.View.Job.Values["name"]).Should().BeEquivalentTo(["red-fox-sitting", "blue-whale"], "each prompt its own");

        ui.Click("UseNameButton");
        name.Value.Should().Be("red-fox-sitting", "in the box, to change");
        ui.Named<Control>("UseNameButton").IsEffectivelyVisible.Should().BeFalse("a name is typed now");
    });

    /// <summary>
    /// The bar beside Make and on the Queue page follows how far the job has got (Matt, 2026-12-20: it didn't move), and moves
    /// without saying when the job doesn't say.
    /// </summary>
    [Fact]
    public Task TheProgressBarsFollowTheJobAndMoveAnywayWhenItDoesntSay() => TestApp.Run(async () =>
    {
        await using LocalAgent agent = await LocalAgent.StartAsync();
        await using UiHarness ui = await ConnectedAsync(agent, folder: _folder);
        Choose(ui, "Fake");
        ui.Type("prompt", "slowly");
        ui.Type("name", "slow");
        ui.Named<ComboBox>("do").SelectedItem = "progress";
        await ui.ClickWhenReadyAsync("QueueButton");
        ProgressBar now = ui.Named<ProgressBar>("NowProgress");
        await ui.UntilAsync(() => now.Value == 30, "the bar beside Make shows 30%");
        now.IsIndeterminate.Should().BeFalse();
        ui.Click("QueueTab");
        ui.Named<ProgressBar>("RunningProgress").Value.Should().Be(30);
        ui.Text("RunningState").Should().Be("Running, 30%");
        ui.Click("CancelRunningButton");

        ui.Click("MakeTab");
        ui.Named<ComboBox>("do").SelectedItem = "sleep";
        await ui.ClickWhenReadyAsync("QueueButton");
        await ui.UntilAsync(() => Queue(ui).Running?.View.Job.Values["do"] == "sleep", "the next one runs");
        ui.Named<ProgressBar>("NowProgress").IsIndeterminate.Should().BeTrue("it doesn't say how far it has got");
        ui.Click("CancelNowButton");
    });

    /// <summary>
    /// While a busy job runs, the window stays free to use, and what has just been made can be picked as an input at once
    /// (Matt, 2026-12-20: the file list froze the app while the Mac worked through the queue).
    /// </summary>
    [Fact]
    public Task TheWindowStaysFreeWhileABusyJobRunsAndNewResultsCanBeUsedAtOnce() => TestApp.Run(async () =>
    {
        await using LocalAgent agent = await LocalAgent.StartAsync();
        await using UiHarness ui = await ConnectedAsync(agent, folder: _folder);
        Choose(ui, "Fake");
        ui.Type("prompt", "a fox");
        ui.Type("name", "fox");
        ui.Named<ComboBox>("do").SelectedItem = "picture";
        await ui.ClickWhenReadyAsync("QueueButton");
        ComboBox pictures = ui.Named<ComboBox>("picture");
        await ui.UntilAsync(() => pictures.Items.Count == 1, "the picture just made is offered, without opening anything again");

        ui.Named<ComboBox>("do").SelectedItem = "chatty";
        await ui.ClickWhenReadyAsync("QueueButton");
        await ui.UntilAsync(() => Queue(ui).Running?.View.Job.Values["do"] == "chatty" && Queue(ui).Running!.Percent == 100, "the busy job has said everything");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        pictures.IsDropDownOpen = true;
        Dispatcher.UIThread.RunJobs();
        pictures.SelectedIndex = 0;
        pictures.IsDropDownOpen = false;
        Dispatcher.UIThread.RunJobs();
        clock.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(1), "picking a file waits for nothing");
        ui.Click("QueueTab");
        await ui.UntilAsync(() => Queue(ui).Lines.Contains("working 3000"), "every line arrives, in batches");
        Queue(ui).Lines.SkipWhile(l => l != "working 2999").Take(2).Should().Equal("working 2999", "working 3000");
        Queue(ui).Lines.Count.Should().Be(300, "only the newest are kept on screen");
        ui.Named<SelectableTextBlock>("Lines").Text.Should().Contain("working 3000", "drawn as one text, not a control a line");
        ui.Click("CancelRunningButton");
    });

    /// <summary>
    /// An update to the queue that waits for a job's output must not come back after a newer one and put its older lists
    /// over it: nothing would correct them until the next change (seen as a test failing on GitHub, 2026-12-20).
    /// </summary>
    [Fact]
    public Task AnOlderQueueUpdateNeverOverwritesANewerOne() => TestApp.Run(async () =>
    {
        await using LocalAgent agent = await LocalAgent.StartAsync();
        await using UiHarness ui = await ConnectedAsync(agent);
        static JobView View(string id, JobState state) =>
            new(new Job(id, JobKind.Run, "fake", new Dictionary<string, string> { ["prompt"] = id }, DateTimeOffset.UtcNow) { State = state }, null, []);
        JobView running = View("first", JobState.Running);

        // Not the window's own queue: that one is still being filled from the agent, which has no jobs.
        var queue = new QueueViewModel(ui.Host);
        // The older one: a new job running, so it goes to fetch that job's output, and waits.
        Task older = queue.ShowAsync(new JobsView(running, [], []), id => id);
        // The newer one, meanwhile: the same job running, and two more waiting.
        await queue.ShowAsync(new JobsView(running, [View("second", JobState.Queued), View("third", JobState.Queued)], []), id => id);
        await older;

        queue.Waiting.Select(w => w.View.Job.Id).Should().Equal(["second", "third"], "the newer lists stay");
    });

    /// <summary>
    /// The same for the list of files: one that arrives late must not take away a result that a newer one has shown, as
    /// nothing would bring it back until the next change (found on 2026-12-24, looking for why tests failed on GitHub).
    /// </summary>
    [Fact]
    public Task AnOlderListOfFilesNeverTakesAwayANewerResult() => TestApp.Run(async () =>
    {
        await using LocalAgent agent = await LocalAgent.StartAsync();
        using var slow = new HoldingProxy(agent.Port);
        await using UiHarness ui = UiHarness.Start(new AppSettings { Connection = UiHarness.Details }, agentPort: slow.Port);
        await ui.UntilAsync(() => ui.Text("LinkText") == "Connected to the Mac" && Make(ui).Modules.Count > 0, "it connects");
        using AgentClient direct = agent.Client();

        // Something changes, so the app asks for the files. There are none yet, and that answer is slow to come.
        slow.HoldNext("/files");
        await direct.PauseAsync(true, CancellationToken.None);
        await ui.UntilAsync(() => slow.Held.IsCompleted, "the older list is on its way");
        await direct.PauseAsync(false, CancellationToken.None);
        Choose(ui, "Fake");
        ui.Type("prompt", "a fox");
        ui.Type("name", "fox");
        await ui.ClickWhenReadyAsync("QueueButton");
        await ui.UntilAsync(() => Results(ui).Results.Count == 1 && Queue(ui).Finished.Count == 1, "a newer list shows what was made");
        await Task.Delay(500); // for any other update still on its way

        slow.Release();
        await ui.UntilAsync(() => slow.Delivered.IsCompleted, "the older list arrives");
        await Task.Delay(500);
        Dispatcher.UIThread.RunJobs();
        Results(ui).Results.Should().ContainSingle("the newer list stays");
    });

    /// <summary>
    /// Every page with something on it, for looking at the design: pictures are saved only when MODELR_SCREENSHOTS names a
    /// folder. Clicks through them as a person would.
    /// </summary>
    [Fact]
    public Task EveryPageShowsWithSomethingOnIt() => TestApp.Run(async () =>
    {
        await using LocalAgent agent = await LocalAgent.StartAsync();
        await using UiHarness ui = await ConnectedAsync(agent, folder: _folder);
        Choose(ui, "Fake");
        ui.TypeLines("prompt", "a red fox", "a blue fox", "a green fox");
        ui.Type("name", "fox");
        ui.Named<ComboBox>("do").SelectedItem = "picture";
        await ui.ClickWhenReadyAsync("QueueButton");
        await ui.UntilAsync(() => Results(ui).Results.Count(r => r.Preview is not null) == 3, "three pictures");
        ui.Named<ComboBox>("do").SelectedItem = "sleep";
        ui.TypeLines("prompt", "a slow fox", "a waiting fox", "another waiting fox");
        await ui.ClickWhenReadyAsync("QueueButton");
        await ui.UntilAsync(() => Queue(ui).Running is not null && Queue(ui).Waiting.Count == 2, "one running, two waiting");
        ui.Picture("make");
        foreach (string page in (string[])["QueueTab", "ResultsTab", "HealthTab", "SettingsTab"])
        {
            ui.Click(page);
            Dispatcher.UIThread.RunJobs();
            ui.Picture(page.Replace("Tab", "", StringComparison.Ordinal).ToLowerInvariant());
        }

        // What is being made can be stopped from beside Make too.
        ui.Click("MakeTab");
        string running = Queue(ui).Running!.View.Job.Id;
        ui.Click("CancelNowButton");
        await ui.UntilAsync(() => Queue(ui).Finished.Any(f => f.View.Job.Id == running && f.View.Job.State == JobState.Canceled), "it is canceled");
    });

    [Fact]
    public Task WhatRunsAtTheSameTimeIsShownAndCanceledByItself() => TestApp.Run(async () =>
    {
        await using LocalAgent agent = await LocalAgent.StartAsync();
        await using UiHarness ui = await ConnectedAsync(agent);
        Choose(ui, "Fake long");
        ui.TypeLines("prompt", "one", "two");
        await ui.ClickWhenReadyAsync("QueueButton");
        Choose(ui, "Fake short");
        ui.Type("prompt", "three");
        await ui.ClickWhenReadyAsync("QueueButton");
        await ui.UntilAsync(() => Queue(ui).Beside.Count == 2 && Queue(ui).Waiting.Count == 0, "all three run");
        ui.Picture("make-beside");
        string running = Queue(ui).Running!.View.Job.Id;
        JobRowViewModel beside = Queue(ui).Beside[0];
        Queue(ui).UpdateRunning(beside.View with { Percent = 12 }).Should().BeTrue();
        Queue(ui).Beside[0].Should().BeSameAs(beside, "its Cancel must not be drawn anew under the pointer");
        beside.Percent.Should().Be(12);

        ui.Click("CancelNowBesideButton");
        await ui.UntilAsync(() => Queue(ui).Beside.Count == 1, "one is canceled");
        ui.Click("QueueTab");
        Dispatcher.UIThread.RunJobs();
        ui.Picture("queue-beside");
        ui.Click("CancelBesideButton");
        await ui.UntilAsync(() => Queue(ui).Beside.Count == 0, "the other one too");
        Queue(ui).Running!.View.Job.Id.Should().Be(running, "what it ran beside goes on");
        Queue(ui).Finished.Should().HaveCount(2).And.OnlyContain(f => f.View.Job.State == JobState.Canceled);
    });

    public void Dispose()
    {
        string root = Path.GetDirectoryName(_folder)!;
        if (Directory.Exists(root))
            Directory.Delete(root, recursive: true);
    }

    private static async Task<UiHarness> ConnectedAsync(LocalAgent agent, string folder = "")
    {
        UiHarness ui = UiHarness.Start(new AppSettings { Connection = UiHarness.Details, ResultsFolder = folder }, agent);
        await ui.UntilAsync(() => ui.Text("LinkText") == "Connected to the Mac" && Make(ui).Modules.Count > 0, "it connects");
        ui.Click("MakeTab");
        return ui;
    }

    private static void Choose(UiHarness ui, string module)
    {
        ui.Click("MakeTab");
        ListBox list = ui.Named<ListBox>("ModuleList");
        // Those out of sight aren't drawn at all.
        list.ScrollIntoView(list.Items.OfType<ModuleItemViewModel>().First(m => m.Name == module));
        Dispatcher.UIThread.RunJobs();
        ui.Click(list.GetVisualDescendants().OfType<ListBoxItem>().First(i => ((ModuleItemViewModel)i.DataContext!).Name == module));
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>An item of the menu a button opened, once it is showing. A menu is drawn in a little window of its own.</summary>
    private static async Task<MenuItem> OpenedItemAsync(UiHarness ui, string button, string header)
    {
        // Its popup isn't public: read it as Avalonia's own diagnostics do.
        var flyout = (Avalonia.Controls.Primitives.PopupFlyoutBase)ui.Named<Button>(button).Flyout!;
        var popup = (Avalonia.Controls.Primitives.Popup)typeof(Avalonia.Controls.Primitives.PopupFlyoutBase).GetProperty("Popup",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)!.GetValue(flyout)!;
        MenuItem? item = null;
        await ui.UntilAsync(() => (item = popup.Child?.GetVisualDescendants().OfType<MenuItem>()
            .FirstOrDefault(m => (string?)m.Header == header && m.IsEffectivelyVisible)) is not null, "the menu shows " + header);
        return item!;
    }

    private static MakeViewModel Make(UiHarness ui) => ((MainWindowViewModel)ui.Window.DataContext!).Make;

    private static QueueViewModel Queue(UiHarness ui) => ((MainWindowViewModel)ui.Window.DataContext!).Queue;

    private static ResultsViewModel Results(UiHarness ui) => ((MainWindowViewModel)ui.Window.DataContext!).Results;

    /// <summary>A button on one job's row.</summary>
    private static Button Button(UiHarness ui, string job, string name) =>
        ui.Named<ItemsControl>("WaitingList").GetVisualDescendants().OfType<Button>()
            .First(b => b.Name == name && ((JobRowViewModel)b.DataContext!).Title.EndsWith(job, StringComparison.Ordinal));

    private static IEnumerable<string> Titles(UiHarness ui) => Queue(ui).Waiting.Select(w => w.Title.Split(": ")[1]);
}
