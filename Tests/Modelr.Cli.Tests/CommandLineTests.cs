using System.Net;
using System.Net.Sockets;
using System.Text;
using Modelr.Core.Api;
using Modelr.Core.Health;
using Spectre.Console;

namespace Modelr.Cli.Tests;

/// <summary>How the commands look and end. What they do is tested in Modelr.Client.Tests.</summary>
public sealed class CommandLineTests
{
    private static readonly ReportLine[] Lines =
    [
        new("Heat", "3, TOO HOT (jobs stop at 2)", GaugeTone.Bad),
        new("Processor", "50%", GaugeTone.Normal, 50),
        new("Memory", "[odd] text", GaugeTone.Warm, 100),
        new("Swap", "can't be read", GaugeTone.Unknown),
    ];

    private static readonly string[] Drawn =
    [
        "Heat      3, TOO HOT (jobs stop at 2)",
        "Processor [###############...............] 50%",
        "Memory    [##############################] [odd] text",
        "Swap      can't be read",
    ];

    [Fact]
    public void AReportReadsTheSameWithAndWithoutColor()
    {
        (IAnsiConsole plain, StringWriter text) = Console();
        plain.Write(Report.Draw(Lines));
        Said(text).Should().Equal(Drawn);

        (IAnsiConsole colored, StringWriter codes) = Console(color: true);
        colored.Write(Report.Draw(Lines));
        codes.ToString().Should().Contain("\u001b[");
        System.Text.RegularExpressions.Regex.Replace(codes.ToString(), "\u001b\\[[0-9;]*m", "").ReplaceLineEndings("\n").TrimEnd()
            .Should().Be(string.Join("\n", Drawn));
    }

    [Theory]
    [InlineData("help")]
    [InlineData("--help")]
    [InlineData("")]
    public async Task HelpListsEveryCommand(string typed)
    {
        (int code, string[] said) = await RunAsync(typed.Length == 0 ? [] : [typed]);
        code.Should().Be(0);
        foreach (string command in new[] { "status", "health", "check", "update", "version" })
            said.Should().Contain(line => line.TrimStart().StartsWith(command + " ", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("dance")]
    [InlineData("status", "--port", "0")]
    [InlineData("status", "--port", "many")]
    public async Task TypingItWronglySaysWhatToDo(params string[] typed)
    {
        (int code, string[] said) = await RunAsync(typed);
        code.Should().Be(2);
        said.Should().HaveCountGreaterThan(1);
        said[^1].Should().Be("See what there is with: modelr help");
    }

    [Theory]
    [InlineData("status")]
    [InlineData("health")]
    [InlineData("check")]
    [InlineData("update")]
    public async Task NothingAnsweringIsSaidPlainly(string command)
    {
        using var taken = new TcpListener(IPAddress.Loopback, 0);
        taken.Start();
        int port = ((IPEndPoint)taken.LocalEndpoint).Port;
        taken.Stop(); // nothing listens there now
        (int code, string[] said) = await RunAsync([command, "--port", $"{port}"]);
        code.Should().Be(1);
        said.Should().HaveCount(3);
        said[0].Should().Be($"Version {CommandLine.Version} is installed, but it isn't answering.");
    }

    /// <summary>Spectre.Console colors its text on a build server even when a program reads it. GitHub's own runs do this for real.</summary>
    [Fact]
    public async Task AScriptNeverGetsColorCodes()
    {
        string? before = Environment.GetEnvironmentVariable("GITHUB_ACTIONS");
        Environment.SetEnvironmentVariable("GITHUB_ACTIONS", "true");
        try
        {
            foreach (string typed in new[] { "help", "dance" })
                string.Concat((await RunAsync([typed])).Said).Should().NotContain("\u001b");
        }
        finally
        {
            Environment.SetEnvironmentVariable("GITHUB_ACTIONS", before);
        }
    }

    [Fact]
    public async Task TheVersionNeedsNoAgent() =>
        (await RunAsync(["version", "--port", "1"])).Should().BeEquivalentTo((0, new[] { CommandLine.Version }));

    [Fact]
    public async Task StoppingItEndsAsCtrlCDoes()
    {
        using var stopped = new CancellationTokenSource();
        await stopped.CancelAsync();
        (IAnsiConsole console, _) = Console();
        (await CommandLine.RunAsync(["status", "--port", "1"], console, new OnTheMac(), stopped.Token)).Should().Be(130);
    }

    private static async Task<(int Code, string[] Said)> RunAsync(string[] args)
    {
        (IAnsiConsole console, StringWriter text) = Console();
        int code = await CommandLine.RunAsync(args, console, new OnTheMac(), TestContext.Current.CancellationToken);
        return (code, Said(text));
    }

    private static string[] Said(StringWriter text) => [.. text.ToString().ReplaceLineEndings("\n").TrimEnd('\n').Split('\n').Select(l => l.TrimEnd())];

    private static (IAnsiConsole, StringWriter) Console(bool color = false)
    {
        var text = new StringWriter(new StringBuilder());
        return (!color ? CommandLine.Screen(text, isTerminal: false) : AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = AnsiSupport.Yes,
            ColorSystem = ColorSystemSupport.TrueColor,
            Out = new AnsiConsoleOutput(text),
        }), text);
    }
}
