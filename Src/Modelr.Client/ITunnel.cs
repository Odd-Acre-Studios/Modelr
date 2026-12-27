namespace Modelr.Client;

/// <summary>A way to the agent. Tests go straight to one on this PC.</summary>
public interface ITunnel : IDisposable
{
    /// <summary>The port on this PC that leads to the agent.</summary>
    int Port { get; }

    /// <summary>Finishes when the way is closed, with the reason.</summary>
    Task<string> Closed { get; }
}
