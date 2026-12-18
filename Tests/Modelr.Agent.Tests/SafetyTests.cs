using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.ServerSentEvents;
using System.Text;
using System.Text.Json;
using Modelr.Agent.Mac;
using Modelr.Core.Api;
using Modelr.Core.Jobs;
using Modelr.Core.Settings;

namespace Modelr.Agent.Tests;

/// <summary>Who may use the agent, what it gives away, and when it holds back.</summary>
public sealed class SafetyTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ItListensOnThisComputerOnly()
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        agent.Host.Addresses.Should().ContainSingle().Which.Should().StartWith("http://127.0.0.1:");
    }

    [Theory]
    [InlineData("Host", "evil.example.invalid")]
    [InlineData("Host", "192.0.2.1:5280")]
    [InlineData("Origin", "https://evil.example.invalid")]
    [InlineData("Origin", "null")]
    public async Task AWebPageCantUseIt(string header, string value)
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/status");
        request.Headers.TryAddWithoutValidation(header, value).Should().BeTrue();
        (await agent.Http.SendAsync(request, Token)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task NothingItSaysNamesTheUser()
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        JobDetailView job = await agent.RunFakeAsync();

        // The fake tool prints the full path it saved to, as real ones do, and here that is in the user's folder.
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        job.Lines.Should().ContainSingle(l => l.StartsWith("Saved ", StringComparison.Ordinal)).Which.Should().NotContain(home);
        agent.Sink.Text.Should().NotContain(home);
        JsonSerializer.Serialize(job.Results, ApiJson.Options).Should().NotContain("output", "results go by id, not path");
    }

    [Fact]
    public async Task ASecretCanBeSavedAndRemovedButNeverReadBack()
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        const string Token = "hf_notarealtoken";
        using HttpResponseMessage saved = await agent.Http.PutAsJsonAsync("/secrets/huggingface", new SecretValue(Token), ApiJson.Options, TestContext.Current.CancellationToken);
        saved.EnsureSuccessStatusCode();

        (await agent.GetAsync<List<string>>("/secrets")).Should().Equal("huggingface");
        agent.Host.Secrets.Read("huggingface").Should().Be(Token);
        string everything = (await saved.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)) + await agent.Http.GetStringAsync("/secrets", TestContext.Current.CancellationToken)
            + await agent.Http.GetStringAsync("/status", TestContext.Current.CancellationToken) + agent.Sink.Text;
        everything.Should().NotContain(Token);
        if (!OperatingSystem.IsWindows())
            File.GetUnixFileMode(Path.Combine(agent.Folder, "secrets", "huggingface")).Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite);

        (await agent.Http.PutAsJsonAsync("/secrets/huggingface", new SecretValue("two words"), ApiJson.Options, TestContext.Current.CancellationToken))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await agent.Http.PutAsJsonAsync("/secrets/..%2Fescape", new SecretValue(Token), ApiJson.Options, TestContext.Current.CancellationToken))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await agent.Http.DeleteAsync("/secrets/huggingface", TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        (await agent.GetAsync<List<string>>("/secrets")).Should().BeEmpty();
    }

    [Fact]
    public async Task BadValuesAreRefusedWithAReasonForEach()
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        var values = new Dictionary<string, string> { ["name"] = "../up", ["count"] = "9", ["picture"] = new('a', 32) };
        using HttpResponseMessage response = await agent.PostAsync("/jobs", new NewJob("fake") { Values = values });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        ApiProblem problem = (await response.Content.ReadFromJsonAsync<ApiProblem>(ApiJson.Options, Token))!;
        problem.Fields!.Keys.Should().BeEquivalentTo("prompt", "name", "count", "picture");
        (await agent.GetAsync<JobsView>("/jobs")).Queued.Should().BeEmpty();
    }

    [Theory]
    [InlineData("{")]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("""{"module":"fake","values":null}""")]
    [InlineData("""{"module":"fake","kind":7}""")]
    [InlineData("""{"module":"nothing-like-this"}""")]
    public async Task ARequestThatMakesNoSenseIsAnsweredNotCrashedOn(string body)
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using HttpResponseMessage response = await agent.Http.PostAsync("/jobs", content, Token);
        ((int)response.StatusCode).Should().BeInRange(400, 499);
        agent.Sink.Text.Should().NotContain("[Error]");
    }

    [Fact]
    public async Task AFileFromThePcIsUsedByIdAndItsNameCantChooseAFolder()
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        using HttpResponseMessage sent = await agent.Http.PostAsync(
            "/files?name=" + Uri.EscapeDataString("../../../escape.png"), new ByteArrayContent([1, 2, 3, 4, 5]), Token);
        FileView file = (await sent.Content.ReadFromJsonAsync<FileView>(ApiJson.Options, Token))!;
        (file.Name, file.Bytes).Should().Be(("escape.png", 5L));
        Directory.EnumerateFiles(agent.Host.Folders.Inputs).Should().ContainSingle();

        (await agent.RunAsync(WithPicture(file.Id))).Job.State.Should().Be(JobState.Succeeded);

        using var part = new HttpRequestMessage(HttpMethod.Get, "/files/" + file.Id) { Headers = { Range = new RangeHeaderValue(1, 2) } };
        using HttpResponseMessage piece = await agent.Http.SendAsync(part, Token);
        piece.StatusCode.Should().Be(HttpStatusCode.PartialContent);
        (await piece.Content.ReadAsByteArrayAsync(Token)).Should().Equal(2, 3);
    }

    [Fact]
    public async Task AFileOfTheWrongTypeIsRefused()
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        string text = (await agent.RunFakeAsync()).Results.Single().Id;
        using HttpResponseMessage response = await agent.PostAsync("/jobs", WithPicture(text));
        (await response.Content.ReadAsStringAsync(Token)).Should().Contain("This takes png files.");
    }

    [Fact]
    public async Task TooMuchHeatStopsTheJobAndPausesTheQueue()
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        string id = await agent.QueueFakeAsync("sleep");
        string next = await agent.QueueFakeAsync();
        await agent.LineAsync(id, "sleeping");

        agent.Machine.Heat = 2;

        Job job = (await agent.FinishedAsync(id)).Job;
        (job.State, job.Message).Should().Be((JobState.Failed, "The Mac got too hot (level 2). The job was stopped."));
        job.HighestHeat.Should().Be(2);
        agent.Sink.Text.Should().Contain("heat level went from 0 to 2").And.Contain("(highest heat level 2)");
        StatusView status = await agent.GetAsync<StatusView>("/status");
        (status.Heat, status.Queue.Paused, status.Queue.Reason).Should().Be((2, true, "The Mac got too hot (level 2)."));
        (await agent.JobAsync(next)).Job.State.Should().Be(JobState.Queued);

        agent.Machine.Heat = 0;
        await TestAgent.UntilAsync(async () => (await agent.GetAsync<StatusView>("/status")).Heat == 0, "it cools down");
        await agent.PostAsync("/queue/resume");
        (await agent.FinishedAsync(next)).Job.State.Should().Be(JobState.Succeeded);
    }

    [Fact]
    public async Task ItWaitsForTheProgramsInItsSettings()
    {
        await using TestAgent agent = await TestAgent.StartAsync(machine: new FakeMachine { Running = "benchmark.py" });
        var settings = new AgentSettings { WaitForPrograms = ["benchmark.py"] };
        (await agent.Http.PutAsJsonAsync("/settings", settings, ApiJson.Options, Token)).EnsureSuccessStatusCode();

        string id = await agent.QueueFakeAsync();
        await TestAgent.UntilAsync(async () =>
            (await agent.GetAsync<StatusView>("/status")).Queue.Reason == "Waiting for benchmark.py to finish.", "it says so");
        (await agent.JobAsync(id)).Job.State.Should().Be(JobState.Queued);

        agent.Machine.Running = null;
        (await agent.FinishedAsync(id)).Job.State.Should().Be(JobState.Succeeded);
    }

    [Fact]
    public async Task LanguageModelsAreUnloadedForAModuleThatNeedsTheMemory()
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        agent.Models.Loaded = ["a-model"];
        (await agent.RunFakeAsync()).Lines[0].Should().Be("Unloading a-model");
        agent.Models.Loaded.Should().BeEmpty();
    }

    [Fact]
    public async Task LiveUpdatesShowAJobFromStartToFinish()
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        using Stream stream = await agent.Http.GetStreamAsync("/events", Token);
        List<AgentEvent> seen = [];
        string? id = null;
        await foreach (SseItem<string> item in SseParser.Create(stream).EnumerateAsync(Token))
        {
            seen.Add(JsonSerializer.Deserialize<AgentEvent>(item.Data, ApiJson.Options)!);
            id ??= await agent.QueueFakeAsync();
            if (seen[^1].Job?.Job.State == JobState.Succeeded)
                break;
        }

        seen[0].Queue.Should().NotBeNull("the first says how things are");
        seen.Where(e => e.Job is not null).Select(e => e.Job!.Job.State).Distinct()
            .Should().Equal(JobState.Queued, JobState.Running, JobState.Succeeded);
        seen.Where(e => e.LineOf == id).Select(e => e.Line).Should().Contain("step 1 of 2");
        seen.Select(e => e.Job?.Percent).Should().Contain(100);
    }

    /// <summary>The real ones, where a fake would hide a mistake: this very test is a running program.</summary>
    [Fact]
    public void ARunningProgramIsFoundByName()
    {
        string self = Path.GetFileNameWithoutExtension(Environment.ProcessPath!);
        var machine = new Machine();
        machine.FindRunning(["no-such-program-anywhere", self]).Should().Be(self);
        machine.FindRunning(["no-such-program-anywhere"]).Should().BeNull();
        machine.FreeBytes(AppContext.BaseDirectory).Should().BePositive();
    }

    [Theory]
    [InlineData("--port 5280")]
    [InlineData("--data x --port 70000")]
    [InlineData("--data x --what y")]
    [InlineData("--data")]
    [InlineData("--data x --releases https://example.invalid")]
    public void ArgumentsThatMakeNoSenseAreRefused(string args) => AgentOptions.Parse(args.Split(' ')).Should().BeNull();

    private static NewJob WithPicture(string id) =>
        new("fake") { Values = new Dictionary<string, string>(TestAgent.Fake()) { ["picture"] = id } };
}
