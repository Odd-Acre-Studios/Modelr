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
        (HttpListener listener, int port) = LocalSite.Start();
        using HttpListener site = listener;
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
        (HttpListener listener, int port) = LocalSite.Start();
        using HttpListener site = listener;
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

    /// <summary>What the old script left in ~/ai-studio, laid out as it did it, at the versions Modelr pins.</summary>
    private string OldInstall(bool sameVersions = true)
    {
        string old = Directory.CreateDirectory(Path.Combine(_root, "ai-studio")).FullName;
        void Make(params string[] path) => Touch(Path.Combine([old, .. path]));
        void Head(string folder, string commit) => Touch(Path.Combine(old, folder, ".git", "HEAD"), commit + "\n");
        Make("bin", "uv");
        Make("bin", "mflux-generate-flux2");
        Directory.CreateDirectory(Path.Combine(old, "tools", "mflux", "lib", "python3.12", "site-packages", $"mflux-{(sameVersions ? "0.24.0" : "0.23.0")}.dist-info"));
        Head("stable-audio-3", sameVersions ? "4007b6f2987bcb760626c2b4ae3e3541753984e9" : new string('1', 40));
        Make("stable-audio-3", "optimized", "mlx", ".venv", "bin", "python");
        foreach (string file in (string[])["dit_medium_f16.npz", "same_l_decoder_f32.npz", "t5gemma_f16.npz"])
            Make("models", "hub", "models--stabilityai--stable-audio-3-optimized", "snapshots", "abc", "MLX", file);
        Head("pixal3d-cpp", sameVersions ? "c89126d7c8daabcd7635c73bc826e33107bcd038" : new string('2', 40));
        Make("pixal3d-cpp", "build", "trellis-cli");
        foreach (string file in (string[])["pixal3d-models.json", "LICENSE.md", "MIT_LICENSE.md", "DINOV3_LICENSE.md", "dinov3.gguf", "pixal3d_naf.gguf",
            "pixal3d_ss_flow_sv.gguf", "ss_dec.gguf", "pixal3d_shape_flow_512_sv.gguf", "pixal3d_shape_flow_1024_sv.gguf", "shape_dec.gguf",
            "pixal3d_tex_flow_1024_sv.gguf", "tex_dec.gguf", "birefnet.gguf"])
            Make("models", "pixal3d-sv", file);
        Make("models", "birefnet", "q8", "birefnet.gguf");
        Head("ltx-2-mlx", sameVersions ? "b82b97e3d000e01361f8cfcb745244b15b89a521" : new string('3', 40));
        Make("ltx-2-mlx", ".venv", "bin", "ltx-2-mlx");
        foreach (ModelFile file in VideoFiles())
            Make("models", "ltx-2.5-mlx-q8", file.Path);
        return old;
    }

    private static IEnumerable<ModelFile> VideoFiles() =>
        new Modelr.Modules.Video.VideoModule().Requirements.OfType<HuggingFaceFiles>().Single().Files;

    /// <summary>
    /// Matt's Mac already has every tool, from the old script, and he won't install them again (2026-12-17): each module
    /// must find and use them. Only what Modelr can't see from here (Homebrew, Apple's compiler, Blender) is left out.
    /// </summary>
    [Theory]
    [InlineData(typeof(Modelr.Modules.Image.ImageModule))]
    [InlineData(typeof(SoundModule))]
    [InlineData(typeof(Modelr.Modules.Model.ModelModule))]
    [InlineData(typeof(Modelr.Modules.Video.VideoModule))]
    public async Task WhatTheOldScriptInstalledIsUsedAsItIs(Type module)
    {
        string old = OldInstall();
        IModuleContext context = Context(earlier: old);
        foreach (IRequirement requirement in Ours(module))
            (await requirement.IsMetAsync(context, Token)).Should().BeTrue(requirement.Id + " is already in " + old);
        Directory.EnumerateFileSystemEntries(Path.Combine(_root, "tools")).Should().BeEmpty("nothing was installed again");
    }

    [Theory]
    [InlineData(typeof(Modelr.Modules.Image.ImageModule), "Update mflux in", "from 0.23.0 to 0.24.0")]
    [InlineData(typeof(SoundModule), "Update stable-audio-3 in", "stable-audio-3 to the version that was checked")]
    [InlineData(typeof(Modelr.Modules.Model.ModelModule), "Update pixal3d.cpp in", "pixal3d-cpp to the version that was checked")]
    [InlineData(typeof(Modelr.Modules.Video.VideoModule), "Update ltx-2-mlx in", "ltx-2-mlx to the version that was checked")]
    public async Task AnOldCopyAtAnotherVersionIsOfferedAnUpdateWhereItIs(Type module, string start, string end)
    {
        IModuleContext context = Context(earlier: OldInstall(sameVersions: false));
        List<string> plans = [];
        foreach (IRequirement requirement in Ours(module))
        {
            if (!await requirement.IsMetAsync(context, Token))
                plans.Add(requirement.Describe(context));
        }
        plans.Should().Contain(p => p.StartsWith(start, StringComparison.Ordinal) && p.Contains(end, StringComparison.Ordinal)
            && p.Contains(Path.Combine(_root, "ai-studio"), StringComparison.Ordinal));
    }

    /// <summary>For real, with git: the old copy is moved to the checked commit where it is, and what was built from it is built again.</summary>
    [Fact]
    public async Task AnOldCopyIsUpdatedWhereItIsAndWhatWasBuiltFromItIsBuiltAgain()
    {
        string repository = Directory.CreateDirectory(Path.Combine(_root, "repository")).FullName;
        Git(repository, "init", "-q");
        string first = CommitFile(repository, "first"), second = CommitFile(repository, "second");
        Git(repository, "config", "uploadpack.allowAnySHA1InWant", "true");
        string old = Directory.CreateDirectory(Path.Combine(_root, "ai-studio")).FullName;
        string copy = Path.Combine(old, "thing");
        Git(_root, "clone", "-q", repository, copy);
        Git(copy, "-c", "advice.detachedHead=false", "checkout", "-q", first);
        Touch(Path.Combine(copy, "build", "program"));
        IModuleContext context = Context(earlier: old);
        var source = new GitSource("thing", repository, second, "Get it", earlier: "thing");
        var build = new CMakeBuild(source, "program", [], new Homebrew("cmake", "cmake", ""), new Homebrew("ninja", "ninja", ""), "Build it");

        (await source.IsMetAsync(context, Token)).Should().BeFalse();
        source.Describe(context).Should().Be($"Update thing in {copy} to the version that was checked");
        await source.EnsureAsync(context, Token);

        (await source.IsMetAsync(context, Token)).Should().BeTrue();
        source.Folder(context).Should().Be(copy, "it stayed where it was");
        File.ReadAllText(Path.Combine(copy, "file.txt")).Should().Be("second");
        (await build.IsMetAsync(context, Token)).Should().BeFalse("its program was built from the old code");
        build.Describe(context).Should().StartWith("Build program again");
    }

    private IEnumerable<IRequirement> Ours(Type module) => ((IModule)Activator.CreateInstance(module)!).Requirements
        .Where(r => r is not Homebrew and not AppleCompiler && r.GetType().Name != "Blender");

    private static string CommitFile(string repository, string text)
    {
        File.WriteAllText(Path.Combine(repository, "file.txt"), text);
        Git(repository, "add", ".");
        Git(repository, "-c", "user.name=test", "-c", "user.email=test@example.invalid", "commit", "-q", "-m", text);
        return Git(repository, "rev-parse", "HEAD");
    }

    private static void Touch(string path, string text = "x")
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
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
    [InlineData(typeof(Modelr.Modules.Voice.VoiceModule))]
    [InlineData(typeof(Modelr.Modules.VoiceDesign.VoiceDesignModule))]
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

    private ModuleContext Context(string? moduleFolder = null, Func<string, string?>? secrets = null, string? earlier = null)
    {
        var said = new List<string>();
        return new ModuleContext(moduleFolder ?? _root, Directory.CreateDirectory(Path.Combine(_root, "tools")).FullName,
            Directory.CreateDirectory(Path.Combine(_root, "work")).FullName, new ProgramRunner(new DiagLog(new MemorySink(), new LogRedactor())),
            said.Add, _ => { }, secrets, earlier);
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

    /// <summary>Two tests side by side can find the same port free: the second takes another, instead of failing.</summary>
    [Fact]
    public void ATestSiteWhosePortWasJustTakenUsesAnother()
    {
        (HttpListener first, int taken) = LocalSite.Start();
        using HttpListener one = first;
        var ports = new Queue<int>([taken, LocalSite.FreePort(), LocalSite.FreePort(), LocalSite.FreePort()]);
        (HttpListener second, int port) = LocalSite.Start(ports.Dequeue);
        using HttpListener two = second;
        port.Should().NotBe(taken);
        ports.Should().HaveCountLessThan(3);
    }
}
