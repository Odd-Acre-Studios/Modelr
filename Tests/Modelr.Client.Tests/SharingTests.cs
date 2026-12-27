using Modelr.Core.Api;
using Modelr.Core.Diagnostics;
using Modelr.Core.Jobs;
using Modelr.Core.Modules;
using Modelr.Core.Settings;
using Modelr.TestSupport;

namespace Modelr.Client.Tests;

/// <summary>
/// The app and the command line open at once, on the same settings and record of results. Each "program" here has its own of
/// everything, as two real ones do, and shares only the files.
/// </summary>
public sealed class SharingTests : IDisposable
{
    private readonly string _folder = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "Modelr.Tests", Guid.NewGuid().ToString("N"))).FullName;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Index => Path.Combine(_folder, "results.json");

    [Fact]
    public async Task NeitherLosesWhatTheOtherRecorded()
    {
        ResultFiles[] programs = [.. Enumerable.Range(0, 4).Select(_ => new ResultFiles(Index))];
        foreach (ResultFiles program in programs)
            program.FolderOf("x").Should().BeNull(); // each has read it, empty

        await Task.WhenAll(programs.Select((program, p) => Task.Run(() =>
        {
            for (int i = 0; i < 40; i++)
            {
                program.SendTo($"folder {p}", [$"job-{p}-{i}"]);
                program.Remove([$"result-{p}-{i}"]);
            }
        }, Token)));

        foreach (ResultFiles program in programs.Append(new ResultFiles(Index)))
        {
            for (int p = 0; p < 4; p++)
            {
                Enumerable.Range(0, 40).Where(i => program.FolderOf($"job-{p}-{i}") != $"folder {p}").Should().BeEmpty("all of program {0}'s are there", p);
                Enumerable.Range(0, 40).Where(i => !program.IsRemoved($"result-{p}-{i}")).Should().BeEmpty();
            }
        }
    }

    [Fact]
    public void ASettingChangedInOneIsKeptWhenTheOtherChangesAnother()
    {
        string file = Path.Combine(_folder, "settings.json");
        Preferences app = Program(file), commands = Program(file);

        app.Change(s => s with { ResultsFolder = _folder }).Should().BeNull();
        commands.Change(s => s with { Models = new Dictionary<string, string> { ["voice"] = "chatterbox-v3" } }).Should().BeNull();
        app.Change(s => s with { StartWithWindows = true }).Should().BeNull();

        AppSettings saved = new AppSettingsFile(file).Load();
        saved.ResultsFolder.Should().Be(_folder);
        saved.Models.Should().Contain("voice", "chatterbox-v3");
        saved.StartWithWindows.Should().BeTrue();
        app.Current.Should().Be(saved);
    }

    [Fact]
    public async Task AResultBothSaveIsFetchedOnceAndTwoOfOneNameAreBothKept()
    {
        await using LocalAgent agent = await LocalAgent.StartAsync();
        using AgentClient client = agent.Client();
        (IReadOnlyList<JobView> queued, _) = await client.QueueAsync(new NewJob("fake")
        {
            Values = new Dictionary<string, string> { ["prompt"] = "a fox", ["name"] = "fox", ["count"] = "4" },
        }, Token);
        List<FileView> made = [];
        while (made.Count < 4)
        {
            await Task.Delay(50, Token);
            made = await client.FilesAsync(Token);
        }
        // Four of the same name, and every one wanted by both programs at the same moment.
        made = [.. made.Select(f => f with { Name = "fox.txt" })];
        ResultFiles app = new(Index), commands = new(Index);
        string here = Path.Combine(_folder, "here");

        string?[][] saved = await Task.WhenAll(new[] { app, commands }.Select(program =>
            Task.WhenAll(made.Select(file => Task.Run(() => program.SaveAsync(client, file, here, Token), Token)))));

        saved[0].Should().Equal(saved[1], "the second to come finds what the first saved");
        saved[0].Should().OnlyHaveUniqueItems();
        Directory.GetFiles(here).Select(Path.GetFileName).Should().BeEquivalentTo("fox.txt", "fox-2.txt", "fox-3.txt", "fox-4.txt");
        Directory.GetFiles(here).Select(File.ReadAllText).Should().OnlyContain(text => text == "a fox");
        Directory.GetFiles(_folder, "*.saving-*").Should().BeEmpty("nothing is left behind");
    }

    /// <summary>All of it without a window: what a command line does to make something and get it here.</summary>
    [Fact]
    public async Task SomethingIsMadeAndSavedWithoutTheApp()
    {
        await using LocalAgent agent = await LocalAgent.StartAsync();
        using AgentClient client = agent.Client();
        DiagLog log = new(new Quiet(), new LogRedactor());
        Preferences preferences = Program(Path.Combine(_folder, "settings.json"));
        var files = new ResultFiles(Index);
        var making = new Making(preferences, files, log);
        var keeper = new ResultKeeper(preferences, files, log);
        ModuleView fake = (await client.ModulesAsync(Token)).Single(m => m.Id == "fake");
        string picture = Path.Combine(_folder, "Pelt.png"), reports = Path.Combine(_folder, "reports");
        File.WriteAllBytes(picture, [1, 2, 3]);
        List<string> said = [];

        MakeOutcome outcome = await making.MakeAsync(client, new MakeRequest(fake.Description!)
        {
            Values = new Dictionary<string, string> { ["prompt"] = "one\ntwo" }, // the rest left out: their defaults
            Files = new Dictionary<string, FileChoice> { ["picture"] = FileChoice.Pc(picture) },
            SaveTo = reports,
            Model = Readiness.ModelFor(fake, wanted: null),
        }, said.Add, Token);

        (outcome.Message, outcome.IsProblem, outcome.Queued.Count).Should().Be(("Queued 2.", false, 2));
        said.Should().Equal("Sending Pelt.png to the Mac...");
        List<string> texts = [];
        foreach (JobView job in outcome.Queued)
        {
            JobDetailView now;
            do
            {
                await Task.Delay(50, Token);
                now = await client.JobAsync(job.Job.Id, Token);
            }
            while (now.Job.State is JobState.Queued or JobState.Running);
            now.Job.Model.Should().Be("quick");
            FileView file = (await client.FilesAsync(Token)).Single(f => f.JobId == job.Job.Id);
            (string? path, string? note) = await keeper.SaveAsync(client, file, Token);
            note.Should().BeNull();
            Path.GetDirectoryName(path).Should().Be(reports);
            texts.Add(File.ReadAllText(path!));
        }
        texts.Should().Equal("one", "two");
        Directory.GetFiles(reports).Select(Path.GetFileName).Should().BeEquivalentTo("pelt-fake.txt", "pelt-fake-2.txt");
    }

    /// <summary>With no connection nothing throws: the answer says so, and what a person typed wrongly is still told.</summary>
    [Fact]
    public async Task WithoutAConnectionTheAnswerSaysSo()
    {
        var control = new AgentControl(() => null, new DiagLog(new Quiet(), new LogRedactor()));
        (await control.PauseAsync(true)).Should().Be(new Answer<bool>(false, Lost: true));
        (await control.LimitDownloadsAsync("lots")).Problem.Should().StartWith("The download limit should be");
        using var nobody = new AgentClient(1);
        (await new AgentControl(() => nobody, new DiagLog(new Quiet(), new LogRedactor())).CheckForUpdateAsync()).Lost.Should().BeTrue();
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static Preferences Program(string settings) => new(new AppSettingsFile(settings), new DiagLog(new Quiet(), new LogRedactor()));

    private sealed class Quiet : IDiagSink
    {
        public void Write(DiagLevel level, string scope, string message)
        {
        }
    }
}
