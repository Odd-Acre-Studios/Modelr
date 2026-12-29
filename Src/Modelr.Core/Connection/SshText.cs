namespace Modelr.Core.Connection;

/// <summary>What ssh prints, in words that say what to do about it.</summary>
public static class SshText
{
    /// <summary>
    /// The Mac took the connection, but its ssh said nothing in time. Only a Mac that is on does that, so it is worth waiting for.
    /// </summary>
    public const string Busy = "The Mac is on, but too busy to answer in time. Try again in a few minutes.";

    /// <summary>Why a connection failed, from what ssh wrote to its error output.</summary>
    public static string Explain(string errors)
    {
        (string Sign, string Meaning)[] known =
        [
            ("REMOTE HOST IDENTIFICATION HAS CHANGED", "The Mac's identity is not the one this PC knows. If the Mac was "
                + "reinstalled or replaced, remove its old line from known_hosts. If not, don't connect: something else is answering."),
            ("Host key verification failed", "This PC hasn't met this Mac yet. Click Connect via SSH, check that it's the right one and answer yes."),
            // Before "Permission denied", which follows it and would blame the Mac.
            ("UNPROTECTED PRIVATE KEY", "ssh won't use the key file, because other accounts on this PC can read it. Click Create key to put that right."),
            ("Permission denied", "The Mac didn't accept this PC's key. Click Create key, or check the user name."),
            ("Could not resolve hostname", "That address isn't known on this network. Check the address."),
            ("Connection refused", "The Mac is there but isn't accepting SSH. Turn on Remote Login in its Sharing settings, or check the port."),
            ("No route to host", "The Mac can't be reached. Check that it's on and on the same network."),
            // Before "timed out", which is also what ssh says of a Mac that is off.
            ("timed out during banner exchange", Busy),
            ("timed out", "The Mac didn't answer. Check that it's on, on the same network, and that the address is right."),
            ("Bad configuration option", "The SSH config file has a line this ssh program doesn't understand: "),
            ("Bad owner or permissions", "ssh won't use the config or key file, because others can read it: "),
            ("Could not request local forwarding", "A port the alias forwards is already in use on this PC. Use an alias without LocalForward lines."),
            ("cannot listen to port", "A port the alias forwards is already in use on this PC. Use an alias without LocalForward lines."),
            ("not responding", "The connection to the Mac was lost."),
            ("Connection reset", "The connection to the Mac was lost."),
            ("Connection closed", "The Mac ended the connection."),
        ];
        foreach ((string sign, string meaning) in known)
        {
            if (errors.Contains(sign, StringComparison.OrdinalIgnoreCase))
                return meaning.EndsWith(": ", StringComparison.Ordinal) ? meaning + LineWith(errors, sign) : meaning;
        }
        string last = errors.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault() ?? "";
        return last.Length > 0 ? "SSH said: " + last : "SSH ended without saying why.";
    }

    /// <summary>
    /// Compares what ssh would really do for the alias (<c>ssh -G</c>) with the settings: an earlier entry in the config,
    /// such as <c>Host *</c>, wins over ours. Null when they agree.
    /// </summary>
    public static string? Differs(string effective, ConnectionSettings settings)
    {
        Dictionary<string, string> values = [];
        foreach (string line in effective.Split('\n', StringSplitOptions.TrimEntries))
        {
            if (line.Split(' ', 2) is [var name, var value])
                values.TryAdd(name.ToLowerInvariant(), value);
        }
        if (values.ContainsKey("localforward"))
            return "The alias also forwards ports of its own, which fails when they are in use. Use a name that Modelr creates.";
        (string Name, string What, string Wanted)[] wanted =
        [
            ("hostname", "address", settings.Address), ("port", "port", $"{settings.SshPort}"), ("user", "user name", settings.User),
        ];
        foreach ((string name, string what, string want) in wanted)
        {
            if (values.TryGetValue(name, out string? found) && !found.Equals(want, StringComparison.OrdinalIgnoreCase))
                return $"The SSH config gives '{settings.Alias}' another {what}. Create the alias again, or look for an earlier entry that sets it.";
        }
        return null;
    }

    private static string LineWith(string text, string sign) =>
        text.Split('\n', StringSplitOptions.TrimEntries).First(line => line.Contains(sign, StringComparison.OrdinalIgnoreCase));
}
