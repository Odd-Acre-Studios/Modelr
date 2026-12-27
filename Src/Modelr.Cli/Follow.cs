using Modelr.Client;
using Modelr.Core.Api;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace Modelr.Cli;

/// <summary>Shows jobs until they end: in a terminal as they go, and to a file or another program only what came of them.</summary>
internal static class Follow
{
    public static async Task<bool> RunAsync(IAnsiConsole console, AgentConnection connection, Workplace place, IReadOnlyList<JobView> jobs,
        CancellationToken cancellationToken)
    {
        List<string> ids = [.. jobs.Select(j => j.Job.Id)];
        try
        {
            if (!console.Profile.Out.IsTerminal)
                return await new JobFollower(connection, place.Keeper, _ => { }, line => console.Write(Report.Draw([line]))).RunAsync(ids, cancellationToken);
            // What is said stays above; how things are now is drawn over itself below. Only the newest of a great many, as
            // more than fits on the screen can't be drawn over.
            List<ReportLine> said = [];
            IReadOnlyList<ReportLine> now = [];
            bool worked = false;
            await console.Live(new Text("")).AutoClear(true).StartAsync(async live =>
            {
                worked = await new JobFollower(connection, place.Keeper, lines => { now = lines; Draw(); }, line => { said.Add(line); Draw(); })
                    .RunAsync(ids, cancellationToken);

                void Draw()
                {
                    IReadOnlyList<ReportLine> all = [.. said.TakeLast(Math.Max(3, console.Profile.Height - 6)), .. now];
                    live.UpdateTarget(all.Count == 0 ? new Text("") : Report.Draw(all));
                    live.Refresh();
                }
            }).ContinueWith(live =>
            {
                if (said.Count > 0)
                    console.Write(Report.Draw(said)); // whole, now that nothing is drawn over it
                return live;
            }, TaskScheduler.Default).Unwrap();
            return worked;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            console.WriteLine("It goes on on the Mac. See it with: modelr queue. Get what it makes with: modelr save");
            throw;
        }
    }
}
