namespace Modelr.Core.Health;

/// <summary>How hard macOS is working to find memory.</summary>
public enum MemoryPressure
{
    Normal,
    Warning,
    Critical,
}

/// <summary>The Mac at one moment. Anything that couldn't be read is null, never 0.</summary>
public sealed record HealthReading(DateTimeOffset TimeUtc)
{
    /// <summary>macOS's thermal pressure level: 0 is normal.</summary>
    public int? Heat { get; init; }

    public double? CpuPercent { get; init; }

    public double? GpuPercent { get; init; }

    public long? MemoryUsedBytes { get; init; }

    public long? MemoryTotalBytes { get; init; }

    public MemoryPressure? MemoryPressure { get; init; }

    public long? SwapUsedBytes { get; init; }

    public long? DiskFreeBytes { get; init; }

    public long? DiskTotalBytes { get; init; }

    /// <summary>The job running at the time.</summary>
    public string? Job { get; init; }

    /// <summary>The jobs running beside it, if any.</summary>
    public IReadOnlyList<string> AlsoRunning { get; init; } = [];
}
