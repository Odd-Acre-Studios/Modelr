namespace Modelr.Core.Connection;

/// <param name="Section">What goes in, to be shown before it is agreed to.</param>
/// <param name="Text">The whole file afterwards.</param>
/// <param name="Problem">Why it can't be done; then the others are empty.</param>
public sealed record SshConfigChange(string Section, string Text, string? Problem = null)
{
    /// <summary>The file already says exactly this.</summary>
    public bool AlreadyThere { get; init; }
}

/// <summary>
/// Adds the alias to an SSH config. It only ever writes its own marked section, at the end, where it can't change what
/// any other entry means, and everything else in the file stays exactly as it was.
/// </summary>
public static class SshConfigEditor
{
    public const string Start = "# >>> Modelr: made by the app, which replaces this section when you change it there";
    public const string End = "# <<< Modelr";

    public static SshConfigChange Plan(string existing, ConnectionSettings settings)
    {
        string newLine = existing.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        int start = existing.IndexOf(Start, StringComparison.Ordinal);
        int end = start < 0 ? -1 : existing.IndexOf(End, start, StringComparison.Ordinal);
        if (start >= 0 && end < 0)
            return new SshConfigChange("", "", $"The Modelr section in this file has lost its last line ({End}). Put it back or remove the section.");

        string before = start < 0 ? existing : existing[..start];
        string after = start < 0 ? "" : existing[(end + End.Length)..];
        if (HasAlias(before, settings.Alias) || HasAlias(after, settings.Alias))
            return new SshConfigChange("", "", $"'{settings.Alias}' is already in this file, and Modelr doesn't change other entries. Choose another name.");

        string section = string.Join(newLine, Section(settings));
        if (start < 0 && before.Length > 0)
            before += before.EndsWith('\n') ? newLine : newLine + newLine;
        string text = before + section + (start < 0 ? newLine : after);
        return new SshConfigChange(section, text) { AlreadyThere = text == existing };
    }

    private static IEnumerable<string> Section(ConnectionSettings settings)
    {
        yield return Start;
        yield return "Host " + settings.Alias;
        yield return "    HostName " + settings.Address;
        yield return "    Port " + settings.SshPort;
        yield return "    User " + settings.User;
        if (settings.KeyFile.Length > 0)
            yield return $"    IdentityFile \"{Forward(settings.KeyFile)}\"";
        yield return End;
    }

    /// <summary>Forward slashes: every ssh on Windows takes them, and a backslash can mean something else.</summary>
    public static string Forward(string path) => path.Replace('\\', '/');

    private static bool HasAlias(string config, string alias) => config.Split('\n')
        .Select(line => line.Trim().Split([' ', '\t', '='], StringSplitOptions.RemoveEmptyEntries))
        .Any(words => words.Length > 1 && words[0].Equals("Host", StringComparison.OrdinalIgnoreCase)
            && words.Skip(1).Any(name => name.Trim('"').Equals(alias, StringComparison.OrdinalIgnoreCase)));
}
