using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Modelr.Core.Connection;

namespace Modelr.Platform;

/// <summary>A way to the agent. Tests go straight to one on this PC.</summary>
public interface ITunnel : IDisposable
{
    /// <summary>The port on this PC that leads to the agent.</summary>
    int Port { get; }

    /// <summary>Finishes when the way is closed, with the reason.</summary>
    Task<string> Closed { get; }
}

/// <summary>
/// <c>ssh -N -L</c>: one port on this PC leads to the agent on the Mac's own 127.0.0.1, so nothing is ever open to the
/// network. It never asks anything, and gives up if the Mac stops answering, which is how sleep is noticed.
/// </summary>
public sealed class SshTunnel : ITunnel
{
    private readonly Process _ssh;
    private readonly StringBuilder _errors = new();

    private SshTunnel(Process ssh, int port)
    {
        _ssh = ssh;
        Port = port;
        Closed = WatchAsync();
    }

    public int Port { get; }

    public Task<string> Closed { get; }

    public static ITunnel Open(ConnectionSettings settings)
    {
        int port = FreePort();
        var start = new ProcessStartInfo(settings.SshProgram)
        {
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardError = true,
        };
        foreach (string argument in (string[])
            ["-N", "-T", .. SshTools.Config(settings), "-o", "BatchMode=yes", "-o", "ExitOnForwardFailure=yes", "-o", "ConnectTimeout=10",
            "-o", "ServerAliveInterval=5", "-o", "ServerAliveCountMax=3", "-L", $"127.0.0.1:{port}:127.0.0.1:{settings.AgentPort}", settings.Alias])
            start.ArgumentList.Add(argument);
        Process ssh = Process.Start(start) ?? throw new Win32Exception("it didn't start");
        ProcessGroup.Add(ssh);
        return new SshTunnel(ssh, port);
    }

    public void Dispose()
    {
        try
        {
            _ssh.Kill(entireProcessTree: true);
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or AggregateException)
        {
            // It had already ended.
        }
    }

    private async Task<string> WatchAsync()
    {
        while (await _ssh.StandardError.ReadLineAsync().ConfigureAwait(false) is { } line)
            _errors.AppendLine(line);
        await _ssh.WaitForExitAsync().ConfigureAwait(false);
        _ssh.Dispose();
        return SshText.Explain(_errors.ToString());
    }

    private static int FreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }
}
