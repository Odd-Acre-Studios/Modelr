using System.Security.AccessControl;
using System.Security.Principal;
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

    /// <summary>
    /// The record of results from before they could be removed is read as it was: what was saved stays saved, and is not
    /// downloaded again. A saved result whose file is then deleted is removed, for good.
    /// </summary>
    [Fact]
    public void ResultsSavedBeforeStaySavedAndADeletedOneIsRemovedForGood()
    {
        string picture = Path.Combine(_folder, "fox.png"), index = Path.Combine(_folder, "results.json");
        File.WriteAllText(picture, "x");
        File.WriteAllText(index, System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, string> { ["id1"] = picture }));

        var results = new ResultFiles(index);
        results.PathOf("id1").Should().Be(picture);
        results.Saved().Select(f => f.Name).Should().Equal("fox.png");
        results.IsRemoved("id1").Should().BeFalse();

        File.Delete(picture);
        results.IsRemoved("id1").Should().BeTrue();
        new ResultFiles(index).IsRemoved("id1").Should().BeTrue("remembered");
        new ResultFiles(index).Saved().Should().BeEmpty();
    }

    [Fact]
    public void WhereAJobsResultsGoIsRememberedForTheNewestJobs()
    {
        string index = Path.Combine(_folder, "results.json");
        new ResultFiles(index).SendTo(@"D:\reports", ["job-0001"]);
        new ResultFiles(index).SendTo("", ["job-0002"]);
        new ResultFiles(index).FolderOf("job-0001").Should().Be(@"D:\reports");
        new ResultFiles(index).FolderOf("job-0002").Should().Be("", "the usual folder was asked for");
        new ResultFiles(index).FolderOf("job-0003").Should().BeNull("it wasn't queued here");

        new ResultFiles(index).SendTo("", Enumerable.Range(3, 1000).Select(n => $"job-{n:0000}"));
        new ResultFiles(index).FolderOf("job-0001").Should().BeNull("it is the oldest of too many");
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
            autoStart.Apply(false, "");
            autoStart.IsEnabled.Should().BeFalse();
        }
        finally
        {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\Modelr.Tests", throwOnMissingSubKey: false);
        }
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
