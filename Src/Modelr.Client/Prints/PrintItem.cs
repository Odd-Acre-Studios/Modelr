namespace Modelr.Client.Prints;

public enum PrintState
{
    /// <summary>Not printed yet, or to be printed again.</summary>
    Waiting,
    Printing,

    /// <summary>Printed at least once, whether it worked or not.</summary>
    Done,
}

/// <summary>One time it was printed.</summary>
/// <param name="StartedUtc">Null if nobody said when.</param>
public sealed record PrintRun(DateTimeOffset? StartedUtc, DateTimeOffset EndedUtc, bool Worked);

/// <summary>A file to print or that was printed, with what is worth remembering about it.</summary>
public sealed record PrintItem
{
    public required string Id { get; init; }

    public required string Name { get; init; }

    /// <summary>The name of Modelr's own copy, in a folder of its own.</summary>
    public required string File { get; init; }

    public PrintState State { get; init; }

    /// <summary>Where it came from.</summary>
    public string Link { get; init; } = "";

    /// <summary>What to print it at, in the person's own words.</summary>
    public string Settings { get; init; } = "";

    public string Notes { get; init; } = "";

    /// <summary>What the file says it is and who made it: a 3MF from MakerWorld does.</summary>
    public string Design { get; init; } = "";

    public DateTimeOffset AddedUtc { get; init; }

    public DateTimeOffset? StartedUtc { get; init; }

    /// <summary>Every time it was printed, oldest first.</summary>
    public IReadOnlyList<PrintRun> Runs { get; init; } = [];

    /// <summary>Whether what is searched for is anywhere in it.</summary>
    public bool Has(string words) => words.Split(' ', StringSplitOptions.RemoveEmptyEntries)
        .All(word => new[] { Name, File, Link, Settings, Notes, Design }.Any(text => text.Contains(word, StringComparison.CurrentCultureIgnoreCase)));
}
