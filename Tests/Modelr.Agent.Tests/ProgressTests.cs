using Modelr.Agent.Modules;
using Modelr.Agent.Programs;
using Modelr.Core.Diagnostics;
using Modelr.Core.Modules;
using Modelr.Kit;

namespace Modelr.Agent.Tests;

/// <summary>How far a job has got, read from what its tool prints: lines copied from each tool's own source.</summary>
public sealed class ProgressTests
{
    private readonly List<int> _reported = [];

    [Fact]
    public void APythonProgressBarIsReadAndEachRedrawShownOnce()
    {
        var progress = new ProgressLines(Context());
        progress.Read("Denoising:  50%|#####     | 4/8 [00:10<00:10,  2.5s/it]").Should().BeTrue();
        progress.Read("Denoising:  50%|#####     | 4/8 [00:10<00:10,  2.5s/it]").Should().BeFalse("the same bar, drawn again");
        progress.Read("Loaded the model").Should().BeTrue();
        progress.Read("Denoising: 100%|##########| 8/8 [00:20<00:00,  2.5s/it]");
        _reported.Should().Equal(50, 100);
    }

    /// <summary>mflux: only its picture's 4 steps count, not the bar for loading the model before them.</summary>
    [Fact]
    public void OnlyTheBarWithTheRightNumberOfStepsCounts()
    {
        var progress = new ProgressLines(Context(), steps: 4);
        progress.Read("Loading checkpoint shards: 100%|##########| 2/2 [00:03<00:00]");
        progress.Read(" 25%|##5       | 1/4 [00:09<00:27, 9.1s/it]");
        progress.Read(" 75%|#######5  | 3/4 [00:27<00:09, 9.1s/it]");
        _reported.Should().Equal(25, 75);
    }

    /// <summary>ltx-2-mlx draws its bar again for its second stage: that carries on along the whole, never back to the start.</summary>
    [Fact]
    public void ABarDrawnAgainForTheNextStageCarriesOn()
    {
        var progress = new ProgressLines(Context(), 0, 100, only: "Denoising", passes: [60, 40]);
        progress.Read("Denoising:  50%|#####     | 4/8 [00:10<00:10]");
        progress.Read("Denoising: 100%|##########| 8/8 [00:20<00:00]");
        progress.Read("Decoding:  50%|#####     | 1/2 [00:01<00:01]");
        progress.Read("Denoising:   0%|          | 0/3 [00:00<?]");
        progress.Read("Denoising:  67%|######6   | 2/3 [00:30<00:15]");
        _reported.Should().Equal(30, 60, 86);
    }

    /// <summary>pixal3d.cpp's four passes, each from 0, after the 10% the background takes.</summary>
    [Fact]
    public void TheThreeDModelFollowsPixal3dsFourPasses()
    {
        var passes = new Modelr.Modules.Model.ModelModule.FlowPasses(new Run(Context()));
        foreach (string line in (string[])[
            "      [flow] [....................]  0/12    0.0s  starting",
            "      [flow] [####################] 12/12   20.1s  ~0s left",
            "      [flow] [....................]  0/12    0.0s  starting",
            "      [flow] [####################] 12/12   60.3s  ~0s left",
            "      [flow] [....................]  0/12    0.0s  starting",
            "      [flow] [##########..........]  6/12  480.0s  ~480s left",
            "      HR shape SLAT (960.2s)"])
            passes.Read(line);
        _reported.Should().Equal(10, 15, 15, 30, 30, 57);
    }

    private ModuleContext Context() =>
        new(Path.GetTempPath(), Path.GetTempPath(), Path.GetTempPath(), new ProgramRunner(new DiagLog(new MemorySink(), new LogRedactor())),
            _ => { }, _reported.Add);

    /// <summary>Just enough of a job for code that reports progress.</summary>
    private sealed class Run(ModuleContext context) : IModuleRun
    {
        public InputValues Values => throw new NotSupportedException();

        public string? Model => null;

        public string ModuleFolder => context.ModuleFolder;

        public string ToolsFolder => context.ToolsFolder;

        public string? EarlierInstall => null;

        public string WorkFolder => context.WorkFolder;

        public string? Secret(string name) => null;

        public void Say(string line) => context.Say(line);

        public void Progress(int percent) => context.Progress(percent);

        public Task<int> RunProgramAsync(ProgramStart program, CancellationToken cancellationToken, Action<string>? onLine = null) =>
            throw new NotSupportedException();

        public string NewOutput(string name, string extension) => throw new NotSupportedException();

        public void Keep(string path) => throw new NotSupportedException();
    }
}
