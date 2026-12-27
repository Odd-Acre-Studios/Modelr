using Modelr.Agent.Programs;

namespace Modelr.Agent.Tests;

/// <summary>Whatever this says a program started is ended with it, so it must never name anything else.</summary>
public sealed class ProcessTableTests
{
    private static readonly DateTime Noon = new(2026, 12, 27, 12, 0, 0);

    /// <summary>Process 50 ran first and ended; then Windows gave its number to our tool. What the first 50 started isn't ours.</summary>
    [Fact]
    public void WhatAnEarlierProcessOfTheSameNumberStartedIsLeftAlone()
    {
        Dictionary<int, ProcessIdentity> all = new[]
        {
            At(50, 0), // our tool
            At(51, 1), At(52, 2), // its child, and that one's
            At(60, -30), At(61, -29), // from the first 50
            At(62, -5), // and an old one whose parent had the number our tool's child has now
        }.ToDictionary(p => p.Id);
        (int, int)[] running = [(50, 1), (51, 50), (52, 51), (60, 50), (61, 60), (62, 51)];

        ProcessTable.Descendants(running, [all[50]], id => all[id], parentsCanBeStale: true).Should().BeEquivalentTo([all[51], all[52]]);
    }

    private static ProcessIdentity At(int id, int minutes) => new(id, Noon.AddMinutes(minutes));
}
