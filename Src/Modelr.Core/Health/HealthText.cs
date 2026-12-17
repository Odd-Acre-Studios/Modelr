namespace Modelr.Core.Health;

/// <summary>The gauges as plain text, for watching in a terminal.</summary>
public static class HealthText
{
    private const int BarWidth = 30;

    public static IReadOnlyList<string> Lines(HealthReading reading, int heatLimit) =>
        [.. Gauge.From(reading, heatLimit).Select(Line), "Job       " + (reading.Job ?? "none")];

    private static string Line(Gauge gauge) =>
        gauge.Name.PadRight(10) + (gauge.Name != Gauge.HeatName && gauge.Percent is { } percent ? Bar(percent) + " " : "") + gauge.Text;

    private static string Bar(double percent)
    {
        int full = (int)Math.Round(Math.Clamp(percent, 0, 100) * BarWidth / 100);
        return "[" + new string('#', full) + new string('.', BarWidth - full) + "]";
    }
}
