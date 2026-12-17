using System.Text.RegularExpressions;

namespace Modelr.Core.Connection;

/// <summary>How to reach the Mac. All of it is entered in the app; nothing real is ever a default here.</summary>
public sealed record ConnectionSettings
{
    /// <summary>The Mac's IP address or name on the network.</summary>
    public string Address { get; init; } = "";

    public int SshPort { get; init; } = 22;

    public string User { get; init; } = "";

    /// <summary>The name for it in the SSH config, as in <c>ssh name</c>.</summary>
    public string Alias { get; init; } = "";

    /// <summary>The private key file, or empty to let SSH find one.</summary>
    public string KeyFile { get; init; } = "";

    /// <summary>The ssh program. MSYS2, Git and Windows each have their own, with its own config file.</summary>
    public string SshProgram { get; init; } = "";

    public string SshConfig { get; init; } = "";

    /// <summary>The agent's port on the Mac's 127.0.0.1.</summary>
    public int AgentPort { get; init; } = 5280;
}

/// <summary>Checks connection details. They become arguments to ssh and lines in its config, so nothing odd gets through.</summary>
public static partial class ConnectionRules
{
    /// <summary>What is wrong, by property name. Empty means ready to use.</summary>
    public static IReadOnlyDictionary<string, string> Problems(ConnectionSettings settings)
    {
        Dictionary<string, string> problems = [];
        if (!Address().IsMatch(settings.Address))
            problems[nameof(settings.Address)] = "Enter the Mac's IP address or name.";
        if (settings.SshPort is < 1 or > 65535)
            problems[nameof(settings.SshPort)] = "This should be from 1 to 65535. SSH normally uses 22.";
        if (!Name().IsMatch(settings.User))
            problems[nameof(settings.User)] = "Enter your user name on the Mac, the short one.";
        if (!Name().IsMatch(settings.Alias))
            problems[nameof(settings.Alias)] = "Choose a short name: letters, digits, dots, dashes and underscores.";
        if (settings.AgentPort is < 1 or > 65535)
            problems[nameof(settings.AgentPort)] = "This should be from 1 to 65535. The agent normally uses 5280.";
        CheckPath(nameof(settings.SshProgram), settings.SshProgram, "Choose the ssh program.");
        CheckPath(nameof(settings.SshConfig), settings.SshConfig, "Choose the SSH config file. It's made if it isn't there yet.");
        if (settings.KeyFile.Length > 0)
            CheckPath(nameof(settings.KeyFile), settings.KeyFile, "");
        return problems;

        void CheckPath(string name, string path, string missing)
        {
            if (string.IsNullOrWhiteSpace(path))
                problems[name] = missing;
            else if (!FullPath().IsMatch(path))
                problems[name] = "This should be a full path, such as C:\\folder\\file.";
        }
    }

    // None can start with a dash, which ssh would take for an option.
    [GeneratedRegex(@"^[A-Za-z0-9:]([A-Za-z0-9.:%_-]{0,252}[A-Za-z0-9])?\z")]
    private static partial Regex Address();

    [GeneratedRegex(@"^[A-Za-z0-9_][A-Za-z0-9._-]{0,63}\z")]
    private static partial Regex Name();

    [GeneratedRegex(@"^[A-Za-z]:[\\/][^\x00-\x1F""<>|*?]*\z")]
    private static partial Regex FullPath();
}
