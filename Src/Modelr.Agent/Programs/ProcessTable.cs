using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Modelr.Agent.Programs;

/// <summary>A process, told apart from a later one given the same number by when it started.</summary>
internal readonly record struct ProcessIdentity(int Id, DateTime Started)
{
    public bool IsRunning => Of(Id) == this;

    public static ProcessIdentity? Of(int id)
    {
        try
        {
            using Process process = Process.GetProcessById(id);
            return process.HasExited ? null : new ProcessIdentity(id, process.StartTime);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return null; // it has gone, or isn't ours
        }
    }
}

/// <summary>Which processes are running and what started them. .NET has no way to ask.</summary>
internal static partial class ProcessTable
{
    /// <summary>Everything these processes started, and what those started in turn.</summary>
    public static IReadOnlySet<ProcessIdentity> Descendants(IEnumerable<ProcessIdentity> roots) =>
        Descendants(Snapshot(), roots, ProcessIdentity.Of, parentsCanBeStale: OperatingSystem.IsWindows());

    /// <param name="parentsCanBeStale">
    /// Windows never updates a process's parent, and gives the numbers of ended ones out again. So something unrelated, even part
    /// of Windows, can seem to be the child of a program we just started, and would be ended with it. A real child is never older
    /// than its parent. Elsewhere, one whose parent ends gets another at once.
    /// </param>
    internal static IReadOnlySet<ProcessIdentity> Descendants(IEnumerable<(int Id, int Parent)> running, IEnumerable<ProcessIdentity> roots,
        Func<int, ProcessIdentity?> identify, bool parentsCanBeStale)
    {
        ILookup<int, int> children = running.ToLookup(p => p.Parent, p => p.Id);
        HashSet<ProcessIdentity> found = [];
        var waiting = new Queue<ProcessIdentity>(roots);
        while (waiting.TryDequeue(out ProcessIdentity parent))
        {
            foreach (int id in children[parent.Id])
            {
                if (identify(id) is { } child && (!parentsCanBeStale || child.Started >= parent.Started) && found.Add(child))
                    waiting.Enqueue(child);
            }
        }
        return found;
    }

    /// <summary>Every process's command line, or on Windows just its name: the agent only runs there to be tried out.</summary>
    public static IReadOnlyList<string> CommandLines() =>
        OperatingSystem.IsWindows() ? [.. Process.GetProcesses().Select(Name)] : Ps("args=");

    private static string Name(Process process)
    {
        using (process)
            return process.ProcessName;
    }

    private static IEnumerable<(int Id, int Parent)> Snapshot()
    {
        if (OperatingSystem.IsWindows())
            return WindowsSnapshot();
        return Ps("pid=,ppid=").Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Select(p => (int.Parse(p[0], CultureInfo.InvariantCulture), int.Parse(p[1], CultureInfo.InvariantCulture)));
    }

    private static List<string> Ps(string columns)
    {
        var start = new ProcessStartInfo("ps") { ArgumentList = { "-axww", "-o", columns }, RedirectStandardOutput = true };
        using Process ps = Process.Start(start)!;
        string output = ps.StandardOutput.ReadToEnd();
        ps.WaitForExit();
        return [.. output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
    }

    private static unsafe List<(int Id, int Parent)> WindowsSnapshot()
    {
        const uint Processes = 2;
        List<(int, int)> found = [];
        nint snapshot = CreateToolhelp32Snapshot(Processes, 0);
        if (snapshot == -1)
            return found;
        try
        {
            var entry = new ProcessEntry { Size = (uint)sizeof(ProcessEntry) };
            for (bool more = Process32FirstW(snapshot, &entry) != 0; more; more = Process32NextW(snapshot, &entry) != 0)
                found.Add(((int)entry.Id, (int)entry.Parent));
        }
        finally
        {
            _ = CloseHandle(snapshot);
        }
        return found;
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct ProcessEntry
    {
        public uint Size;
        public uint Usage;
        public uint Id;
        public nuint Heap;
        public uint Module;
        public uint Threads;
        public uint Parent;
        public int Priority;
        public uint Flags;
        public fixed char Name[260];
    }

    [LibraryImport("kernel32.dll")]
    private static partial nint CreateToolhelp32Snapshot(uint flags, uint processId);

    [LibraryImport("kernel32.dll")]
    private static unsafe partial int Process32FirstW(nint snapshot, ProcessEntry* entry);

    [LibraryImport("kernel32.dll")]
    private static unsafe partial int Process32NextW(nint snapshot, ProcessEntry* entry);

    [LibraryImport("kernel32.dll")]
    private static partial int CloseHandle(nint handle);
}
