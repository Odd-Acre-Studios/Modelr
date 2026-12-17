namespace Modelr.Core.Connection;

public enum LinkStatus
{
    /// <summary>The connection details aren't filled in yet.</summary>
    NotSetUp,
    Connecting,
    Connected,

    /// <summary>It didn't work, and is tried again by itself.</summary>
    Waiting,
}

/// <param name="Detail">Why it isn't connected.</param>
public sealed record LinkState(LinkStatus Status, string? Detail = null)
{
    public string Text => Status switch
    {
        LinkStatus.NotSetUp => "Not set up yet",
        LinkStatus.Connecting => "Connecting to the Mac...",
        LinkStatus.Connected => "Connected to the Mac",
        _ => "Can't reach the Mac. Trying again by itself.",
    };
}
