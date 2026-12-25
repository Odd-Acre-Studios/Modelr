using Modelr.Core.Modules;
using Modelr.Kit;
using Modelr.Modules.Voice;
using Modelr.Modules.VoiceDesign;

namespace Modelr.Agent.Tests;

/// <summary>The Voice and Voice design modules, with their programs stood in for: what they start, and what they make of it.</summary>
public sealed class VoiceTests : IDisposable
{
    private const string Qwen = "qwen3-tts-base", Chatterbox = "chatterbox-v3";

    private readonly string _root = Directory.CreateDirectory(TestAgent.NewFolder()).FullName;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ALineIsSpokenOfflineWithTheChosenModelAndEveryTakeIsKept()
    {
        var run = new FakeRun(_root, Chatterbox) { Effect = "monster" };
        await new VoiceModule().RunAsync(run, Token);

        ProgramStart python = run.Started.Single(p => p.Arguments[0].EndsWith("Modelr.Modules.Voice.py", StringComparison.Ordinal));
        python.Arguments[1].Should().Be("chatterbox");
        python.Arguments[2].Should().Contain("chatterbox-multilingual-v3");
        python.Arguments[3].Should().Contain("S3TokenizerV2");
        python.Arguments.Should().Contain(FakeRun.Line, "it arrives as it was typed");
        python.Environment["HF_HUB_OFFLINE"].Should().Be("1", "a download of its own would go around the checks");
        run.Started.Count(p => p.Arguments.Contains(VoiceModule.Filter("monster"))).Should().Be(3);
        run.Started.Should().Contain(p => p.Arguments.Contains("volume=5.5dB,alimiter=limit=0.89:level=false"), "from -23.5 to -18 LUFS");
        run.Kept.Should().Equal("boss-1.wav", "boss-2.wav", "boss-3.wav");
    }

    [Fact]
    public async Task ATakeThatWentWrongIsLeftOutAndAJobWithNoneFails()
    {
        var some = new FakeRun(_root, Qwen) { Missing = [2] };
        await new VoiceModule().RunAsync(some, Token);
        some.Kept.Should().Equal("boss-1.wav", "boss-3.wav");
        some.Said.Should().Contain(s => s.StartsWith("Take 2 rambled on", StringComparison.Ordinal));

        var none = new FakeRun(_root, Qwen) { Missing = [1, 2, 3] };
        await FluentActions.Awaiting(() => new VoiceModule().RunAsync(none, Token)).Should().ThrowAsync<ModuleFailedException>().WithMessage("No take came out right*");

        var silent = new FakeRun(_root, Qwen) { Loudness = "-70.0" };
        await FluentActions.Awaiting(() => new VoiceModule().RunAsync(silent, Token)).Should().ThrowAsync<ModuleFailedException>().WithMessage("No take came out right*");
    }

    /// <summary>A designed voice keeps its words inside it, and Voice lines finds them there, unless others are typed.</summary>
    [Fact]
    public async Task ADesignedVoiceBringsItsOwnWords()
    {
        const string Words = "Go = 5; #back\\slash \"you\", and stay close to the fire until the morning comes.";
        var design = new FakeRun(_root, "qwen3-tts-voice-design") { Prompt = "old, slow", Words = Words.Replace(", and", ",\n and", StringComparison.Ordinal) };
        await new VoiceDesignModule().RunAsync(design, Token);
        ProgramStart python = design.Started[0];
        python.Arguments[0].Should().EndWith("Modelr.Modules.VoiceDesign.py");
        python.Arguments.Skip(2).Take(2).Should().Equal("old, slow", Words);
        python.Environment["HF_HUB_OFFLINE"].Should().Be("1");
        design.Kept.Should().Equal("boss-1.wav", "boss-2.wav", "boss-3.wav");
        design.Started.Count(p => p.Arguments.Contains("comment=Modelr words: " + Words)).Should().Be(3);

        // As ffmpeg writes it out.
        const string Comment = "comment=Modelr words: Go \\= 5\\; \\#back\\\\slash \"you\", and stay close to the fire until the morning comes.";
        var line = new FakeRun(_root, Qwen) { Comment = Comment };
        await new VoiceModule().RunAsync(line, Token);
        line.Python.Arguments[5].Should().Be(Words);

        var typed = new FakeRun(_root, Qwen) { Comment = Comment, Words = "Others." };
        await new VoiceModule().RunAsync(typed, Token);
        typed.Python.Arguments[5].Should().Be("Others.");

        var anyone = new FakeRun(_root, Qwen) { Comment = "comment=Read for LibriVox" };
        await new VoiceModule().RunAsync(anyone, Token);
        anyone.Python.Arguments[5].Should().BeEmpty("another file's comment isn't its words");
    }

    [Theory]
    [InlineData(59)]
    [InlineData(301)]
    public async Task AVoiceNeedsEnoughToSayToBeCopied(int length)
    {
        var run = new FakeRun(_root, "qwen3-tts-voice-design") { Words = new string('a', length) };
        await FluentActions.Awaiting(() => new VoiceDesignModule().RunAsync(run, Token)).Should().ThrowAsync<ModuleFailedException>().WithMessage("*from 60 to 300*");
        run.Started.Should().BeEmpty();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(31)]
    public async Task ARecordingOfTheWrongLengthIsRefusedBeforeAnythingIsSpoken(int seconds)
    {
        var run = new FakeRun(_root, Qwen) { RecordingSeconds = seconds };
        await FluentActions.Awaiting(() => new VoiceModule().RunAsync(run, Token)).Should().ThrowAsync<ModuleFailedException>().WithMessage("The recording should be from 3 to 30*");
        run.Started.Should().ContainSingle();
    }

    [Fact]
    public async Task ALineTooLongToSpeakAtOnceIsRefused()
    {
        var run = new FakeRun(_root, Qwen) { Prompt = new string('a', 501) };
        await FluentActions.Awaiting(() => new VoiceModule().RunAsync(run, Token)).Should().ThrowAsync<ModuleFailedException>().WithMessage("*501 characters*");
        run.Started.Should().BeEmpty();
    }

    /// <summary>Everything big comes through the agent, checked and under the speed limit, and only for the model chosen.</summary>
    [Fact]
    public void EachModelBringsOnlyItsOwnFilesEachWithAChecksum()
    {
        var module = new VoiceModule();
        module.Requirements.Should().NotContain(r => r is HuggingFaceFiles);
        module.ModelRequirements(Qwen).Should().ContainSingle();
        module.ModelRequirements(Chatterbox).Should().HaveCount(2, "the model and its speech tokenizer");
        foreach (HuggingFaceFiles files in new IModule[] { module, new VoiceDesignModule() }
            .SelectMany(m => m.Description.Models.SelectMany(model => m.ModelRequirements(model.Id))).Cast<HuggingFaceFiles>())
            files.Files.Should().OnlyContain(f => f.Bytes > 0 && f.Sha256!.Length == 64, files.Id);
    }

    /// <summary>ffmpeg finds no loudness in less than 0.4 seconds, so a grunt was taken for silence and left out.</summary>
    [Fact]
    public async Task AGruntIsMeasuredSeveralTimesInARowSoItIsLongEnough()
    {
        var run = new FakeRun(_root, Qwen) { Prompt = "Hup." };
        await new VoiceModule().RunAsync(run, Token);
        run.Started.Where(p => p.Arguments[^1] == "-" && p.Arguments.Contains("null")).Should().HaveCount(3)
            .And.OnlyContain(p => p.Arguments.Any(a => a.StartsWith("aloop=loop=4:", StringComparison.Ordinal)));
    }

    [Fact]
    public void TheLoudnessIsReadFromFfmpegsSummary()
    {
        Speech.Measured(["[Parsed_ebur128_0 @ 0x1] Summary:", "  Integrated loudness:", "    I:         -23.5 LUFS", "    Threshold: -33.6 LUFS"]).Should().Be(-23.5);
        Speech.Measured(["nothing"]).Should().BeNull();
    }

    [Theory]
    [InlineData("none", ",areverse")]
    [InlineData("deep", ",areverse,asetrate=20400,aresample=24000,atempo=1.1765")]
    [InlineData("radio", ",areverse,highpass=f=400,lowpass=f=3200,acompressor=threshold=0.1:ratio=6")]
    public void SilenceIsTrimmedThenTheEffectAdded(string effect, string end) =>
        VoiceModule.Filter(effect).Should().StartWith("[0]highpass=f=60,silenceremove").And.EndWith(end);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private sealed class FakeRun(string root, string model) : IModuleRun
    {
        public const string Line = "-5 gold? \"You\" dare $HOME me!";

        public string Prompt { get; init; } = Line;

        public string Effect { get; init; } = "none";

        public string? Words { get; init; }

        /// <summary>What ffmpeg finds inside the recording.</summary>
        public string? Comment { get; init; }

        public ProgramStart Python => Started.Single(p => p.Arguments[0].EndsWith(".py", StringComparison.Ordinal));

        public int RecordingSeconds { get; init; } = 10;

        public string Loudness { get; init; } = "-23.5";

        public int[] Missing { get; init; } = [];

        public List<ProgramStart> Started { get; } = [];

        public List<string> Said { get; } = [];

        public List<string> Kept { get; } = [];

        public InputValues Values => new(new Dictionary<string, string>
        {
            ["prompt"] = Prompt, ["name"] = "boss", ["takes"] = "3", ["intensity"] = "0.7", ["effect"] = Effect,
        }.Concat(Words is null ? [] : [KeyValuePair.Create("words", Words)]).ToDictionary(), new Dictionary<string, string> { ["recording"] = "voice.flac" });

        public string? Model => model;

        public string ModuleFolder => root;

        public string ToolsFolder => root;

        public string? EarlierInstall => null;

        public string WorkFolder { get; } = Directory.CreateDirectory(Path.Combine(root, Guid.NewGuid().ToString("N"))).FullName;

        public string? Secret(string name) => null;

        public void Say(string line) => Said.Add(line);

        public void Progress(int percent)
        {
        }

        public string NewOutput(string name, string extension) => Path.Combine(WorkFolder, $"{name}.{extension}");

        public void Keep(string path) => Kept.Add(Path.GetFileName(path));

        public Task<int> RunProgramAsync(ProgramStart program, CancellationToken cancellationToken, Action<string>? onLine = null)
        {
            Started.Add(program);
            string last = program.Arguments[^1];
            if (program.Arguments[0].EndsWith(".py", StringComparison.Ordinal))
            {
                foreach (string take in program.Arguments.Where(a => a.Contains("take-", StringComparison.Ordinal) && !Missing.Any(m => a.EndsWith($"take-{m}.wav", StringComparison.Ordinal))))
                    File.WriteAllText(take, "sound");
            }
            else if (program.Arguments.Contains("ffmetadata"))
            {
                onLine?.Invoke(";FFMETADATA1");
                onLine?.Invoke(Comment ?? "encoder=Lavf61");
            }
            else if (last == "-")
            {
                onLine?.Invoke($"    I:         {Loudness} LUFS");
            }
            else
            {
                File.WriteAllBytes(last, new byte[last.EndsWith("recording.wav", StringComparison.Ordinal) ? RecordingSeconds * 48_000 : 1]);
            }
            return Task.FromResult(0);
        }
    }
}
