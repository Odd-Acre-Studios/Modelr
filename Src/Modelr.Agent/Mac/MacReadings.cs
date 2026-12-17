using System.Globalization;
using System.Text.RegularExpressions;
using Modelr.Core.Health;

namespace Modelr.Agent.Mac;

/// <summary>Reads what macOS's own commands print. Kept apart from running them, so it is tested anywhere.</summary>
internal static partial class MacReadings
{
    /// <summary>The number at the end of notifyutil's answer.</summary>
    public static int? Heat(string notifyutil)
    {
        string? last = notifyutil.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
        return int.TryParse(last, NumberStyles.None, CultureInfo.InvariantCulture, out int level) ? level : null;
    }

    /// <summary>How busy the graphics are, from <c>ioreg -r -d 1 -c IOAccelerator</c>.</summary>
    public static double? Graphics(string ioreg) => Number(GraphicsBusy().Match(ioreg));

    /// <summary>
    /// Memory in use from <c>vm_stat</c>, counted as Activity Monitor does: programs' own, wired and compressed. What
    /// macOS only keeps in case it is needed again doesn't count.
    /// </summary>
    public static long? MemoryUsed(string vmStat)
    {
        long? Pages(string name) => Number(Regex.Match(vmStat, "^\"?" + Regex.Escape(name) + "\"?:\\s+(\\d+)", RegexOptions.Multiline));
        return Number(PageSize().Match(vmStat)) * (Pages("Anonymous pages") - Pages("Pages purgeable")
            + Pages("Pages wired down") + Pages("Pages occupied by compressor"));
    }

    /// <summary>From <c>sysctl -n vm.swapusage</c>: "total = 2048.00M  used = 1034.25M  free = 1013.75M".</summary>
    public static long? SwapUsed(string swapUsage)
    {
        Match match = Swap().Match(swapUsage);
        return match.Success ? (long)(double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) * 1024 * 1024) : null;
    }

    /// <summary>From <c>sysctl -n kern.memorystatus_vm_pressure_level</c>.</summary>
    public static MemoryPressure? Pressure(string level) => level.Trim() switch
    {
        "1" => MemoryPressure.Normal,
        "2" => MemoryPressure.Warning,
        "4" => MemoryPressure.Critical,
        _ => null,
    };

    public static long? Whole(string text) =>
        long.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out long value) ? value : null;

    private static long? Number(Match match) =>
        match.Success ? long.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : null;

    [GeneratedRegex("\"Device Utilization %\"\\s*=\\s*(\\d+)")]
    private static partial Regex GraphicsBusy();

    [GeneratedRegex(@"page size of (\d+) bytes")]
    private static partial Regex PageSize();

    [GeneratedRegex(@"used = ([\d.]+)M")]
    private static partial Regex Swap();
}
