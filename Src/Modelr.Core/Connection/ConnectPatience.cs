namespace Modelr.Core.Connection;

/// <summary>
/// How long connecting may take. A Mac that is off is given up on soon. One that is there but busy, as <see cref="SshText.Busy"/>
/// tells, gets longer: its ssh is started anew for each connection, and has to wait its turn for a processor.
/// </summary>
public static class ConnectPatience
{
    /// <summary>For each try. After the first, only a busy Mac is tried again.</summary>
    public static IReadOnlyList<TimeSpan> Tries { get; } = [TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30)];

    /// <summary>For the next try, given why the last one failed.</summary>
    public static TimeSpan After(string? problem) => problem == SshText.Busy ? Tries[^1] : Tries[0];
}
