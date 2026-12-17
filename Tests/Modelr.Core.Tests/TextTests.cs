using Modelr.Core.Api;
using Modelr.Core.Health;

namespace Modelr.Core.Tests;

public sealed class TextTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void TheGaugesShowWhatWasReadAndSayWhatWasnt()
    {
        var reading = new HealthReading(Now)
        {
            Heat = 1,
            CpuPercent = 50,
            MemoryUsedBytes = 32L << 30,
            MemoryTotalBytes = 64L << 30,
            MemoryPressure = MemoryPressure.Warning,
            Job = "abc",
        };
        HealthText.Lines(reading, heatLimit: 2).Should().Equal(
            "Heat      1, warm (jobs stop at 2)",
            "Processor [###############...............] 50%",
            "Graphics  can't be read",
            "Memory    [###############...............] 32.0 GB of 64.0 GB used, running short",
            "Swap      can't be read",
            "Disk      can't be read",
            "Job       abc");
        HealthText.Lines(reading with { Heat = 3 }, heatLimit: 2)[0].Should().Contain("TOO HOT");
    }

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
