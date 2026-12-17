using System.Runtime.InteropServices;

namespace Modelr.Agent.Mac;

/// <summary>How busy the processor has been since the last look, from the kernel's own count on macOS.</summary>
internal sealed partial class ProcessorTime
{
    private const int CpuLoadInfo = 3;

    // Asked for once: each call hands out another reference.
    private readonly uint _host = OperatingSystem.IsMacOS() ? mach_host_self() : 0;
    private uint[]? _last;

    /// <summary>Null on the first look, when there is nothing to compare with, and where it can't be read.</summary>
    public double? Read()
    {
        if (!OperatingSystem.IsMacOS())
            return null;
        uint[] now = new uint[4]; // user, system, idle, nice
        uint count = 4;
        if (host_statistics(_host, CpuLoadInfo, now, ref count) != 0)
            return null;
        uint[]? last = _last;
        _last = now;
        return last is null ? null : Busy(last, now);
    }

    internal static double? Busy(uint[] last, uint[] now)
    {
        // The counts wrap round, and so does this subtraction, which makes it come out right.
        uint[] spent = [.. now.Zip(last, (n, l) => unchecked(n - l))];
        double all = spent.Sum(s => (double)s);
        return all == 0 ? null : 100 * (all - spent[2]) / all;
    }

    [LibraryImport("libSystem.dylib")]
    private static partial uint mach_host_self();

    [LibraryImport("libSystem.dylib")]
    private static partial int host_statistics(uint host, int flavor, [Out] uint[] info, ref uint count);
}
