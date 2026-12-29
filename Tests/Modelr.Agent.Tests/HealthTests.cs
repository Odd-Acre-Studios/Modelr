using Modelr.Agent.Mac;
using Modelr.Core.Health;

namespace Modelr.Agent.Tests;

public sealed class HealthTests
{
    [Theory]
    [InlineData("com.apple.system.thermalpressurelevel 0\n", 0)]
    [InlineData("com.apple.system.thermalpressurelevel 2", 2)]
    [InlineData("", null)]
    [InlineData("failed", null)]
    public void TheHeatIsTheNumberAtTheEnd(string output, int? level) => MacReadings.Heat(output).Should().Be(level);

    [Fact]
    public void WhatMacOsPrintsIsUnderstood()
    {
        const string VmStat = """
            Mach Virtual Memory Statistics: (page size of 16384 bytes)
            Pages free:                               11111.
            Pages active:                            500000.
            Pages purgeable:                            100.
            Pages wired down:                          1000.
            "Translation faults":                 123456789.
            Anonymous pages:                           5100.
            Pages stored in compressor:               99999.
            Pages occupied by compressor:              2000.
            """;
        MacReadings.MemoryUsed(VmStat).Should().Be(8000L * 16384);
        MacReadings.MemoryUsed("something else").Should().BeNull();
        MacReadings.SwapUsed("total = 2048.00M  used = 1034.50M  free = 1013.50M  (encrypted)").Should().Be((long)(1034.5 * 1024 * 1024));
        MacReadings.Pressure("4\n").Should().Be(MemoryPressure.Critical);
        MacReadings.Whole("68719476736\n").Should().Be(64L << 30);
        MacReadings.Graphics("""  "PerformanceStatistics" = {"Tiler Utilization %"=1,"Device Utilization %"=37,"Renderer Utilization %"=36}""").Should().Be(37);
        MacReadings.Graphics("nothing").Should().BeNull();
        MacReadings.Programs("    1     0  12:34.50\n  321     1 125:00.25\n 9 1 1-02:03:04\nnot a line\n").Should().Equal(
            new ProgramTime(1, 0, TimeSpan.FromSeconds(754.5)), new ProgramTime(321, 1, TimeSpan.FromSeconds(7500.25)), new ProgramTime(9, 1, new TimeSpan(1, 2, 3, 4)));
    }

    [Fact]
    public void ProcessorTimeSurvivesTheCountWrappingRound() =>
        ProcessorTime.Busy([uint.MaxValue - 9, 0, 0, 0], [20, 0, 70, 0]).Should().BeApproximately(30, 0.001);

    /// <summary>The real readings, on a real Mac in CI. Graphics can be missing there: it is a virtual machine.</summary>
    [Fact]
    public async Task ARealMacGivesRealReadings()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Only a Mac has these.");
        var machine = new Machine();
        CancellationToken token = TestContext.Current.CancellationToken;
        await machine.ReadHealthAsync(AppContext.BaseDirectory, token);
        await Task.Delay(500, token);
        HealthReading reading = await machine.ReadHealthAsync(AppContext.BaseDirectory, token);

        (await machine.ReadHeatAsync(token)).Should().BeInRange(0, 4);
        reading.CpuPercent.Should().BeInRange(0, 100);
        reading.MemoryTotalBytes.Should().BeGreaterThan(1L << 30);
        reading.MemoryUsedBytes.Should().BeGreaterThan(1L << 28).And.BeLessThan(reading.MemoryTotalBytes!.Value);
        reading.MemoryPressure.Should().NotBeNull();
        reading.SwapUsedBytes.Should().NotBeNull();
        reading.DiskFreeBytes.Should().BePositive();
    }

    [Fact]
    public async Task ReadingsAreKeptAndSayWhichJobWasRunning()
    {
        await using TestAgent agent = await TestAgent.StartAsync();
        string id = await agent.QueueFakeAsync("sleep");
        await agent.LineAsync(id, "sleeping");
        await TestAgent.UntilAsync(async () => (await agent.GetAsync<List<HealthReading>>("/health")).Any(r => r.Job == id), "it is on the gauges");
        List<HealthReading> readings = await agent.GetAsync<List<HealthReading>>("/health");
        readings.Should().BeInAscendingOrder(r => r.TimeUtc).And.OnlyContain(r => r.CpuPercent == 42 && r.Heat == 0);
    }

    [Fact]
    public async Task AGaugeThatFailsDoesntStopTheHeatRule()
    {
        var machine = new FakeMachine { HealthProblem = new InvalidOperationException("a gauge broke") };
        await using TestAgent agent = await TestAgent.StartAsync(machine: machine);
        string id = await agent.QueueFakeAsync("sleep");
        await agent.LineAsync(id, "sleeping");
        machine.Heat = 3;
        (await agent.FinishedAsync(id)).Job.Message.Should().Contain("too hot");
        agent.Sink.Text.Split("a gauge broke").Should().HaveCount(2, "the same problem is logged once, not every few seconds");
    }
}
