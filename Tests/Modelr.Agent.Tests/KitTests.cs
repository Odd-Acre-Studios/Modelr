using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Modelr.Agent.Modules;
using Modelr.Agent.Programs;
using Modelr.Core.Diagnostics;
using Modelr.Core.Modules;
using Modelr.Kit;
using Modelr.Modules.Sound;

namespace Modelr.Agent.Tests;

/// <summary>The shared ways modules install things, each tried for real where it can be.</summary>
public sealed class KitTests : IDisposable
{
    private readonly string _root = Directory.CreateDirectory(TestAgent.NewFolder()).FullName;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SourceCodeIsFetchedAtItsCommitAndAnyOtherIsRefused()
    {
        string repository = Directory.CreateDirectory(Path.Combine(_root, "repository")).FullName;
        Git(repository, "init", "-q");
        File.WriteAllText(Path.Combine(repository, "file.txt"), "first");
        Git(repository, "add", ".");
        Git(repository, "-c", "user.name=test", "-c", "user.email=test@example.invalid", "commit", "-q", "-m", "first");
        string commit = Git(repository, "rev-parse", "HEAD");
        Git(repository, "config", "uploadpack.allowAnySHA1InWant", "true");
        IModuleContext context = Context();

        var source = new GitSource("thing", repository, commit, "Get it");
        (await source.IsMetAsync(context, Token)).Should().BeFalse();
        await source.EnsureAsync(context, Token);
        (await source.IsMetAsync(context, Token)).Should().BeTrue();
        File.ReadAllText(Path.Combine(source.Folder(context), "file.txt")).Should().Be("first");

        var other = new GitSource("thing", repository, new string('1', 40), "Get it");
        await FluentActions.Awaiting(() => other.EnsureAsync(context, Token)).Should().ThrowAsync<ModuleFailedException>();
    }

    [Fact]
    public async Task ModelFilesAreCheckedAndADamagedOneIsNeverKept()
    {
        byte[] good = [1, 2, 3, 4, 5], damaged = [1, 2, 3, 4, 6];
        string sha = Convert.ToHexStringLower(SHA256.HashData(good));
        using var site = new HttpListener();
        int port = FreePort();
        site.Prefixes.Add($"http://127.0.0.1:{port}/");
        site.Start();
        byte[] serving = damaged;
        _ = Task.Run(async () =>
        {
            while (site.IsListening)
            {
                HttpListenerContext request = await site.GetContextAsync();
                request.Response.OutputStream.Write(serving);
                request.Response.Close();
            }
        }, Token);
        IModuleContext context = Context();
        var files = new HuggingFaceFiles("maker/model", new string('a', 40), [new ModelFile("dir/weights.bin", 5, sha)], "Get it")
        {
            Site = $"http://127.0.0.1:{port}",
        };

        await FluentActions.Awaiting(() => files.EnsureAsync(context, Token)).Should().ThrowAsync<ModuleFailedException>().WithMessage("*damaged*");
        File.Exists(files.PathOf(context, "dir/weights.bin")).Should().BeFalse();
        Directory.EnumerateFiles(_root, "*.partial", SearchOption.AllDirectories).Should().BeEmpty();

        serving = good;
        await files.EnsureAsync(context, Token);
        (await files.IsMetAsync(context, Token)).Should().BeTrue();
        site.Stop();
    }

    /// <summary>The same as the old script's run.sh, which was tried on the Mac.</summary>
    [Theory]
    [InlineData(true, false, 0, "[0]highpass=f=25,silenceremove=start_periods=1:start_threshold=-50dB:detection=peak,areverse,silenceremove=start_periods=1:start_threshold=-50dB:detection=peak,afade=t=in:d=0.02,areverse,aformat=channel_layouts=mono")]
    [InlineData(false, false, 0, "[0]highpass=f=25")]
    [InlineData(true, true, 1, "[0]highpass=f=100,highpass=f=100,atrim=start=1,asetpts=PTS-STARTPTS[a1];[1]highpass=f=100,highpass=f=100,atrim=end=1,asetpts=PTS-STARTPTS[b1];[a1][b1]acrossfade=d=1:c1=qsin:c2=qsin,aformat=channel_layouts=mono")]
    [InlineData(false, true, 2, "[0]highpass=f=25,atrim=start=2,asetpts=PTS-STARTPTS[a1];[1]highpass=f=25,atrim=end=2,asetpts=PTS-STARTPTS[b1];[a1][b1]acrossfade=d=2:c1=qsin:c2=qsin")]
    public void TheSoundIsShapedAsTheOldScriptDidIt(bool effect, bool loop, int blend, string filter) =>
        SoundModule.Filter(effect, loop, blend).Should().Be(filter);

    [Fact]
    public void TheLoudestPointIsReadFromFfmpeg()
    {
        SoundModule.Peak(["[Parsed_volumedetect_0 @ 0x1] mean_volume: -20.1 dB", "[Parsed_volumedetect_0 @ 0x1] max_volume: -3.5 dB"]).Should().Be(-3.5);
        SoundModule.Peak(["max_volume: -inf dB"]).Should().BeNull();
        SoundModule.Peak(["nothing"]).Should().BeNull();
    }

    /// <summary>Its Python and packages, really installed on a Mac from the lock file. Not the 5 GB model.</summary>
    [Fact]
    public async Task TheSoundModulesPythonInstallsOnAMac()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS() && Environment.GetEnvironmentVariable("MODELR_REAL_SETUP") == "1", "Only on CI's Mac.");
        string folder = Path.GetDirectoryName(typeof(SoundModule).Assembly.Location)!;
        IModuleContext context = Context(folder);
        foreach (IRequirement requirement in new SoundModule().Requirements.Where(r => r is not HuggingFaceFiles and not Homebrew))
        {
            await requirement.EnsureAsync(context, Token);
            (await requirement.IsMetAsync(context, Token)).Should().BeTrue(requirement.Id);
        }
    }

    public void Dispose()
    {
        // Git marks its files read only, which Windows won't delete.
        foreach (string file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(_root, recursive: true);
    }

    private ModuleContext Context(string? moduleFolder = null)
    {
        var said = new List<string>();
        return new ModuleContext(moduleFolder ?? _root, Directory.CreateDirectory(Path.Combine(_root, "tools")).FullName,
            Directory.CreateDirectory(Path.Combine(_root, "work")).FullName, new ProgramRunner(new DiagLog(new MemorySink(), new LogRedactor())),
            said.Add, _ => { });
    }

    private static string Git(string folder, params string[] arguments)
    {
        var start = new ProcessStartInfo("git", arguments) { WorkingDirectory = folder, RedirectStandardOutput = true };
        using Process git = Process.Start(start)!;
        string output = git.StandardOutput.ReadToEnd().Trim();
        git.WaitForExit();
        git.ExitCode.Should().Be(0, "git " + string.Join(' ', arguments));
        return output;
    }

    private static int FreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }
}
