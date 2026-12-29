using System.ComponentModel;
using System.Diagnostics;
using Modelr.Agent.Programs;
using Modelr.Core.Health;

namespace Modelr.Agent.Mac;

/// <summary>The real computer. Nothing here needs an administrator.</summary>
public sealed class Machine : IMachine
{
    private static readonly TimeSpan CommandLimit = TimeSpan.FromSeconds(5);

    private readonly ProcessorTime _processor = new();

    public async Task<int?> ReadHeatAsync(CancellationToken cancellationToken) =>
        await AskAsync("/usr/bin/notifyutil", ["-g", "com.apple.system.thermalpressurelevel"], cancellationToken).ConfigureAwait(false) is { } answer
            ? MacReadings.Heat(answer)
            : null;

    public async Task<HealthReading> ReadHealthAsync(string folder, CancellationToken cancellationToken)
    {
        Task<string?> Sysctl(string name) => AskAsync("/usr/sbin/sysctl", ["-n", name], cancellationToken);
        Task<string?> graphics = AskAsync("/usr/sbin/ioreg", ["-r", "-d", "1", "-c", "IOAccelerator"], cancellationToken);
        Task<string?> memory = AskAsync("/usr/bin/vm_stat", [], cancellationToken);
        Task<string?> total = Sysctl("hw.memsize");
        Task<string?> swap = Sysctl("vm.swapusage");
        Task<string?> pressure = Sysctl("kern.memorystatus_vm_pressure_level");
        await Task.WhenAll(graphics, memory, total, swap, pressure).ConfigureAwait(false);
        var drive = new DriveInfo(folder);
        return new HealthReading(DateTimeOffset.UtcNow)
        {
            CpuPercent = _processor.Read(),
            GpuPercent = Read(graphics, MacReadings.Graphics),
            MemoryUsedBytes = Read(memory, MacReadings.MemoryUsed),
            MemoryTotalBytes = Read(total, MacReadings.Whole),
            MemoryPressure = Read(pressure, MacReadings.Pressure),
            SwapUsedBytes = Read(swap, MacReadings.SwapUsed),
            DiskFreeBytes = drive.AvailableFreeSpace,
            DiskTotalBytes = drive.TotalSize,
        };
    }

    public async Task<IReadOnlyList<ProgramTime>?> ReadProgramsAsync(CancellationToken cancellationToken) =>
        !OperatingSystem.IsWindows() && await AskAsync("ps", ["-axww", "-o", "pid=,ppid=,time="], cancellationToken).ConfigureAwait(false) is { } answer
            ? MacReadings.Programs(answer)
            : null;

    public string? FindRunning(IReadOnlyList<string> programs)
    {
        if (programs.Count == 0)
            return null;
        IReadOnlyList<string> running = ProcessTable.CommandLines();
        return programs.FirstOrDefault(p => running.Any(line => line.Contains(p, StringComparison.OrdinalIgnoreCase)));
    }

    public long FreeBytes(string folder) => new DriveInfo(folder).AvailableFreeSpace;

    private static T? Read<T>(Task<string?> answer, Func<string, T?> read) where T : struct =>
        answer.Result is { } text ? read(text) : null;

    /// <summary>What one of macOS's commands prints, or null if it isn't there, fails or takes too long.</summary>
    private static async Task<string?> AskAsync(string command, string[] arguments, CancellationToken cancellationToken)
    {
        // Those with a full path are macOS's own; ps is on Linux too, where the tests run.
        if (!OperatingSystem.IsMacOS() && Path.IsPathRooted(command))
            return null;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(CommandLimit);
        try
        {
            using Process process = Process.Start(new ProcessStartInfo(command, arguments) { RedirectStandardOutput = true })!;
            try
            {
                string output = await process.StandardOutput.ReadToEndAsync(limit.Token).ConfigureAwait(false);
                await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
                return process.ExitCode == 0 ? output : null;
            }
            catch (OperationCanceledException)
            {
                process.Kill();
                cancellationToken.ThrowIfCancellationRequested();
                return null;
            }
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            return null; // not there, or gone before it could be stopped
        }
    }
}
