using Modelr.Core.Api;
using Modelr.Core.Health;
using Modelr.Core.Jobs;

namespace Modelr.Core.Tests;

public sealed class TextTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void AnUpdateSaysWhatIsHoldingItUp()
    {
        var update = new UpdateView("0.1.0", UpdateState.WaitingForJob)
        {
            Latest = "0.1.1",
            Available = true,
            CheckedUtc = Now.AddMinutes(-5),
            Holdup = "Job abc is running.",
        };
        UpdateText.Lines(update, Now).Should().Equal(
            "Version   0.1.0",
            "Newest    0.1.1, ready to install",
            "Checked   5 min ago",
            "Update    0.1.1 is downloaded and waiting",
            "Holdup    Job abc is running.");
        UpdateText.Lines(new UpdateView("0.1.0", UpdateState.Idle), Now).Should().Equal("Version   0.1.0", "Newest    not known yet", "Checked   never");
    }

    [Fact]
    public void AJobSaysWhatItUsedAndWhatSharingCostIt()
    {
        var job = new Job("a", JobKind.Run, "playtest", new Dictionary<string, string>(), Now);
        JobText.Use(job).Should().BeNull();
        job = job with { Use = new() { Processors = 7.84, GraphicsPercent = 30.2, MostMemoryBytes = 41L << 30 } };
        JobText.Use(job).Should().Be("Used 7.8 processors, graphics 30%, up to 41 GB in use on the Mac");
        JobText.Use(job with { Use = job.Use! with { Alone = new(100, 60), Shared = new(99, 60) } }).Should().StartWith("No slower while sharing the Mac. Used 7.8");
        JobText.Sharing(job with { Use = new() { Alone = new(100, 60), Shared = new(90, 60) } }).Should().Be("10% slower while sharing the Mac");
        JobText.Sharing(job with { Use = new() { Alone = new(100, 60), Shared = new(10, 59) } }).Should().BeNull("under a minute says little");
    }

    [Theory]
    [InlineData("v0.1.10", "0.1.9", true)]
    [InlineData("0.1.0", "0.1.0", false)]
    [InlineData("0.0.9", "0.1.0", false)]
    [InlineData("0.2", "0.1.0", false)]
    [InlineData("../../x", "0.1.0", false)]
    [InlineData(null, "0.1.0", false)]
    public void OnlyARealHigherVersionIsNewer(string? candidate, string current, bool newer) =>
        ReleaseVersion.IsNewer(candidate, current).Should().Be(newer);
}
