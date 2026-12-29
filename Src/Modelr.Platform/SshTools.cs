using System.ComponentModel;
using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Modelr.Core.Connection;
using Modelr.Core.Diagnostics;

namespace Modelr.Platform;

/// <summary>What the Settings page does with ssh. Tests pass a fake.</summary>
public interface ISshTools
{
    /// <summary>The ssh programs on this PC, each with the config file it would use.</summary>
    IReadOnlyList<SshChoice> Find();

    SshConfigChange PlanAlias(ConnectionSettings settings);

    void WriteAlias(ConnectionSettings settings, SshConfigChange change);

    /// <summary>Tries to sign in. Null if it worked, otherwise why not.</summary>
    Task<string?> TestAsync(ConnectionSettings settings, CancellationToken cancellationToken);

    /// <summary>Makes a key pair if the file isn't there, then opens a terminal to add it to the Mac.</summary>
    Task<string?> CreateKeyAsync(ConnectionSettings settings, CancellationToken cancellationToken);

    /// <summary>Opens a terminal on the Mac.</summary>
    string? OpenTerminal(ConnectionSettings settings);

    /// <summary>Opens a terminal that installs the agent on the Mac. The installer says what it will do and asks.</summary>
    string? InstallAgent(ConnectionSettings settings);
}

public sealed record SshChoice(string Name, string Program, string Config);

public sealed class SshTools(DiagLog log) : ISshTools
{
    private const string Install =
        "curl -fsSL https://github.com/Odd-Acre-Studios/Modelr/releases/latest/download/install.sh -o /tmp/modelr-install.sh && bash /tmp/modelr-install.sh";

    public IReadOnlyList<SshChoice> Find()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        List<SshChoice> found =
        [
            new("Windows", Path.Combine(windows, "System32", "OpenSSH", "ssh.exe"), Path.Combine(home, ".ssh", "config")),
            new("Git", Path.Combine(programs, "Git", "usr", "bin", "ssh.exe"), Path.Combine(home, ".ssh", "config")),
        ];
        foreach (string root in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed).Select(d => Path.Combine(d.Name, "msys64")))
            found.Add(new SshChoice("MSYS2", Path.Combine(root, "usr", "bin", "ssh.exe"), Path.Combine(root, "home", Environment.UserName, ".ssh", "config")));
        return [.. found.Where(choice => File.Exists(choice.Program))];
    }

    public SshConfigChange PlanAlias(ConnectionSettings settings) => SshConfigEditor.Plan(Read(settings.SshConfig), AsBytes(settings));

    public void WriteAlias(ConnectionSettings settings, SshConfigChange change)
    {
        if (File.Exists(settings.SshConfig))
        {
            string backup = $"{settings.SshConfig}.before-modelr-{DateTime.UtcNow:yyyyMMdd-HHmmss}";
            File.Copy(settings.SshConfig, backup, overwrite: true);
            log.AliasWritten(backup);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(settings.SshConfig)!);
        // Written in place, which keeps the file's own permissions: ssh refuses a config that others can change.
        File.WriteAllBytes(settings.SshConfig, Encoding.Latin1.GetBytes(change.Text));
    }

    public async Task<string?> TestAsync(ConnectionSettings settings, CancellationToken cancellationToken)
    {
        (int code, string output, string errors) = await RunAsync(settings.SshProgram, ["-G", .. Config(settings), settings.Alias], cancellationToken)
            .ConfigureAwait(false);
        if (code != 0)
            return SshText.Explain(errors);
        if (SshText.Differs(output, settings) is { } difference)
            return difference;
        string? problem = null;
        foreach (TimeSpan patience in ConnectPatience.Tries)
        {
            (code, _, errors) = await RunAsync(settings.SshProgram,
                ["-T", .. Config(settings), "-o", "BatchMode=yes", "-o", Timeout(patience), settings.Alias, "true"], cancellationToken, patience).ConfigureAwait(false);
            problem = code == 0 ? null : SshText.Explain(errors);
            if (problem != SshText.Busy)
                break;
        }
        return problem;
    }

    public async Task<string?> CreateKeyAsync(ConnectionSettings settings, CancellationToken cancellationToken)
    {
        if (await MakeKeyAsync(settings, cancellationToken).ConfigureAwait(false) is { } problem)
            return problem;
        if (!File.Exists(settings.KeyFile + ".pub"))
            return "The key file has no .pub file beside it, so it can't be added to the Mac.";
        return AddKeyCommand(await File.ReadAllTextAsync(settings.KeyFile + ".pub", cancellationToken).ConfigureAwait(false)) is { } command
            ? Terminal(settings, command)
            : "The .pub file doesn't look like a public key.";
    }

    /// <summary>What to run on the Mac to accept a public key, or null if it isn't one.</summary>
    internal static string? AddKeyCommand(string publicKey)
    {
        string[] key = publicKey.Split(' ', StringSplitOptions.TrimEntries);
        if (key.Length < 2 || !(key[0] + key[1]).All(c => char.IsAsciiLetterOrDigit(c) || c is '+' or '/' or '=' or '-' or '@' or '.'))
            return null;
        string line = key[0] + " " + key[1] + " modelr";
        return "umask 077; mkdir -p ~/.ssh; touch ~/.ssh/authorized_keys; "
            + $"grep -qF '{key[1]}' ~/.ssh/authorized_keys || echo '{line}' >> ~/.ssh/authorized_keys; echo 'The Mac now accepts this key.'";
    }

    /// <summary>Makes the key if it isn't there, and makes sure only this Windows user can read it.</summary>
    public static async Task<string?> MakeKeyAsync(ConnectionSettings settings, CancellationToken cancellationToken)
    {
        if (settings.KeyFile.Length == 0)
            return "Choose where the key file should go first.";
        if (!File.Exists(settings.KeyFile))
        {
            string keygen = Path.Combine(Path.GetDirectoryName(settings.SshProgram)!, "ssh-keygen.exe");
            if (!File.Exists(keygen))
                return "There is no ssh-keygen beside that ssh program.";
            Directory.CreateDirectory(Path.GetDirectoryName(settings.KeyFile)!);
            // No passphrase, because the app has to connect by itself.
            (int code, _, string errors) = await RunAsync(keygen,
                ["-q", "-t", "ed25519", "-C", "modelr", "-N", "", "-f", SshConfigEditor.Forward(settings.KeyFile)], cancellationToken).ConfigureAwait(false);
            if (code != 0)
                return "The key couldn't be made: " + errors.Trim();
        }
        KeepPrivate(settings.KeyFile);
        return null;
    }

    public string? OpenTerminal(ConnectionSettings settings) => Terminal(settings, null);

    public string? InstallAgent(ConnectionSettings settings) => Terminal(settings, Install);

    internal static string Timeout(TimeSpan patience) => $"ConnectTimeout={(int)patience.TotalSeconds}";

    internal static string[] Config(ConnectionSettings settings) => ["-F", SshConfigEditor.Forward(settings.SshConfig)];

    /// <summary>
    /// Opens ssh in its own window, where any password is typed, so the app never sees one. Everything that varies goes
    /// through the environment, so none of it is ever part of a command line that cmd reads.
    /// </summary>
    internal static ProcessStartInfo TerminalStart(ConnectionSettings settings, string? remote) =>
        new("cmd.exe")
        {
            UseShellExecute = false,
            Arguments = "/v:on /d /s /c \"title Modelr & \"!MODELR_SSH!\" -t -F \"!MODELR_CONFIG!\" !MODELR_ALIAS!"
                + (remote is null ? "" : " \"!MODELR_REMOTE!\"") + " & echo. & pause\"",
            Environment =
            {
                ["MODELR_SSH"] = settings.SshProgram,
                ["MODELR_CONFIG"] = SshConfigEditor.Forward(settings.SshConfig),
                ["MODELR_ALIAS"] = settings.Alias,
                ["MODELR_REMOTE"] = remote ?? "",
            },
        };

    private static string? Terminal(ConnectionSettings settings, string? remote)
    {
        try
        {
            using Process? window = Process.Start(TerminalStart(settings, remote));
            return null;
        }
        catch (Win32Exception exception)
        {
            return "The terminal couldn't be opened: " + exception.Message;
        }
    }

    private static async Task<(int Code, string Output, string Errors)> RunAsync(string program, string[] arguments, CancellationToken cancellationToken,
        TimeSpan connecting = default)
    {
        var start = new ProcessStartInfo(program, arguments)
        {
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        try
        {
            using Process process = Process.Start(start)!;
            process.StandardInput.Close();
            Task<string> output = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
            Task<string> errors = process.StandardError.ReadToEndAsync(CancellationToken.None);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(connecting + TimeSpan.FromSeconds(15));
            try
            {
                await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                cancellationToken.ThrowIfCancellationRequested();
                return (-1, "", "timed out");
            }
            return (process.ExitCode, await output.ConfigureAwait(false), await errors.ConfigureAwait(false));
        }
        catch (Win32Exception exception)
        {
            return (-1, "", "That ssh program couldn't be started: " + exception.Message);
        }
    }

    /// <summary>A new file takes its folder's permissions, which can let others in; ssh then refuses to use the key.</summary>
    private static void KeepPrivate(string path)
    {
        var rights = new FileSecurity();
        rights.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        rights.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.FullControl, AccessControlType.Allow));
        new FileInfo(path).SetAccessControl(rights);
    }

    // Latin-1 turns every byte into one character and back, so whatever else is in the file comes through untouched.
    private static string Read(string path) => File.Exists(path) ? File.ReadAllText(path, Encoding.Latin1) : "";

    private static ConnectionSettings AsBytes(ConnectionSettings settings) =>
        settings with { KeyFile = Encoding.Latin1.GetString(Encoding.UTF8.GetBytes(settings.KeyFile)) };
}
