using System.Net;
using System.Net.Http.Json;
using Modelr.Core.Api;
using Modelr.Core.Jobs;

namespace Modelr.Agent.Tests;

/// <summary>Cleaning up the Mac: its files, one at a time, and the history of finished jobs (Matt, 2026-12-20).</summary>
public sealed class CleanUpTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task EveryFileIsListedWithWhatMadeItAndCanBeDeleted()
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        JobDetailView made = await agent.RunFakeAsync("write", "a red fox");
        FileView sent = await UploadAsync(agent, "mine.png");

        List<FileView> files = await agent.GetAsync<List<FileView>>("/files");
        files.Select(f => (f.Name, f.Module, f.About, f.FromPc)).Should().Equal(("mine.png", null, null, true), ("fox.txt", "fake", "a red fox", false));

        string path = agent.Host.Store.File(made.Results[0].Id)!.Path;
        (await agent.Http.DeleteAsync("/files/" + made.Results[0].Id, Token)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        File.Exists(path).Should().BeFalse("deleted from the Mac's disk");
        (await agent.Http.GetAsync("/files/" + made.Results[0].Id, Token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await agent.GetAsync<List<FileView>>("/files")).Select(f => f.Id).Should().Equal(sent.Id);
        (await agent.Http.DeleteAsync("/files/" + made.Results[0].Id, Token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task AFileAJobStillNeedsIsKept()
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        FileView sent = await UploadAsync(agent, "mine.png");
        (await agent.PostAsync("/queue/pause")).EnsureSuccessStatusCode();
        await agent.QueueAsync(new NewJob("fake") { Values = new Dictionary<string, string>(TestAgent.Fake("picture")) { ["picture"] = sent.Id } });

        HttpResponseMessage refused = await agent.Http.DeleteAsync("/files/" + sent.Id, Token);
        refused.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await refused.Content.ReadFromJsonAsync<ApiProblem>(ApiJson.Options, Token))!.Message.Should().Contain("uses mine.png");
    }

    [Fact]
    public async Task FinishedJobsAreClearedAndTheirResultsStay()
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        JobDetailView first = await agent.RunFakeAsync("write", "first");
        await agent.RunFakeAsync("write", "second");

        (await agent.Http.DeleteAsync("/jobs/" + first.Job.Id, Token)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await agent.GetAsync<JobsView>("/jobs")).Finished.Select(j => j.Job.Values["prompt"]).Should().Equal("second");

        (await agent.PostAsync("/jobs/clear")).EnsureSuccessStatusCode();
        (await agent.GetAsync<JobsView>("/jobs")).Finished.Should().BeEmpty();
        (await agent.GetAsync<List<FileView>>("/files")).Select(f => (f.About, f.Module)).Should().Equal(("second", "fake"), ("first", "fake"));

        (await agent.PostAsync("/queue/pause")).EnsureSuccessStatusCode();
        string waiting = await agent.QueueFakeAsync();
        (await agent.Http.DeleteAsync("/jobs/" + waiting, Token)).StatusCode.Should().Be(HttpStatusCode.Conflict, "it hasn't finished");
    }

    /// <summary>A result kept before files said what made them is still a result, told by its job.</summary>
    [Fact]
    public async Task AResultFromBeforeIsToldByItsJob()
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        JobDetailView made = await agent.RunFakeAsync("write", "from before");
        string path = Path.Combine(agent.Host.Folders.Output, "old.txt");
        await File.WriteAllTextAsync(path, "old", Token);
        agent.Host.Store.AddFile(made.Job.Id, "old.txt", path, 3);

        FileView old = (await agent.GetAsync<List<FileView>>("/files")).Single(f => f.Name == "old.txt");
        (old.Module, old.About, old.FromPc).Should().Be(("fake", "from before", false));
    }

    private static async Task<FileView> UploadAsync(TestAgent agent, string name)
    {
        using HttpResponseMessage response = await agent.Http.PostAsync("/files?name=" + name, new ByteArrayContent(Modelr.Modules.Fake.FakeModule.Picture), Token);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<FileView>(ApiJson.Options, Token))!;
    }
}
