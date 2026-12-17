using System.Globalization;

namespace Modelr.Core.Health;

/// <summary>The gauges as plain text, for watching in a terminal.</summary>
public static class HealthText
{
    private const int BarWidth = 30;

    public static IReadOnlyList<string> Lines(HealthReading reading, int heatLimit) =>
    [
        "Heat      " + Heat(reading.Heat, heatLimit),
        "Processor " + Percent(reading.CpuPercent),
        "Graphics  " + Percent(reading.GpuPercent),
        "Memory    " + Share(reading.MemoryUsedBytes, reading.MemoryTotalBytes, "used") + Pressure(reading.MemoryPressure),
        "Swap      " + (reading.SwapUsedBytes is { } swap ? Gigabytes(swap) + " used" : "can't be read"),
        "Disk      " + Share(reading.DiskTotalBytes - reading.DiskFreeBytes, reading.DiskTotalBytes, "used"),
        "Job       " + (reading.Job ?? "none"),
    ];

    private static string Heat(int? level, int limit) => level switch
    {
        null => "can't be read",
        0 => "0, normal",
        _ when level >= limit => $"{level}, TOO HOT (jobs stop at {limit})",
        _ => $"{level}, warm (jobs stop at {limit})",
    };

    private static string Pressure(MemoryPressure? pressure) => pressure switch
    {
        MemoryPressure.Warning => ", running short",
        MemoryPressure.Critical => ", VERY SHORT",
        _ => "",
    };

    private static string Percent(double? value) =>
        value is { } percent ? string.Create(CultureInfo.InvariantCulture, $"{Bar(percent)} {percent:0}%") : "can't be read";

    private static string Share(long? part, long? whole, string word) => part is { } p && whole is > 0 and { } w
        ? $"{Bar(100.0 * p / w)} {Gigabytes(p)} of {Gigabytes(w)} {word}"
        : "can't be read";

    private static string Bar(double percent)
    {
        int full = (int)Math.Round(Math.Clamp(percent, 0, 100) * BarWidth / 100);
        return "[" + new string('#', full) + new string('.', BarWidth - full) + "]";
    }

    private static string Gigabytes(long bytes) =>
        string.Create(CultureInfo.InvariantCulture, $"{bytes / 1_073_741_824.0:0.0} GB");
}
