using Modelr.Core.Jobs;
using Modelr.Core.Settings;

namespace Modelr.Core.Tests;

public sealed class JobRulesTests
{
    [Fact]
    public void AFinishedJobNeverChanges()
    {
        JobState[] finished = [JobState.Succeeded, JobState.Failed, JobState.Canceled, JobState.Interrupted];
        finished.Should().OnlyContain(from => Enum.GetValues<JobState>().All(to => !JobRules.CanChange(from, to)));
    }

    [Fact]
    public void AWaitingJobCanOnlyStartOrBeCanceled() =>
        Enum.GetValues<JobState>().Where(to => JobRules.CanChange(JobState.Queued, to))
            .Should().BeEquivalentTo([JobState.Running, JobState.Canceled]);

    [Theory]
    [InlineData("c", 0, "cab")]
    [InlineData("a", 1, "bac")]
    [InlineData("a", 99, "bca")]
    [InlineData("b", -5, "bac")]
    [InlineData("x", 0, "abc")]
    public void AJobMovesToItsNewPlace(string id, int to, string expected) =>
        string.Concat(JobRules.Move(["a", "b", "c"], id, to)).Should().Be(expected);

    [Fact]
    public void SettingsOutOfRangeArePutRight() =>
        new AgentSettings { HeatLimit = 0, OllamaPort = 0, WaitForPrograms = [" one ", "", "one"] }.Valid()
            .Should().BeEquivalentTo(new AgentSettings { HeatLimit = 1, WaitForPrograms = ["one"] });
}
