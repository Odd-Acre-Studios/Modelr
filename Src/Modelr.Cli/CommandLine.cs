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

    public static async Task<int> RunAsync(IReadOnlyList<string> args, IAnsiConsole console, Surroundings around, CancellationToken cancellationToken)
    {
        // A module's options are its own, and only the agent knows them: they are set aside for the command to read.
        bool making = around.Place is not null && args is ["make", { } module, ..] && !module.StartsWith('-');
        var rest = new Rest(making ? [.. args.Skip(2)] : []);
        if (making)
            args = [.. args.Take(2)];
        var app = new CommandApp();
        app.Configure(config =>
        {
            config.ConfigureConsole(console);
            config.SetApplicationName("modelr");
            config.SetApplicationVersion(Version);
            config.PropagateExceptions();
            config.Settings.Registrar.RegisterInstance(around);
            config.Settings.Registrar.RegisterInstance(rest);
            if (around.Place is not null)
                AddMaking(config);
            config.AddCommand<StatusCommand>("status").WithDescription("The version, the queue, and what is keeping it from updating, if anything");
            config.AddCommand<HealthCommand>("health").WithDescription("Live gauges; Ctrl+C to stop");
            config.AddCommand<CheckCommand>("check").WithDescription(around.Place is null ? "Look for a newer version now" : "Look for a newer version of the agent now");
            config.AddCommand<UpdateCommand>("update").WithDescription(around.Place is null
                ? "Look, and install a newer version if there is one"
                : "Install a newer version of the agent on the Mac, if there is one. The app updates itself");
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
        catch (MistypedException exception)
        {
            console.WriteLine(exception.Message);
            return Mistyped;
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            return Stopped;
        }
        catch (Exception exception) when (exception is AgentException || AgentControl.IsLost(exception))
        {
            foreach (string line in around.Explain(exception))
                console.WriteLine(line);
            return Failed;
        }
    }

    private static void AddMaking(IConfigurator config)
    {
        config.AddCommand<ModulesCommand>("modules").WithDescription("What can be made, and whether it is set up");
        config.AddCommand<MakeCommand>("make").WithDescription("Make something. Its options: modelr make <MODULE> --help");
        config.AddCommand<SetupCommand>("setup").WithDescription("Set a module up on the Mac");
        config.AddCommand<QueueCommand>("queue").WithDescription("What is being made, what waits, and what was made last");
        config.AddCommand<PauseCommand>("pause").WithDescription("Pause the queue");
        config.AddCommand<ResumeCommand>("resume").WithDescription("Let the queue go on");
        config.AddCommand<CancelCommand>("cancel").WithDescription("Cancel a job");
        config.AddCommand<OutputCommand>("output").WithDescription("What a job's program said, such as why it failed");
        config.AddCommand<ResultsCommand>("results").WithDescription("Everything made, and where it is");
        config.AddCommand<SaveCommand>("save").WithDescription("Save the results that aren't on this PC yet");
    }
}
