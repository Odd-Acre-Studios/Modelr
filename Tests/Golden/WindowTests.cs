using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Modelr.App.Tests;
using Modelr.App.ViewModels;
using Modelr.Core.Api;
using Modelr.Core.Jobs;
using Modelr.Core.Settings;
using Modelr.Platform;
using Modelr.TestSupport;

namespace Modelr.Golden;

/// <summary>
/// What the desktop app does with what a person does: what it sends the agent, says, saves on this PC and remembers. The real
/// window is clicked and the real agent answers, so nothing here depends on where the app keeps its logic.
/// </summary>
public sealed class WindowTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "Modelr.Tests", Guid.NewGuid().ToString("N"));

    private string Usual => Path.Combine(_root, "results");

    [Fact]
    public Task SeveralPromptsSeveralTimesWithSuggestedNames() => PlayAsync(async (ui, scene) =>
    {
        ui.TypeLines("prompt", "A red fox, sitting", "", "  the blue whale  ");
        ui.Type("HowManyBox", "2");
        await QueueAsync(ui);
        await SavedAsync(ui, 4);
        await scene.AddAsync("two prompts, twice each, no name typed");
    });

    [Fact]
    public Task WhatIsWrongIsSaidAndNothingIsQueued() => PlayAsync(async (ui, scene) =>
    {
        await QueueAsync(ui);
        await scene.AddAsync("an empty form");
        ui.Type("prompt", "a fox");
        ui.Type("name", "no/slashes");
        ui.Type("count", "9");
        await QueueAsync(ui);
        await scene.AddAsync("a name and a number it doesn't take");
        ui.Type("name", "fox");
        ui.Type("count", "1");
        ui.Type("HowManyBox", "0");
        await QueueAsync(ui);
        await scene.AddAsync("none at all");
        ui.Type("HowManyBox", "1");
        ui.Type("SaveToBox", "reports");
        await QueueAsync(ui);
        await scene.AddAsync("half a path to save to");
        File.WriteAllText(Path.Combine(_root, "in-the-way"), "x");
        ui.Type("SaveToBox", Path.Combine(_root, "in-the-way"));
        await QueueAsync(ui);
        await scene.AddAsync("a file where the folder should be");
    });

    [Fact]
    public Task AFileFromThisPcIsSentOnceAndNamesTheResult() => PlayAsync(async (ui, scene) =>
    {
        string mine = Path.Combine(_root, "Beaver Pelt.png"), wrong = Path.Combine(_root, "notes.txt");
        File.WriteAllBytes(mine, Modules.Fake.FakeModule.Picture);
        File.WriteAllText(wrong, "x");
        string chosen = wrong;
        Window(ui).Make.AskForFile = _ => Task.FromResult<string?>(chosen);
        ui.Click("SendFromPcButton");
        await scene.AddAsync("a file of the wrong type");
        chosen = mine;
        ui.Click("SendFromPcButton");
        ui.Type("prompt", "from my picture");
        await QueueAsync(ui);
        await SavedAsync(ui, 1);
        await scene.AddAsync("queued with a picture from this PC");
        ui.Type("prompt", "again");
        await QueueAsync(ui);
        await SavedAsync(ui, 2);
        await scene.AddAsync("and again");
    });

    [Fact]
    public Task ResultsAreSavedWhereAskedAndNeverOverAnotherFile() => PlayAsync(async (ui, scene) =>
    {
        string mine = Path.Combine(_root, "mine", "deeper");
        Directory.CreateDirectory(mine);
        File.WriteAllText(Path.Combine(mine, "fox.txt"), "here before");
        ui.Type("prompt", "a fox");
        ui.Type("name", "fox");
        ui.Type("SaveToBox", $"\"{mine}\"");
        await QueueAsync(ui);
        await SavedAsync(ui, 1);
        await scene.AddAsync("into a folder pasted with quotes, where the name is taken");
        ui.Type("SaveToBox", " ");
        await QueueAsync(ui);
        await SavedAsync(ui, 2);
        await scene.AddAsync("back to the usual folder");
        ui.Type("SaveToBox", mine);
        ui.Named<ComboBox>("do").SelectedItem = "parent-leave"; // takes two seconds
        await QueueAsync(ui);
        Directory.Delete(mine, recursive: true);
        File.WriteAllText(mine, "in the way");
        await ui.UntilAsync(() => Window(ui).Results.Message.Length > 0, "it says where it went");
        await scene.AddAsync("the folder goes away while it is made");
    });

    [Fact]
    public Task AModelIsChosenSetUpAndUsed() => PlayAsync(async (ui, scene) =>
    {
        ui.Named<ComboBox>("ModelChoice").SelectedIndex = 1;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        await scene.AddAsync("chosen", ui.Text("SetupPlan").ReplaceLineEndings("\n"));
        ui.Click("SetUpButton");
        await ui.UntilAsync(() => ui.Text("ModelState") == "Set up", "it is set up");
        await scene.AddAsync("set up");
        ui.Type("prompt", "which model?");
        ui.Named<ComboBox>("do").SelectedItem = "model";
        await QueueAsync(ui);
        await SavedAsync(ui, 1);
        await scene.AddAsync("used");
    });

    [Fact]
    public Task TheAgentSaysNoOrTheConnectionGoes() => PlayAsync(async (ui, scene) =>
    {
        ui.TypeLines("prompt", "one", "two", "three");
        int asked = 0;
        scene.Proxy.Instead = (how, where) => (how, where) == ("POST", "/jobs") && ++asked == 2
            ? (409, """{"message":"The disk is nearly full.","fields":{"prompt":"Not this one."}}""") : null;
        await QueueAsync(ui);
        await SavedAsync(ui, 1);
        await scene.AddAsync("no to the second of three");
        scene.Proxy.Instead = (how, where) => (how, where) == ("POST", "/jobs") ? (500, "") : null;
        await QueueAsync(ui);
        await scene.AddAsync("an answer that makes no sense");
        scene.Proxy.Instead = (how, where) => (how, where) == ("POST", "/jobs") ? (404, "") : null;
        await QueueAsync(ui);
        await scene.AddAsync("an agent too old to know the request");
        scene.Proxy.Instead = (how, where) => how == "POST" && where.StartsWith("/files", StringComparison.Ordinal) ? (507, """{"message":"The disk is full."}""") : null;
        string mine = Path.Combine(_root, "pelt.png");
        File.WriteAllBytes(mine, Modules.Fake.FakeModule.Picture);
        Window(ui).Make.AskForFile = _ => Task.FromResult<string?>(mine);
        ui.Click("SendFromPcButton");
        await QueueAsync(ui);
        await scene.AddAsync("a picture that can't be sent");
    });

    [Fact]
    public Task TheQueueIsPausedReorderedCanceledAndCleared() => PlayAsync(async (ui, scene) =>
    {
        ui.Click("QueueTab");
        ui.Click("PauseButton");
        await ui.UntilAsync(() => Window(ui).Queue.IsPaused, "it pauses");
        ui.Click("MakeTab");
        ui.TypeLines("prompt", "first", "second", "third");
        ui.Named<ComboBox>("do").SelectedItem = "sleep";
        await QueueAsync(ui);
        ui.Click("QueueTab");
        await ui.UntilAsync(() => Titles(ui).Count == 3, "they wait");
        ui.Click(Job(ui, "WaitingList", "first", "MoveDownButton"));
        await ui.UntilAsync(() => Titles(ui)[0] == "second", "the first moved down");
        ui.Click(Job(ui, "WaitingList", "third", "MoveUpButton"));
        await ui.UntilAsync(() => Titles(ui)[1] == "third", "the last moved up");
        ui.Click(Job(ui, "WaitingList", "first", "CancelWaitingButton"));
        await ui.UntilAsync(() => Titles(ui).Count == 2, "one is canceled");
        await scene.AddAsync("paused, moved about and one canceled", Titles(ui));
        ui.Click("PauseButton");
        await ui.UntilAsync(() => Window(ui).Queue.Running is not null, "it goes on");
        ui.Click("CancelRunningButton");
        await ui.UntilAsync(() => Window(ui).Queue.Running?.Title.EndsWith("third", StringComparison.Ordinal) == true, "the next runs");
        ui.Click("CancelRunningButton");
        await ui.UntilAsync(() => Window(ui).Queue is { Running: null, Finished.Count: 3 }, "nothing is left");
        await scene.AddAsync("continued, and both canceled as they ran");
        ui.Click(Job(ui, "FinishedList", "second", "RemoveFinishedButton"));
        await ui.UntilAsync(() => Window(ui).Queue.Finished.Count == 2, "one is removed");
        ui.Click("ClearFinishedButton");
        await ui.UntilAsync(() => Window(ui).Queue.Finished.Count == 0, "all are cleared");
        await scene.AddAsync("one removed, then the rest");
    });

    [Fact]
    public Task ResultsAreRemovedDeletedAndNeverFetchedAgain() => PlayAsync(async (ui, scene) =>
    {
        // One at a time, so they are always in the same order.
        foreach ((string prompt, int count) in new[] { "one", "two", "three" }.Select((p, i) => (p, i + 1)))
        {
            ui.Click("MakeTab");
            ui.Type("prompt", prompt);
            await QueueAsync(ui);
            await SavedAsync(ui, count);
        }
        ui.Click("ResultsTab");
        ui.Click(Result(ui, "one", "RemoveResultButton"));
        await scene.AddAsync("one taken off the list");
        ui.Click(Result(ui, "two", "DeleteOnMacButton"));
        await ui.UntilAsync(() => Window(ui).Results.Results.Any(r => !r.OnMac), "it is deleted there");
        await scene.AddAsync("two deleted on the Mac");
        File.Delete(Path.Combine(Usual, "three.txt"));
        await ui.UntilAsync(() => Window(ui).Results.Results.Count == 1, "it goes from the list");
        await scene.AddAsync("three deleted from the folder");
        ui.Click("MakeTab");
        ui.Type("prompt", "four");
        await QueueAsync(ui);
        await SavedAsync(ui, 2);
        await scene.AddAsync("another made: none of those come back");
        ui.Click("ResultsTab");
        ui.Click("FreeMacButton");
        string question = Window(ui).Results.Question!;
        ui.Click("ConfirmResultsButton");
        await ui.UntilAsync(() => Window(ui).Results.Results.All(r => !r.OnMac), "the Mac has room again");
        await scene.AddAsync("room made on the Mac", question);
    });

    [Fact]
    public Task TheAgentsSettingsAndUpdatesFromTheSettingsPage() => PlayAsync(async (ui, scene) =>
    {
        ui.Click("SettingsTab");
        await ui.UntilAsync(() => ui.Text("TokenText").Length > 0 && Window(ui).DownloadLimit.Length > 0, "they are read");
        ui.Type("DownloadLimitBox", "lots");
        ui.Click("SaveDownloadLimitButton");
        await ui.UntilAsync(() => Window(ui).ProblemText is not null, "it says what is wrong");
        await scene.AddAsync("a limit that isn't a number", Window(ui).ProblemText!);
        ui.Click("DismissProblemButton");
        ui.Type("DownloadLimitBox", "50");
        ui.Click("SaveDownloadLimitButton");
        await scene.SentAsync(ui, "PUT /settings");
        ui.Type("TokenBox", "hf_notarealtoken");
        ui.Click("SaveTokenButton");
        await ui.UntilAsync(() => ui.Text("TokenText").StartsWith("A token is saved", StringComparison.Ordinal), "it is saved");
        ui.Click("RemoveTokenButton");
        await ui.UntilAsync(() => ui.Text("TokenText").Contains("need a free", StringComparison.Ordinal), "it is gone");
        await scene.AddAsync("the download limit, and the token saved and removed");
        ui.Click("CheckAgentButton");
        await ui.UntilAsync(() => ui.Text("AgentText").Contains("9.9.9, ready to install", StringComparison.Ordinal), "it finds it");
        ui.Click("UpdateAgentButton");
        await ui.UntilAsync(() => ui.Text("AgentText").Contains("The update didn't go in", StringComparison.Ordinal), "it says why not");
        await scene.AddAsync("an agent update that fails",
            ui.Text("AgentText").Replace(Agent.AgentHost.Version, "<version>", StringComparison.Ordinal).ReplaceLineEndings("\n"));
    }, offered: "9.9.9");

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private Task PlayAsync(Func<UiHarness, Scene, Task> play, string? offered = null,
        [System.Runtime.CompilerServices.CallerMemberName] string name = "") => TestApp.Run(async () =>
    {
        Directory.CreateDirectory(Usual);
        await using LocalAgent agent = await LocalAgent.StartAsync(offered);
        using var proxy = new HoldingProxy(agent.Port);
        await using UiHarness ui = UiHarness.Start(new AppSettings { Connection = UiHarness.Details, ResultsFolder = Usual }, agentPort: proxy.Port);
        await ui.UntilAsync(() => ui.Text("LinkText") == "Connected to the Mac" && Window(ui).Make.Modules.Count > 0, "it connects");
        ui.Click("MakeTab");
        ui.Click(ui.Named<ListBox>("ModuleList").GetVisualDescendants().OfType<ListBoxItem>()
            .First(i => ((ModuleItemViewModel)i.DataContext!).Name == "Fake"));
        using AgentClient direct = agent.Client();
        var scene = new Scene(ui, proxy, direct, _root);
        await play(ui, scene);
        await Golden.CheckAsync(scene.ToString(), name);
    });

    /// <summary>Clicks Queue and waits until it has said how it went.</summary>
    private static async Task QueueAsync(UiHarness ui)
    {
        await ui.ClickWhenReadyAsync("QueueButton");
        await ui.UntilAsync(() => ui.Named<Control>("QueueButton").IsEffectivelyEnabled, "it is done queuing");
    }

    private static Task SavedAsync(UiHarness ui, int count) =>
        ui.UntilAsync(() => Window(ui).Results.Results.Count(r => r.IsSaved) == count, $"{count} saved");

    private static MainWindowViewModel Window(UiHarness ui) => (MainWindowViewModel)ui.Window.DataContext!;

    private static List<string> Titles(UiHarness ui) => [.. Window(ui).Queue.Waiting.Select(w => w.Title.Split(": ")[1])];

    private static Button Job(UiHarness ui, string list, string prompt, string button) => ui.Named<ItemsControl>(list).GetVisualDescendants()
        .OfType<Button>().First(b => b.Name == button && b.DataContext is JobRowViewModel job && job.View.Job.Values["prompt"] == prompt);

    private static Button Result(UiHarness ui, string prompt, string button) => ui.Named<ItemsControl>("ResultList").GetVisualDescendants()
        .OfType<Button>().First(b => b.Name == button && b.DataContext is ResultViewModel result && result.File.About == prompt);

    /// <summary>Everything that can be seen from outside, after each thing a person did.</summary>
    private sealed class Scene
    {
        private readonly Transcript _text = new();
        private readonly ConcurrentQueue<string> _sent = new();
        private readonly UiHarness _ui;
        private readonly AgentClient _agent;
        private readonly string _root;
        private int _fetched;

        public Scene(UiHarness ui, HoldingProxy proxy, AgentClient agent, string root)
        {
            (_ui, Proxy, _agent, _root) = (ui, proxy, agent, root);
            proxy.Seen = (how, where, body) =>
            {
                // What only looks is asked as often as it takes; fetching a result should happen once.
                if (how == "GET" && where.StartsWith("/files/", StringComparison.Ordinal))
                    Interlocked.Increment(ref _fetched);
                else if (how != "GET")
                    _sent.Enqueue($"{how} {where} {(where.StartsWith("/files", StringComparison.Ordinal) && how == "POST" ? $"<{body.Length} bytes>" : Encoding.UTF8.GetString(body))}".TrimEnd());
            };
        }

        public HoldingProxy Proxy { get; }

        public Task SentAsync(UiHarness ui, string start) =>
            ui.UntilAsync(() => _sent.Any(s => s.StartsWith(start, StringComparison.Ordinal)), start + " is sent");

        public async Task AddAsync(string did, params IEnumerable<string> shown)
        {
            MainWindowViewModel window = Window(_ui);
            JobsView jobs = await Task.Run(() => _agent.JobsAsync(CancellationToken.None));
            List<string> sent = [];
            while (_sent.TryDequeue(out string? one))
                sent.Add(one);
            _text.Add("# " + did, shown.Select(Tidy));
            _text.Add("sent to the agent", sent.Select(Tidy));
            _text.Add("Make says", [Tidy(window.Make.Message), .. window.Make.Inputs.Where(i => i.Problem is not null).Select(i => $"{i.Input.Id}: {Tidy(i.Problem!)}"),
                .. window.Make.SaveToProblem is { } problem ? new[] { "save to: " + Tidy(problem) } : []]);
            _text.Add("Results says", [Tidy(window.Results.Message), .. window.Results.Results.Select(r => $"{r.Name}: {r.Where}, {r.File.About}").Order(StringComparer.Ordinal)]);
            _text.Add("jobs on the Mac", jobs.Queued.Concat(jobs.Finished).Where(j => j.Job.State != JobState.Running)
                .Select(j => $"{j.Job.Kind} {j.Job.Module} {j.Job.Model} {j.Job.State}: {string.Join(", ", j.Job.Values.OrderBy(v => v.Key, StringComparer.Ordinal).Where(v => v.Key != "picture").Select(v => $"{v.Key}={v.Value}"))}")
                .Order(StringComparer.Ordinal));
            _text.Add($"on this PC, after fetching {Volatile.Read(ref _fetched)}", Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories)
                .Select(f => $"{Tidy(f)}: {(Path.GetExtension(f) == ".png" ? "a picture" : File.ReadAllText(f))}").Order(StringComparer.Ordinal));
            AppSettings saved = _ui.Store.Saved;
            _text.Add("remembered", Tidy(JsonSerializer.Serialize(new { saved.Models, saved.SaveTo }).Replace(@"\\", @"\", StringComparison.Ordinal)));
        }

        public override string ToString() => _text.ToString();

        private string Tidy(string text) => text.Replace(_root, "<folder>", StringComparison.OrdinalIgnoreCase);
    }
}
