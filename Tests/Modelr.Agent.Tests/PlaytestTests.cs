using System.IO.Compression;
using System.Net.Http.Json;
using System.Text.Json;
using Modelr.Core.Api;
using Modelr.Core.Jobs;
using Modelr.Modules.Playtest;

namespace Modelr.Agent.Tests;

/// <summary>
/// The playtest module through the real agent, with a fake game: a real program in a real zip. What the game does is in the
/// scenario; see Modelr.FakeTool.
/// </summary>
public sealed class PlaytestTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task EveryRunIsInTheReport()
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        JobDetailView job = await PlayAsync(agent, "", runs: 5);

        job.Job.State.Should().Be(JobState.Succeeded, job.Job.Message);
        job.Results.Select(r => Path.GetExtension(r.Name)).Should().BeEquivalentTo(".html", ".zip");
        job.Lines.Should().Contain("It works, and the same seed plays the same way.");
        string page = await PageAsync(agent, job);
        page.Should().Contain("Test Game 1.2").And.Contain("5 of 5 runs").And.Contain("<td>cleared</td><td>2</td><td>40%</td>");
        page.Should().Contain("<td>Kills</td><td>10</td><td>30</td><td>30</td><td>50</td>", "seeds 1 to 5 have ten kills each more than the last");
        JsonElement data = await DataAsync(agent, job);
        data.GetProperty("runs").EnumerateArray().Select(r => r.GetProperty("seed").GetInt32()).Should().Equal(1, 2, 3, 4, 5);
    }

    [Fact]
    public async Task ACrashOnlyCostsItsOwnRun()
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        JobDetailView job = await PlayAsync(agent, "crash2 silent3", runs: 4);

        job.Job.State.Should().Be(JobState.Succeeded, job.Job.Message);
        job.Lines.Should().Contain(l => l.StartsWith("2 of 4 runs worked"));
        (await PageAsync(agent, job)).Should().Contain("The game crashed (it ended with 139).").And.Contain("The game ended without a result.");
        using ZipArchive zip = await ZipAsync(agent, job);
        using var log = new StreamReader(zip.GetEntry("seed-2.log")!.Open());
        (await log.ReadToEndAsync(Token)).Should().Contain("NullReferenceException in Dragon.Update");
    }

    [Fact]
    public async Task AFrozenRunIsStoppedHoweverMuchItSays()
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        Module(agent).Patience = TimeSpan.FromSeconds(2);
        JobDetailView job = await PlayAsync(agent, "freeze2", runs: 3);

        job.Job.State.Should().Be(JobState.Succeeded, job.Job.Message);
        job.Lines.Should().Contain(l => l.Contains("seed 2: It froze"));
    }

    [Theory]
    [InlineData("trial-refuse", "'moon=9' isn't something this game can test.")]
    [InlineData("trial-crash", "The game crashed (it ended with 139).")]
    public async Task AGameThatDoesntWorkIsFoundOutInTheShortTrial(string scenario, string why)
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        JobDetailView job = await PlayAsync(agent, scenario, runs: 100);

        job.Job.State.Should().Be(JobState.Failed);
        job.Job.Message.Should().StartWith("The game didn't get through a short first run.").And.Contain(why);
        job.Lines.Should().NotContain(l => l.StartsWith("Run 1 "));
    }

    [Fact]
    public async Task ItGivesUpWhenNothingWorks()
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        JobDetailView job = await PlayAsync(agent, "crash", runs: 100);

        job.Job.State.Should().Be(JobState.Failed);
        job.Job.Message.Should().Contain("None of the runs worked").And.Contain("crashed");
        job.Lines.Count(l => l.StartsWith("Run ")).Should().BeLessThan(10);
        job.Results.Should().HaveCount(2, "the zip has what the game said");
    }

    [Fact]
    public async Task ItSaysSoWhenTheSameSeedPlaysDifferently()
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        JobDetailView job = await PlayAsync(agent, "trial-chance", runs: 1);
        job.Job.State.Should().Be(JobState.Succeeded, job.Job.Message);
        (await PageAsync(agent, job)).Should().Contain("The same seed doesn't play the same way.");
    }

    [Fact]
    public async Task WhatTheGameSaysIsShownAsTextAndNotAsPartOfThePage()
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        JobDetailView job = await PlayAsync(agent, "error", runs: 2);
        (await PageAsync(agent, job)).Should().Contain("the &lt;b&gt;dragon&lt;/b&gt; has no teeth").And.Contain("Seeds 1, 2:");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhatIsFinishedIsKeptWhenItIsStopped(bool heat)
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        string id = await QueueAsync(agent, "freeze3", runs: 3, copies: 1);
        await agent.LineAsync(id, "Run 2 of 3");
        if (heat)
            agent.Machine.Heat = 3;
        else
            await agent.PostAsync($"/jobs/{id}/cancel");

        JobDetailView job = await agent.FinishedAsync(id);
        job.Job.State.Should().Be(heat ? JobState.Failed : JobState.Canceled);
        job.Results.Should().HaveCount(2);
        (await PageAsync(agent, job)).Should().Contain("2 of 3 runs");
    }

    [Fact]
    public async Task ItPlaysFewerAtATimeWhenItGetsWarm()
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        agent.Machine.Heat = 1;
        await TestAgent.UntilAsync(() => Task.FromResult(agent.Host.Engine.Heat == 1), "the heat is read");
        JobDetailView job = await PlayAsync(agent, "", runs: 6, copies: 4);

        job.Job.State.Should().Be(JobState.Succeeded, job.Job.Message);
        job.Lines.Should().Contain("The Mac is getting warm: 2 at a time until it cools down.");
    }

    [Theory]
    [InlineData(8, null, 8)]
    [InlineData(8, 0, 8)]
    [InlineData(8, 1, 4)]
    [InlineData(1, 1, 1)]
    [InlineData(8, 2, 1)]
    public void TheWarmerTheFewer(int copies, int? heat, int expected) => PlaytestModule.Cooler(copies, heat).Should().Be(expected);

    [Theory]
    [InlineData("""{ "contract": 2, "name": "x", "platform": "HERE", "program": "GAME" }""", "newer Modelr")]
    [InlineData("""{ "contract": 0, "name": "x", "platform": "HERE", "program": "GAME" }""", "too old")]
    [InlineData("""{ "contract": 1, "name": "x", "platform": "amiga-68k", "program": "GAME" }""", "This build is for amiga-68k")]
    [InlineData("""{ "contract": 1, "name": "x", "platform": "HERE" }""", "which program to start")]
    [InlineData("""{ "contract": 1, "name": "x", "platform": "HERE", "program": "nothing" }""", "isn't in the zip")]
    [InlineData("""{ "contract": 1, "name": "x", "platform": "HERE", "program": "../../agent" }""", "isn't in the zip")]
    [InlineData("not json", "can't be read")]
    [InlineData(null, "This isn't a build for playtests")]
    public async Task ABuildItCantUseIsRefusedWithTheReason(string? manifest, string why)
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        JobDetailView job = await PlayAsync(agent, "", runs: 1, manifest: manifest?.Replace("HERE", GameBuild.Here).Replace("GAME", Program) ?? "");
        job.Job.State.Should().Be(JobState.Failed);
        job.Job.Message.Should().Contain(why);
    }

    [Fact]
    public async Task ADamagedZipIsRefusedWithTheReason()
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        string id = await QueueAsync(agent, "", runs: 1, zip: [1, 2, 3, 4]);
        (await agent.FinishedAsync(id)).Job.Message.Should().Contain("damaged");
    }

    private static string Program => "Modelr.FakeTool" + (OperatingSystem.IsWindows() ? ".exe" : "");

    private static PlaytestModule Module(TestAgent agent) => (PlaytestModule)agent.Host.Modules.Find("playtest")!.Module!;

    private static async Task<JobDetailView> PlayAsync(TestAgent agent, string scenario, int runs, int copies = 3, string? manifest = null) =>
        await agent.FinishedAsync(await QueueAsync(agent, scenario, runs, copies, Zip(manifest)));

    private static async Task<string> QueueAsync(TestAgent agent, string scenario, int runs, int copies = 3, byte[]? zip = null)
    {
        using HttpResponseMessage sent = await agent.Http.PostAsync("/files?name=game.zip", new ByteArrayContent(zip ?? Zip(null)), Token);
        FileView file = (await sent.Content.ReadFromJsonAsync<FileView>(ApiJson.Options, Token))!;
        var values = new Dictionary<string, string>
        {
            ["build"] = file.Id, ["name"] = "report", ["runs"] = $"{runs}", ["copies"] = $"{copies}", ["minutes"] = "5", ["scenario"] = scenario,
        };
        return (await agent.QueueAsync(new NewJob("playtest") { Values = values })).Single().Job.Id;
    }

    /// <summary>The fake game, zipped as a game's own build would be. An empty manifest leaves it out.</summary>
    private static byte[] Zip(string? manifest)
    {
        manifest ??= $$"""{ "contract": 1, "name": "Test Game", "version": "1.2", "platform": "{{GameBuild.Here}}", "program": "{{Program}}" }""";
        using var bytes = new MemoryStream();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (string file in Directory.EnumerateFiles(AppContext.BaseDirectory, "Modelr.FakeTool*"))
            {
                using Stream entry = zip.CreateEntry(Path.GetFileName(file)).Open();
                using FileStream from = File.OpenRead(file);
                from.CopyTo(entry);
            }
            if (manifest.Length > 0)
            {
                using var writer = new StreamWriter(zip.CreateEntry("playtest.json").Open());
                writer.Write(manifest);
            }
        }
        return bytes.ToArray();
    }

    private static Task<string> PageAsync(TestAgent agent, JobDetailView job) => agent.Http.GetStringAsync("/files/" + Result(job, ".html"), Token);

    private static async Task<ZipArchive> ZipAsync(TestAgent agent, JobDetailView job) =>
        new(new MemoryStream(await agent.Http.GetByteArrayAsync("/files/" + Result(job, ".zip"), Token)));

    private static async Task<JsonElement> DataAsync(TestAgent agent, JobDetailView job)
    {
        using ZipArchive zip = await ZipAsync(agent, job);
        await using Stream stream = await zip.GetEntry("results.json")!.OpenAsync(Token);
        return await JsonSerializer.DeserializeAsync<JsonElement>(stream, cancellationToken: Token);
    }

    private static string Result(JobDetailView job, string type) => job.Results.Single(r => r.Name.EndsWith(type, StringComparison.Ordinal)).Id;
}
