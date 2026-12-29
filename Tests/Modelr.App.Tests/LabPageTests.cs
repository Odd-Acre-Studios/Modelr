using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Modelr.App.ViewModels;
using Modelr.App.ViewModels.Lab;
using Modelr.App.Views.Lab;
using Modelr.Client.Lab;
using Modelr.Core.Jobs;
using Modelr.Core.Settings;
using Modelr.TestSupport;

namespace Modelr.App.Tests;

/// <summary>The Fight lab with an invented game: putting a hero together, and real fights through the real agent.</summary>
public sealed class LabPageTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "Modelr.Tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public Task AHeroIsPutTogetherWithTheGamesOwnRules() => TestApp.Run(async () =>
    {
        await using UiHarness ui = await OpenAsync(null);
        ui.Text("BuildTitle").Should().Be("Paper Knights 2.1");
        Hero(ui).Name.Should().Be("Sir Fold");
        Number(ui, "Attack").Should().Be("110K");
        ui.Picture("lab-gear");

        // A better sword: more power on it, and a second bonus.
        ui.Type("BonusValueBox", "12");
        await ui.UntilAsync(() => Number(ui, "Attack") == "112K", "the rules have answered");
        Lab(ui).Numbers.Single(n => n.Name == "Attack").Change.Should().Be("+2%");
        ui.Click("AddBonusButton");
        await ui.UntilAsync(() => Hero(ui).Gear[0].Bonuses.Count == 2 && Lab(ui).Gear.Bonuses.Count == 2, "it has two");
        Hero(ui).Gear[0].Bonuses[1].Stat.Should().Be("Haste", "it is all this piece can still have");
        ui.Named<Button>("AddBonusButton").IsEffectivelyEnabled.Should().BeFalse("it is full");
        ui.Click(ui.Window.GetVisualDescendants().OfType<Button>().Last(b => b.Name == "RemoveBonusButton"));
        await ui.UntilAsync(() => Lab(ui).Gear.Bonuses.Count == 1, "one is gone");
        Hero(ui).Gear[0].Bonuses.Should().Equal([new LabBonus("Power", 12)], "the one that was not removed");
        ui.Click(ui.Window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "SlotButton" && b.DataContext is LabSlotViewModel { Slot: "Head" }));
        await ui.UntilAsync(() => Lab(ui).Gear.Level.Value == 5, "the hat is shown");
        ui.Named<ComboBox>("RarityBox").Items.Count.Should().Be(2);
        // Any of them, also the first: a button on a row is found by its name.
        ui.Click("SlotButton");
        await ui.UntilAsync(() => Lab(ui).Gear.Level.Value == 8, "the sword again");

        ui.Click("GoalsTab");
        ui.Click("ExampleGoalButton");
        await ui.UntilAsync(() => Lab(ui).Goals.Goals.Count > 0, "there is a goal");
        ui.Click("RemoveGoalButton");
        ui.Click("AddGoalButton");
        await ui.UntilAsync(() => Lab(ui).Goals.Goals.Count == 1, "one of its own");
        ui.Named<ComboBox>("GoalBox").SelectedItem = Lab(ui).Goals.Goals[0].Number.Options.Single(o => o.Id == "Power");
        ui.Type("GoalLeastBox", "15");
        ui.Click("FitButton");
        await ui.UntilAsync(() => ui.Text("FitMessage").Length > 0, "it says how it went");
        ui.Text("FitMessage").Should().Contain("All goals are met");
        Hero(ui).Gear[0].Bonuses[0].Value.Should().Be(15);
        ui.Picture("lab-goals");

        ui.Click("TalentsTab");
        await ui.UntilAsync(() => ui.Text("TalentsLeft") == "8 points left", "its points are counted");
        ClickTalent(ui, "Origami");
        await ui.UntilAsync(() => ui.Text("TalentsLeft") == "7 points left", "one is spent");
        ClickTalent(ui, "Confetti");
        Hero(ui).PointsIn("Confetti").Should().Be(0, "its rival is taken");
        ui.Text("TalentAbout").Should().Contain("Not together with Origami");
        ui.Picture("lab-talents");
        ClickTalent(ui, "Crease", MouseButton.Right);
        await ui.UntilAsync(() => ui.Text("TalentsLeft") == "9 points left", "one is back");
        Hero(ui).Talents.Should().Equal([new LabPoints("Crease", 1)], "Origami can't be reached any more");
        ui.Click("ClearTalentsButton");
        await ui.UntilAsync(() => ui.Text("TalentsLeft") == "10 points left", "all are back");

        ui.Click("SkillsTab");
        ComboBox second = ui.Window.GetVisualDescendants().OfType<ComboBox>().Last(b => b.Name == "SkillBox");
        second.Items.OfType<LabChoice>().Select(c => c.Name).Should().Equal(["Nothing", "Paper Glide"], "one is on the other key, and one needs a higher level");
        second.SelectedItem = second.Items[1];
        await ui.UntilAsync(() => Hero(ui).Skills.Count == 2, "it has two skills");
        ui.Picture("lab-skills");

        ui.Click("RulesTab");
        ui.Type("sharp", "200");
        await ui.UntilAsync(() => Number(ui, "Attack") == "230K", "the rule counts");
        ui.Picture("lab-rules");
        ui.Click("ResetRulesButton");
        await ui.UntilAsync(() => Number(ui, "Attack") == "115K", "the game's own again");
    });

    [Fact]
    public Task HeroesAndSetupsAreKeptCopiedAndPasted() => TestApp.Run(async () =>
    {
        await using UiHarness ui = await OpenAsync(null);
        string copied = "";
        Lab(ui).Copy = text => Task.FromResult(copied = text);
        Lab(ui).Paste = () => Task.FromResult<string?>(copied);

        string save = Path.Combine(_folder, "my knight.json");
        await File.WriteAllTextAsync(save, PaperKnightsBuild.Save);
        Lab(ui).AskForSave = () => Task.FromResult<string?>(save);
        ui.Click("OpenSaveButton");
        await ui.UntilAsync(() => Hero(ui).Name == "my knight" && Number(ui, "Attack") == "130K", "the hero of the save is here");

        ui.Type("KeepNameBox", "Mine");
        ui.Click("KeepHeroButton");
        await ui.UntilAsync(() => Hero(ui).Name == "Mine", "it is kept");
        ui.Click("CopySetupButton");
        ui.Click("StartOverButton");
        await ui.UntilAsync(() => Hero(ui).Name == "Sir Fold", "it starts afresh");
        Ask(ui, "Best");
        await ui.UntilAsync(() => Lab(ui).Question.Tries.Count == 2, "there are pieces to try");
        Lab(ui).Question.Tries.Single(t => t.Slot == "Head").Pieces.Select(p => p.Text).Should().Contain("Spare: Plain Hat 9, Health");
        ui.Click(Toggle(ui, "HandThe squire: Hand"));
        await ui.UntilAsync(() => ui.Text("SetupCount") == "2", "as it is, and with the other sword");
        ui.Picture("lab-best");

        ui.Click("PasteSetupButton");
        await ui.UntilAsync(() => Hero(ui).Name == "Mine", "the copied setup is back");
        await ui.UntilAsync(() => ui.Named<Button>("ForgetHeroButton").IsEffectivelyVisible, "it is a kept one");
        ui.Click("ForgetHeroButton");
        await ui.UntilAsync(() => ui.Host.Lab.Kept.Count == 0, "it is forgotten");
        copied = "a shopping list";
        ui.Click("PasteSetupButton");
        await ui.UntilAsync(() => ui.Text("LabProblem").Contains("isn't a setup"), "it says so");
    });

    [Fact]
    public Task FightsRunAndTheirResultsAreReadable() => TestApp.Run(async () =>
    {
        await using LocalAgent agent = await LocalAgent.StartAsync();
        await using UiHarness ui = await OpenAsync(agent);
        Ask(ui, "Step");
        await ui.UntilAsync(() => ui.Text("SetupCount") == "5", "a rule in five steps");
        ui.Type("StepFromBox", "60");
        ui.Type("StepToBox", "140");
        ui.Type("StepCountBox", "3");
        ui.Type("TypedLevelBox", "70");
        ui.Click("AddLevelButton");
        await ui.UntilAsync(() => ui.Text("LevelCount") == "2", "two levels");
        ui.Type("TypedLevelBox", "999");
        ui.Named<Button>("OnlyLevelButton").IsEffectivelyEnabled.Should().BeFalse("there is no such level");
        ui.Type("TypedLevelBox", "60");
        ui.Click("OnlyLevelButton");
        await ui.UntilAsync(() => ui.Text("LevelCount") == "1" && ui.Text("SetupCount") == "3", "only that one");
        ui.Picture("lab-step");
        await ui.ClickWhenReadyAsync("RunButton");
        await ui.UntilAsync(() => Lab(ui).IsResults, "it is sent");
        await ui.UntilAsync(() => ui.Host.Lab.Run is { IsDone: true }, "it is fought", seconds: 90);
        // A fight that breaks is only counted here. Why it did is in the job's own output, which is gone once this ends.
        foreach (LabJob job in ui.Host.Lab.Run!.Entries.SelectMany(e => e.Jobs).Where(j => j.Score is not { Broken: 0 }))
            Assert.Fail(string.Join("\n", (await agent.Client().JobAsync(job.Id, CancellationToken.None)).Lines));
        ui.Text("InShort").Should().Contain("Sharpness").And.Contain("Tower floor 60");
        Lab(ui).Results.Tables[0].Rows.Select(r => r.Name).Should().Equal("60", "100", "140");
        ui.Named<LabChart>("Chart").Lines[0].Points.Select(p => p.Rate).Should().BeInAscendingOrder("sharper is stronger");
        ui.Picture("lab-results");

        string copied = "";
        Lab(ui).Copy = text => Task.FromResult(copied = text);
        ui.Click("CopyResultsButton");
        copied.Should().Contain("Paper Knights 2.1").And.Contain("140 | ");

        await ui.ClickWhenReadyAsync("MoreFightsButton");
        await ui.UntilAsync(() => ui.Host.Lab.Run is { IsDone: false, Fights: 200 }, "more are sent");
        ui.Click("StopRunButton");
        await ui.UntilAsync(() => ui.Host.Lab.Run is { IsDone: true }, "they are stopped");
        ui.Host.Lab.Run!.Entries.Should().OnlyContain(e => e.Score.Fights >= 100, "what was there stays");
        (await agent.Client().JobsAsync(CancellationToken.None)).Finished.Should().Contain(j => j.Job.State == JobState.Canceled);

        ui.Click("ChangeSetupButton");
        ui.Click("ShowLabResultsButton");
        ui.Click("OpenQueueButton");
        ui.Named<TabControl>("Tabs").SelectedIndex.Should().Be(MainWindowViewModel.QueueTab);
    });

    [Fact]
    public Task ABuildThatCantBeUsedSaysWhyAndNothingElseIsShown() => TestApp.Run(async () =>
    {
        await using UiHarness ui = UiHarness.Start(new AppSettings { Connection = UiHarness.Details });
        ui.Click("LabTab");
        ui.Picture("lab-empty");
        Lab(ui).AskForBuild = () => Task.FromResult<string?>(PaperKnightsBuild.Make(_folder, guide: ""));
        await ui.ClickWhenReadyAsync("ChooseBuildButton");
        await ui.UntilAsync(() => ui.Text("LabProblem").Contains("nothing for the Fight lab"), "it says why");
        Lab(ui).HasBuild.Should().BeFalse();
    });

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    private static LabViewModel Lab(UiHarness ui) => ((MainWindowViewModel)ui.Window.DataContext!).Lab;

    private static LabHero Hero(UiHarness ui) => ui.Host.Lab.Setup.Hero;

    private static string Number(UiHarness ui, string name) => Lab(ui).Numbers.SingleOrDefault(n => n.Name == name)?.Value ?? "";

    private static void Ask(UiHarness ui, string question) => ui.Click(Toggle(ui, question));

    private static ToggleButton Toggle(UiHarness ui, string id) => ui.Named<ToggleButton>(id);

    /// <summary>A real click where the tree draws it.</summary>
    private static void ClickTalent(UiHarness ui, string name, MouseButton button = MouseButton.Left)
    {
        LabTree tree = ui.Named<LabTree>("Tree");
        tree.BringIntoView();
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Point at = tree.TranslatePoint(tree.Place(tree.Talents.Single(t => t.Kind.Name == name)).At, ui.Window)!.Value;
        ui.Window.MouseMove(at);
        ui.Window.MouseDown(at, button);
        ui.Window.MouseUp(at, button);
        Dispatcher.UIThread.RunJobs();
    }

    private async Task<UiHarness> OpenAsync(LocalAgent? agent)
    {
        UiHarness ui = UiHarness.Start(new AppSettings { Connection = UiHarness.Details }, agent);
        ui.Click("LabTab");
        Lab(ui).AskForBuild = () => Task.FromResult<string?>(PaperKnightsBuild.Make(_folder));
        await ui.ClickWhenReadyAsync("ChooseBuildButton");
        await ui.UntilAsync(() => Lab(ui).HasBuild && Lab(ui).Numbers.Count > 0 && Lab(ui).Gear.Bonuses.Count > 0, "the build is open");
        return ui;
    }
}
