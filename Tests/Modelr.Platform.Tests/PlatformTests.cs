using System.Net;
using System.Net.Sockets;
using System.Security.AccessControl;
using System.Security.Principal;
using Modelr.Client;
using Modelr.Core.Connection;
using Modelr.Core.Diagnostics;
using Modelr.Core.Settings;

namespace Modelr.Platform.Tests;

public sealed class PlatformTests : IDisposable
{
    private readonly string _folder = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "Modelr.Tests", Guid.NewGuid().ToString("N"))).FullName;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void SettingsComeBackAsTheyWereAndADamagedFileIsSetAside()
    {
        string path = Path.Combine(_folder, "data", "settings.json");
        var settings = new AppSettings { Connection = Details(), Window = new WindowPlacement(10, 20, 800, 600) };
        new AppSettingsFile(path).Save(settings);
        new AppSettingsFile(path).Load().Should().Be(settings);

        File.WriteAllText(path, "{ not json");
        new AppSettingsFile(path).Load().Should().Be(new AppSettings());
        File.Exists(path + ".unreadable").Should().BeTrue();
    }

    [Fact]
    public void WritingTheAliasKeepsEveryOtherByteAndABackup()
    {
        // Bytes that aren't valid text in any one encoding, as an old file can have.
        byte[] before = [.. "Host old\n  # caf"u8, 0xE9, 0xFF, (byte)'\n'];
        ConnectionSettings details = Details();
        File.WriteAllBytes(details.SshConfig, before);
        SshTools ssh = Tools();

        ssh.WriteAlias(details, ssh.PlanAlias(details));

        File.ReadAllBytes(details.SshConfig).AsSpan(0, before.Length).ToArray().Should().Equal(before);
        File.ReadAllBytes(Directory.GetFiles(_folder, "config.before-modelr-*").Single()).Should().Equal(before);
    }

    /// <summary>The ssh programs really on this PC must read the alias as it was meant.</summary>
    [Fact]
    public async Task EverySshHereUnderstandsTheAlias()
    {
        SshTools ssh = Tools();
        IReadOnlyList<SshChoice> found = ssh.Find();
        Assert.SkipWhen(found.Count == 0, "There is no ssh here.");
        foreach (SshChoice choice in found)
        {
            ConnectionSettings details = Details() with { SshProgram = choice.Program };
            File.Delete(details.SshConfig);
            ssh.WriteAlias(details, ssh.PlanAlias(details));
            // Nothing is listening there, so getting as far as trying means the alias and its details were right.
            string? problem = await ssh.TestAsync(details with { SshPort = 9 }, Token);
            problem.Should().Contain("another port", choice.Name + " must see the port in the alias, not the one just typed");
            (await ssh.TestAsync(details, Token)).Should().Contain("isn't accepting SSH", choice.Name);
        }
    }

    /// <summary>A busy Mac takes the connection, but its ssh doesn't get to say anything. What the real programs print then tells it from one that is off.</summary>
    [Fact]
    public async Task EverySshHereTellsABusyMacFromOneThatIsOff()
    {
        SshTools ssh = Tools();
        Assert.SkipWhen(ssh.Find().Count == 0, "There is no ssh here.");
        using var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start(); // never accepts, which looks the same from the other side
        foreach (SshChoice choice in ssh.Find())
        {
            ConnectionSettings busy = Details() with { SshProgram = choice.Program, SshPort = ((IPEndPoint)silent.LocalEndpoint).Port };
            (await ClosedAsync(busy)).Should().Be(SshText.Busy, choice.Name);
            // An address kept for examples, so nobody is there.
            (await ClosedAsync(busy with { Address = "192.0.2.1" })).Should().NotBe(SshText.Busy, choice.Name);
        }

        async Task<string> ClosedAsync(ConnectionSettings details)
        {
            File.Delete(details.SshConfig);
            ssh.WriteAlias(details, ssh.PlanAlias(details));
            using ITunnel tunnel = SshTunnel.Open(details, TimeSpan.FromSeconds(2));
            return await tunnel.Closed.WaitAsync(TimeSpan.FromSeconds(30), Token);
        }
    }

    [Fact]
    public async Task ANewKeyCanOnlyBeReadByThisUserWhateverItsFolderAllows()
    {
        IReadOnlyList<SshChoice> found = Tools().Find();
        Assert.SkipWhen(found.Count == 0, "There is no ssh here.");
        var folder = new DirectoryInfo(Path.Combine(_folder, "open to all"));
        folder.Create();
        DirectorySecurity open = folder.GetAccessControl();
        open.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.WorldSid, null), FileSystemRights.Modify,
            InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        folder.SetAccessControl(open);
        string key = Path.Combine(folder.FullName, "key");

        (await SshTools.MakeKeyAsync(Details() with { SshProgram = found[0].Program, KeyFile = key }, Token)).Should().BeNull();

        AuthorizationRuleCollection rules = new FileInfo(key).GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier));
        rules.Cast<FileSystemAccessRule>().Select(r => r.IdentityReference).Should().Equal(WindowsIdentity.GetCurrent().User!);
        File.ReadAllText(key + ".pub").Trim().Should().StartWith("ssh-ed25519 ").And.EndWith(" modelr", "it doesn't name this PC or its user");
    }

    [Fact]
    public void StartWithWindowsPointsAtTheProgramAndCanBeTurnedOff()
    {
        // A key of the test's own, never the real Run key.
        string key = @"Software\Modelr.Tests\" + Guid.NewGuid().ToString("N");
        var autoStart = new AutoStart(key);
        try
        {
            autoStart.Apply(true, @"C:\Program Files\Modelr\Modelr.exe");
            (autoStart.IsEnabled, autoStart.Command).Should().Be((true, "\"C:\\Program Files\\Modelr\\Modelr.exe\""));
            autoStart.Forget(@"C:\Other\Modelr.exe");
            autoStart.IsEnabled.Should().BeTrue("another copy was uninstalled");
            autoStart.Forget(@"C:\Program Files\Modelr\Modelr.exe");
            autoStart.IsEnabled.Should().BeFalse();
            autoStart.Apply(true, @"C:\Program Files\Modelr\Modelr.exe");
            autoStart.Apply(false, "");
            autoStart.IsEnabled.Should().BeFalse();
        }
        finally
        {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\Modelr.Tests", throwOnMissingSubKey: false);
        }
    }

    /// <summary>The rest of a person's PATH is theirs: it has to come out exactly as it went in.</summary>
    [Theory]
    [InlineData(@"C:\one;%USERPROFILE%\bin;;C:\two words", @"C:\one;%USERPROFILE%\bin;;C:\two words;C:\Modelr\cli")]
    [InlineData(@"%USERPROFILE%\bin;", @"%USERPROFILE%\bin;C:\Modelr\cli;")]
    [InlineData(@"C:\one;c:\modelr\CLI\;C:\two", @"C:\one;c:\modelr\CLI\;C:\two")]
    [InlineData(null, @"C:\Modelr\cli")]
    public void TheCommandIsAddedToThePathOnceAndTakenOffAgain(string? before, string after)
    {
        string name = @"Software\Modelr.Tests\" + Guid.NewGuid().ToString("N");
        using Microsoft.Win32.RegistryKey key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(name);
        try
        {
            if (before is not null)
                key.SetValue("Path", before, Microsoft.Win32.RegistryValueKind.ExpandString);
            var path = new CommandPath(name);
            path.Add(CommandPath.FolderIn(@"C:\Modelr\"));
            path.Add(@"C:\Modelr\cli");
            Now().Should().Be(after);
            key.GetValueKind("Path").Should().Be(Microsoft.Win32.RegistryValueKind.ExpandString);

            path.Remove(@"C:\Modelr\cli");
            if (before != after)
                Now().Should().Be(before ?? "");
            Now().Should().NotContainEquivalentOf("modelr");
        }
        finally
        {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(name, throwOnMissingSubKey: false);
        }

        string? Now() => key.GetValue("Path", null, Microsoft.Win32.RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
    }

    [Fact]
    public void ASecondCopyIsTurnedAway()
    {
        string name = Guid.NewGuid().ToString("N");
        using var first = new SingleInstance(name, name);
        first.TryAcquire().Should().BeTrue();
        bool second = true;
        var other = new Thread(() =>
        {
            using var copy = new SingleInstance(name, name);
            second = copy.TryAcquire();
        });
        other.Start();
        other.Join();
        second.Should().BeFalse();
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static SshTools Tools() => new(new DiagLog(new Nowhere(), new LogRedactor()));

    // This PC, on a port where nothing listens.
    private ConnectionSettings Details() => new()
    {
        Address = "127.0.0.1",
        SshPort = 1,
        User = "someone",
        Alias = "modelr-test",
        SshProgram = @"C:\ssh\ssh.exe",
        SshConfig = Path.Combine(_folder, "config"),
    };

    private sealed class Nowhere : IDiagSink
    {
        public void Write(DiagLevel level, string scope, string message)
        {
        }
    }
}
