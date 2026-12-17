using System.Diagnostics;
using System.Globalization;
using Modelr.Agent.Programs;

namespace Modelr.Agent.Mac;

/// <summary>The real computer.</summary>
public sealed class Machine : IMachine
{
    public async Task<int?> ReadHeatAsync(CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsMacOS())
            return null;
        var start = new ProcessStartInfo("/usr/bin/notifyutil")
        {
            ArgumentList = { "-g", "com.apple.system.thermalpressurelevel" },
            RedirectStandardOutput = true,
        };
        using Process notifyutil = Process.Start(start)!;
        string output = await notifyutil.StandardOutput.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        await notifyutil.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        return ParseHeat(output);
    }

    public string? FindRunning(IReadOnlyList<string> programs)
    {
        if (programs.Count == 0)
            return null;
        IReadOnlyList<string> running = ProcessTable.CommandLines();
        return programs.FirstOrDefault(p => running.Any(line => line.Contains(p, StringComparison.OrdinalIgnoreCase)));
    }

    public long FreeBytes(string folder) => new DriveInfo(folder).AvailableFreeSpace;

    /// <summary>The number at the end of notifyutil's answer.</summary>
    internal static int? ParseHeat(string output)
    {
        string? last = output.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
        return int.TryParse(last, NumberStyles.None, CultureInfo.InvariantCulture, out int level) ? level : null;
    }
}
