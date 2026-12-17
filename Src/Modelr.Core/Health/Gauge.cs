using System.Globalization;

namespace Modelr.Core.Health;

public enum GaugeTone
{
    Normal,
    Warm,
    Bad,

    /// <summary>It couldn't be read.</summary>
    Unknown,
}

/// <summary>One gauge, ready to show. The app and the terminal both use these, so they can't disagree.</summary>
/// <param name="Percent">How full to draw it, or null if it has no limit or couldn't be read.</param>
public sealed record Gauge(string Name, double? Percent, string Text, GaugeTone Tone)
{
    public const string HeatName = "Heat";

    private const string Unread = "can't be read";

    public static IReadOnlyList<Gauge> From(HealthReading reading, int heatLimit)
    {
        double? memory = Share(reading.MemoryUsedBytes, reading.MemoryTotalBytes);
        long? diskUsed = reading.DiskTotalBytes - reading.DiskFreeBytes;
        double? disk = Share(diskUsed, reading.DiskTotalBytes);
        return
        [
            Heat(reading.Heat, heatLimit),
            Busy("Processor", reading.CpuPercent),
            Busy("Graphics", reading.GpuPercent),
            new Gauge("Memory", memory, Amount(reading.MemoryUsedBytes, reading.MemoryTotalBytes) + Pressure(reading.MemoryPressure), reading.MemoryPressure switch
            {
                _ when memory is null => GaugeTone.Unknown,
                MemoryPressure.Warning => GaugeTone.Warm,
                MemoryPressure.Critical => GaugeTone.Bad,
                _ => GaugeTone.Normal,
            }),
            reading.SwapUsedBytes is { } swap ? new Gauge("Swap", null, Gigabytes(swap) + " used", GaugeTone.Normal) : Missing("Swap"),
            new Gauge("Disk", disk, Amount(diskUsed, reading.DiskTotalBytes), disk switch
            {
                null => GaugeTone.Unknown,
                > 97 => GaugeTone.Bad,
                > 90 => GaugeTone.Warm,
                _ => GaugeTone.Normal,
            }),
        ];
    }

    private static Gauge Heat(int? level, int limit) => level switch
    {
        null => Missing(HeatName),
        0 => new Gauge(HeatName, 0, "0, normal", GaugeTone.Normal),
        { } hot when hot >= limit => new Gauge(HeatName, 25 * hot, $"{hot}, TOO HOT (jobs stop at {limit})", GaugeTone.Bad),
        { } warm => new Gauge(HeatName, 25 * warm, $"{warm}, warm (jobs stop at {limit})", GaugeTone.Warm),
    };

    private static Gauge Busy(string name, double? percent) => percent is { } busy
        ? new Gauge(name, busy, string.Create(CultureInfo.InvariantCulture, $"{busy:0}%"), GaugeTone.Normal)
        : Missing(name);

    private static Gauge Missing(string name) => new(name, null, Unread, GaugeTone.Unknown);

    private static string Pressure(MemoryPressure? pressure) => pressure switch
    {
        MemoryPressure.Warning => ", running short",
        MemoryPressure.Critical => ", VERY SHORT",
        _ => "",
    };

    private static double? Share(long? part, long? whole) => part is { } p && whole is > 0 and { } w ? 100.0 * p / w : null;

    private static string Amount(long? part, long? whole) =>
        part is { } p && whole is > 0 and { } w ? $"{Gigabytes(p)} of {Gigabytes(w)} used" : Unread;

    private static string Gigabytes(long bytes) => string.Create(CultureInfo.InvariantCulture, $"{bytes / 1_073_741_824.0:0.0} GB");
}
