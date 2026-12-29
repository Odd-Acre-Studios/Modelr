namespace Modelr.Core.Jobs;

/// <summary>What a job used while it ran, and what sharing the Mac cost it. What couldn't be read is null, never 0.</summary>
public sealed record JobUse
{
    /// <summary>How many processors its own programs kept busy, on average.</summary>
    public double? Processors { get; init; }

    public double? MostProcessors { get; init; }

    /// <summary>How busy the graphics were, in percent, on average. The whole Mac's: macOS doesn't say whose work it was.</summary>
    public double? GraphicsPercent { get; init; }

    /// <summary>The most memory in use at once. The whole Mac's.</summary>
    public long? MostMemoryBytes { get; init; }

    /// <summary>How fast it got on with the Mac to itself, for a module that says.</summary>
    public JobPace? Alone { get; init; }

    /// <summary>How fast it got on beside another job.</summary>
    public JobPace? Shared { get; init; }

    /// <summary>
    /// How much slower it was while sharing, in percent; below 0 is faster. Null until there is enough of both to compare.
    /// </summary>
    public double? SlowerPercent => Alone is { IsEnough: true } alone && Shared is { IsEnough: true } shared
        ? 100 * (1 - shared.Rate / alone.Rate)
        : null;
}

/// <param name="Done">How much was done, in whatever the module counts, such as runs.</param>
public sealed record JobPace(double Done, double Seconds)
{
    public double Rate => Done / Seconds;

    /// <summary>A shorter time says more about chance than about sharing.</summary>
    public bool IsEnough => Seconds >= 60 && Done > 0;
}
