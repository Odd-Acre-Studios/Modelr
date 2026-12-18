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

    /// <summary>
    /// A model that needs an account: nothing without a token, a clear reason for a refused one, and with one, each file
    /// checked against Hugging Face's own list. A download that stopped carries on where it was.
    /// </summary>
    [Fact]
    public async Task AModelThatNeedsAnAccountUsesTheSavedTokenAndChecksEveryFile()
    {
        byte[] large = [.. Enumerable.Range(0, 5000).Select(i => (byte)i)], small = "{\"a\":1}"u8.ToArray();
        string largeSha = Convert.ToHexStringLower(SHA256.HashData(large));
        string smallBlob = Convert.ToHexStringLower(SHA1.HashData([.. System.Text.Encoding.ASCII.GetBytes($"blob {small.Length}\0"), .. small]));
        List<string> asked = [];
        using var site = new HttpListener();
        int port = FreePort();
        site.Prefixes.Add($"http://127.0.0.1:{port}/");
        site.Start();
        _ = Task.Run(async () =>
        {
            while (site.IsListening)
            {
                HttpListenerContext call = await site.GetContextAsync();
                string path = call.Request.Url!.AbsolutePath;
                asked.Add(path + " " + call.Request.Headers["Range"]);
                if (call.Request.Headers["Authorization"] != "Bearer hf_right")
                    call.Response.StatusCode = 401;
                else if (path.Contains("/api/", StringComparison.Ordinal))
                    call.Response.OutputStream.Write(System.Text.Encoding.UTF8.GetBytes(
                        $$$"""[{"type":"file","path":"big.bin","size":5000,"oid":"x","lfs":{"oid":"{{{largeSha}}}"}},{"type":"file","path":"config.json","size":{{{small.Length}}},"oid":"{{{smallBlob}}}"}]"""));
                else
                {
                    byte[] body = path.EndsWith("big.bin", StringComparison.Ordinal) ? large : small;
                    int from = call.Request.Headers["Range"] is { } range ? int.Parse(range[6..^1], System.Globalization.CultureInfo.InvariantCulture) : 0;
                    call.Response.StatusCode = from > 0 ? 206 : 200;
                    call.Response.OutputStream.Write(body.AsSpan(from));
                }
                call.Response.Close();
            }
        }, Token);
        var files = new HuggingFaceFiles("maker/gated", new string('b', 40), [new ModelFile("big.bin", 5000), new ModelFile("config.json", small.Length)],
            "Get it", needsAccount: true) { Site = $"http://127.0.0.1:{port}" };

        string? token = null;
        IModuleContext context = Context(secrets: _ => token);
        await FluentActions.Awaiting(() => files.EnsureAsync(context, Token)).Should().ThrowAsync<ModuleFailedException>().WithMessage("*save a Hugging Face token*");
        asked.Should().BeEmpty("nothing is asked for without a token");
        token = "hf_wrong";
        await FluentActions.Awaiting(() => files.EnsureAsync(context, Token)).Should().ThrowAsync<ModuleFailedException>().WithMessage("*can read gated models*");

        token = "hf_right";
        // As if an earlier download had stopped part way.
        Directory.CreateDirectory(files.Folder(context));
        File.WriteAllBytes(files.PathOf(context, "big.bin") + ".partial", large[..1234]);
        await files.EnsureAsync(context, Token);

        (await files.IsMetAsync(context, Token)).Should().BeTrue();
        File.ReadAllBytes(files.PathOf(context, "big.bin")).Should().Equal(large);
        asked.Should().Contain(a => a.EndsWith("big.bin bytes=1234-", StringComparison.Ordinal), "it carried on where it stopped");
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

    [Theory]
    [InlineData(1024, 1024, 640, 640)]
    [InlineData(1920, 1080, 768, 512)]
    [InlineData(1080, 1920, 512, 768)]
    [InlineData(1000, 1200, 640, 640)]
    public void AClipTakesItsShapeFromTheStartingPicture(int width, int height, int clipWidth, int clipHeight) =>
        Modelr.Modules.Video.VideoModule.Frame((width, height)).Should().Be((clipWidth, clipHeight));

    [Theory]
    [InlineData("Blender 5.3.1", "5.3.1")]
    [InlineData("Blender 5.4", "5.4")]
    [InlineData("Blender 4.2.0 LTS", "4.2.0")]
    [InlineData("\tbuild date: 2026-11-02", null)]
    public void BlendersVersionIsReadFromWhatItSays(string line, string? version) =>
        Modelr.Modules.GameReady.Blender.Parse(line).Should().Be(version is null ? null : Version.Parse(version));

    [Fact]
    public void TheLoudestPointIsReadFromFfmpeg()
    {
        SoundModule.Peak(["[Parsed_volumedetect_0 @ 0x1] mean_volume: -20.1 dB", "[Parsed_volumedetect_0 @ 0x1] max_volume: -3.5 dB"]).Should().Be(-3.5);
        SoundModule.Peak(["max_volume: -inf dB"]).Should().BeNull();
        SoundModule.Peak(["nothing"]).Should().BeNull();
    }

    /// <summary>
    /// Every module's setup, really done on a Mac: tools installed, source fetched, programs built. Not the model files,
    /// which run to tens of GB and are checked file by file anyway.
    /// </summary>
    [Theory]
    [InlineData(typeof(SoundModule))]
    [InlineData(typeof(Modelr.Modules.Model.ModelModule))]
    [InlineData(typeof(Modelr.Modules.Video.VideoModule))]
    public async Task AModulesSetupWorksOnAMac(Type module)
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS() && Environment.GetEnvironmentVariable("MODELR_REAL_SETUP") == "1", "Only on CI's Mac.");
        IModuleContext context = Context(Path.GetDirectoryName(module.Assembly.Location)!);
        foreach (IRequirement requirement in ((IModule)Activator.CreateInstance(module)!).Requirements.Where(r => r is not HuggingFaceFiles))
        {
            // As the agent does it: only what is missing. Some, like Apple's compiler, can only be checked.
            if (!await requirement.IsMetAsync(context, Token))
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

    private ModuleContext Context(string? moduleFolder = null, Func<string, string?>? secrets = null)
    {
        var said = new List<string>();
        return new ModuleContext(moduleFolder ?? _root, Directory.CreateDirectory(Path.Combine(_root, "tools")).FullName,
            Directory.CreateDirectory(Path.Combine(_root, "work")).FullName, new ProgramRunner(new DiagLog(new MemorySink(), new LogRedactor())),
            said.Add, _ => { }, secrets);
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
