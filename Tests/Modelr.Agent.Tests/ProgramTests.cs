using System.Diagnostics;

namespace Modelr.Agent.Tests;

/// <summary>The agent's program itself, as start.sh and an older Mac's modelr script call it.</summary>
public sealed class ProgramTests
{
    [Fact]
    public async Task ItSaysItsVersionAndRefusesWhatItDoesntKnow()
    {
        (await RunAsync("version")).Should().Be((0, AgentHost.Version, ""));
        (int code, _, string errors) = await RunAsync("--what");
        code.Should().Be(2);
        errors.Should().Be(AgentOptions.Usage.ReplaceLineEndings("\n").Trim());
    }

    /// <summary>A Mac updating from before there was a modelr-cli still sends its commands here until the new version is proved.</summary>
    [Fact]
    public async Task ACommandIsHandedToTheCommandLineWithItsAnswerAndCode()
    {
        (int code, string output, string errors) = await RunAsync("status", "--port", $"{LocalSite.FreePort()}");
        code.Should().Be(1);
        (output + errors).Should().Contain("isn't answering");
        (code, _, _) = await RunAsync("nonsense");
        code.Should().Be(2);
    }

    private static async Task<(int Code, string Output, string Errors)> RunAsync(params string[] arguments)
    {
        using Process program = Process.Start(new ProcessStartInfo("dotnet", [Path.Combine(AppContext.BaseDirectory, "modelr-agent.dll"), .. arguments])
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        })!;
        Task<string> output = program.StandardOutput.ReadToEndAsync(), errors = program.StandardError.ReadToEndAsync();
        await program.WaitForExitAsync(TestContext.Current.CancellationToken);
        return (program.ExitCode, (await output).ReplaceLineEndings("\n").Trim(), (await errors).ReplaceLineEndings("\n").Trim());
    }
}
