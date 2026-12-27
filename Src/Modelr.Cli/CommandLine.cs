using System.Reflection;
using Modelr.Cli.Commands;
using Modelr.Client;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Modelr.Cli;

/// <summary>The commands there are, and what the program ends with: 0 worked, 1 didn't, 2 typed wrongly, 130 stopped with Ctrl+C.</summary>
internal static class CommandLine
{
    private const int Failed = 1;
    private const int Mistyped = 2;
    private const int Stopped = 130;

    /// <summary>Wide enough that nothing written to a file or another program is ever broken into two lines.</summary>
    private const int Unbroken = 1000;

    public static string Version { get; } =
        typeof(CommandLine).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";

    /// <summary>
    /// Where it writes. Color is for a terminal only: left to itself, Spectre.Console also adds it wherever it recognizes a build
    /// server, and a script would get the codes in its text.
    /// </summary>
    public static IAnsiConsole Screen(TextWriter output, bool isTerminal)
    {
        IAnsiConsole console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = isTerminal ? AnsiSupport.Detect : AnsiSupport.No,
            ColorSystem = isTerminal ? ColorSystemSupport.Detect : ColorSystemSupport.NoColors,
            Interactive = isTerminal ? InteractionSupport.Detect : InteractionSupport.No,
            Out = new AnsiConsoleOutput(output),
            Enrichment = new ProfileEnrichment { UseDefaultEnrichers = false },
        });
        if (!isTerminal)
            console.Profile.Width = Unbroken;
        return console;
    }

    public static async Task<int> RunAsync(IReadOnlyList<string> args, IAnsiConsole console, CancellationToken cancellationToken)
    {
        var app = new CommandApp();
        app.Configure(config =>
        {
            config.ConfigureConsole(console);
            config.SetApplicationName("modelr");
            config.SetApplicationVersion(Version);
            config.PropagateExceptions();
            config.AddCommand<StatusCommand>("status").WithDescription("The version, the queue, and what is keeping it from updating, if anything");
            config.AddCommand<HealthCommand>("health").WithDescription("Live gauges; Ctrl+C to stop");
            config.AddCommand<CheckCommand>("check").WithDescription("Look for a newer version now");
            config.AddCommand<UpdateCommand>("update").WithDescription("Look, and install a newer version if there is one");
            config.AddCommand<VersionCommand>("version").WithDescription("The installed version, even if the agent isn't running");
        });
        try
        {
            // "modelr help" as well as "modelr --help": it is what people type.
            return await app.RunAsync(args is ["help", ..] or [] ? ["--help"] : args, cancellationToken);
        }
        catch (CommandAppException exception)
        {
            console.Write(exception.Pretty ?? new Text(exception.Message + "\n"));
            console.WriteLine("See what there is with: modelr help");
            return Mistyped;
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            return Stopped;
        }
        catch (Exception exception) when (exception is AgentException || AgentControl.IsLost(exception))
        {
            console.WriteLine($"Version {Version} is installed, but it isn't answering.");
            console.WriteLine("If it was just started or updated, try again in a moment.");
            console.WriteLine("Its log is data/logs/agent.log, and anything from before it started is in data/logs/start.log.");
            return Failed;
        }
    }
}
