using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Modelr.Platform;

/// <summary>
/// Programs that Windows ends with this one, however it ends: a Windows "job object". Without it, a crash would leave ssh
/// connected with nothing using it.
/// </summary>
internal static partial class ProcessGroup
{
    private const int ExtendedLimits = 9;
    private const uint KillOnClose = 0x2000;

    // Never closed: Windows closes it when this process ends, and that is what ends the others.
    private static readonly nint Job = Create();

    public static void Add(Process process) => AssignProcessToJobObject(Job, process.Handle);

    private static unsafe nint Create()
    {
        nint job = CreateJobObjectW(0, 0);
        var limits = new Limits { Flags = KillOnClose };
        SetInformationJobObject(job, ExtendedLimits, &limits, (uint)sizeof(Limits));
        return job;
    }

    /// <summary>JOBOBJECT_EXTENDED_LIMIT_INFORMATION; only the flags are used.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Limits
    {
        public long ProcessTime;
        public long JobTime;
        public uint Flags;
        public nuint MinimumWorkingSet;
        public nuint MaximumWorkingSet;
        public uint ActiveProcesses;
        public nuint Affinity;
        public uint Priority;
        public uint Scheduling;
        public ulong Io1, Io2, Io3, Io4, Io5, Io6;
        public nuint ProcessMemory;
        public nuint JobMemory;
        public nuint PeakProcessMemory;
        public nuint PeakJobMemory;
    }

    [LibraryImport("kernel32.dll")]
    private static partial nint CreateJobObjectW(nint attributes, nint name);

    [LibraryImport("kernel32.dll")]
    private static unsafe partial int SetInformationJobObject(nint job, int kind, Limits* limits, uint size);

    [LibraryImport("kernel32.dll")]
    private static partial int AssignProcessToJobObject(nint job, nint process);
}
