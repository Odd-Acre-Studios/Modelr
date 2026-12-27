using Modelr.Core.Api;
using Modelr.Core.Jobs;
using Modelr.Core.Modules;

namespace Modelr.Client.Tests;

/// <summary>What is said when making something is refused, or goes wrong partway.</summary>
public sealed class RefusedTests : IAsyncLifetime
{
    private static readonly ModuleDescription Module = new("fake", "Fake",
    [
        new("prompt", "What", InputType.Text) { Required = true },
        new("name", "Name", InputType.Name) { Required = true },
        new("picture", "Picture", InputType.File) { Accepts = ["png"] },
    ]);

    private readonly string _folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "Modelr.Tests", Guid.NewGuid().ToString("N"))).FullName;

    private Workplace _place = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _place = new Workplace(new AppPaths(_folder), "test");
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        _place.Dispose();
        await TestFolder.DeleteAsync(_folder);
    }

    [Fact]
    public async Task ANoPartwaySaysHowManyWereQueuedAndWhichInputIsWrong()
    {
        var job = new JobView(new Job("01", JobKind.Run, "fake", new Dictionary<string, string>(), DateTimeOffset.UtcNow), null, []);
        var no = new ApiProblem("The disk is nearly full.", new Dictionary<string, string> { ["prompt"] = "Not this one." });
        MakeOutcome outcome = await MakeAsync("one\ntwo\nthree", new JobView[] { job }, no);
        (outcome.IsProblem, outcome.Message).Should().Be((true, "1 queued, then: The disk is nearly full."));
        outcome.Fields.Should().ContainKey("prompt").WhoseValue.Should().Be("Not this one.");
        outcome.Queued.Should().ContainSingle("it is still made, so it has to be followed");
    }

    [Theory]
    [InlineData(500, "The agent on the Mac said no (500).")]
    [InlineData(404, AgentException.TooOld)]
    public async Task AnAgentThatCantAnswerQueuesNothingAndSaysSo(int status, string expected)
    {
        MakeOutcome outcome = await MakeAsync("one", status);
        outcome.IsProblem.Should().BeTrue();
        outcome.Message.Should().Contain(expected);
        outcome.Queued.Should().BeEmpty();
    }

    [Fact]
    public async Task AFileThatCantBeSentIsSaidBesideItsInputAndNothingIsQueued()
    {
        string picture = Path.Combine(_folder, "pelt.png");
        await File.WriteAllBytesAsync(picture, [1], Token);
        using var agent = new ScriptedAgent(("POST /files", [507]));
        MakeOutcome outcome = await _place.Making.MakeAsync(agent.Client, Request("a pelt") with
        {
            Files = new Dictionary<string, FileChoice> { ["picture"] = FileChoice.Pc(picture) },
        }, _ => { }, Token);
        outcome.Message.Should().Be("Nothing was queued.");
        outcome.Fields["picture"].Should().StartWith("pelt.png couldn't be sent: ");
    }

    [Theory]
    [InlineData("0")]
    [InlineData("101")]
    [InlineData("many")]
    public async Task HowManyHasToBeANumberTheMacTakes(string howMany)
    {
        using var agent = new ScriptedAgent();
        (await _place.Making.MakeAsync(agent.Client, Request("x") with { HowMany = howMany }, _ => { }, Token)).Message
            .Should().Be($"How many should be from 1 to {JobRules.MostAtOnce}.");
    }

    private async Task<MakeOutcome> MakeAsync(string prompt, params object[] answers)
    {
        using var agent = new ScriptedAgent(("POST /jobs", answers));
        return await _place.Making.MakeAsync(agent.Client, Request(prompt), _ => { }, Token);
    }

    private static MakeRequest Request(string prompt) => new(Module) { Values = new Dictionary<string, string> { ["prompt"] = prompt } };
}
