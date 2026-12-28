using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Modelr.FakeTool;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        switch (args)
        {
            // Writes the prompt exactly as it arrived, so a test can tell if anything on the way changed it.
            case ["write", var path, var prompt]:
                Console.WriteLine("step 1 of 2");
                Console.Error.WriteLine("step 2 of 2");
                await File.WriteAllTextAsync(path, prompt);
                Console.WriteLine("Saved " + path);
                return 0;
            case ["fail"]:
                Console.Error.WriteLine("STOP: it was told to fail");
                return 3;
            case ["sleep", var seconds]:
                Console.WriteLine("sleeping " + Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
                await Task.Delay(TimeSpan.FromSeconds(int.Parse(seconds, CultureInfo.InvariantCulture)));
                return 0;
            // Starts another that sleeps, and waits with it, leaves it behind after a while, or is gone at once.
            case ["parent", var then]:
                using (Process child = Start("sleep", "120"))
                {
                    Console.WriteLine("child " + child.Id.ToString(CultureInfo.InvariantCulture));
                    await Task.Delay(TimeSpan.FromSeconds(then switch { "quit" => 0, "leave" => 2, _ => 120 }));
                }
                return 0;
            case ["read"]:
                Console.WriteLine("input: " + (await Console.In.ReadLineAsync() ?? "none"));
                return 0;
            // The rules program that comes with a build for the Fight lab.
            case []:
                await PaperKnights.AnswerAsync(Console.In, Console.Out);
                return 0;
            // A game that can play itself, as the playtest module starts one.
            case ["-batchmode", "-nographics", "-logFile", "-", "-playtest", var plan, "-playtest-out", var folder]:
                return await PlayAsync(plan, folder);
            default:
                return 2;
        }
    }

    /// <summary>Does what the scenario says, once for each word: a number after a word means only for that seed.</summary>
    private static async Task<int> PlayAsync(string planFile, string folder)
    {
        using JsonDocument plan = JsonDocument.Parse(await File.ReadAllTextAsync(planFile));
        int seed = plan.RootElement.GetProperty("seed").GetInt32();
        double minutes = plan.RootElement.GetProperty("minutes").GetDouble();
        // The short trial run comes first, and only "trial" is about that.
        string scenario = plan.RootElement.GetProperty("scenario").GetString()!;
        string[] words = [.. scenario.Split(' ')
            .Where(w => (minutes < 1) == w.StartsWith("trial-", StringComparison.Ordinal)).Select(w => w.Replace("trial-", "", StringComparison.Ordinal))];
        bool Told(string what) => words.Contains(what) || words.Contains(what + seed.ToString(CultureInfo.InvariantCulture));

        Console.WriteLine("Loading level 0");
        Console.WriteLine("[playtest] progress 10");
        if (Told("refuse"))
        {
            Console.WriteLine("[playtest] failed: 'moon=9' isn't something this game can test.");
            return 3;
        }
        if (Told("keep"))
            Keep(folder, seed);
        if (Told("large"))
            await File.WriteAllBytesAsync(Path.Combine(Directory.CreateDirectory(Path.Combine(folder, "keep")).FullName, "large.bin"), new byte[100_000]);
        if (Told("link"))
            await LinkAsync(Path.Combine(Directory.CreateDirectory(Path.Combine(folder, "keep")).FullName, "out"), AppContext.BaseDirectory);
        if (Told("all-link"))
            await LinkAsync(Path.Combine(folder, "keep"), AppContext.BaseDirectory);
        if (Told("crash"))
        {
            Console.Error.WriteLine("NullReferenceException in Dragon.Update");
            return 139;
        }
        if (Told("freeze"))
        {
            // Stuck, but with plenty to say.
            while (true)
            {
                Console.WriteLine("path not found, trying again");
                await Task.Delay(50);
            }
        }
        if (Told("slow"))
            await Task.Delay(1500);
        if (Told("silent"))
            return 0;
        Console.WriteLine("[playtest] progress 90");
        bool knights = scenario.StartsWith('{');
        (string outcome, double took) = knights ? PaperKnights.Fight(scenario, seed) : (seed % 2 == 0 ? "cleared" : "died", 0);
        string fingerprint = Told("chance") ? Guid.NewGuid().ToString("N") : seed.ToString("x8", CultureInfo.InvariantCulture);
        await File.WriteAllTextAsync(Path.Combine(folder, "result.json"), JsonSerializer.Serialize(new
        {
            contract = 1,
            outcome,
            fingerprint,
            errors = Told("error") ? ["the <b>dragon</b> has no teeth"] : Array.Empty<string>(),
            numbers = knights ? [new { name = "Minutes fought", value = took }] : new[] { new { name = "Kills", value = seed * 10.0 } },
        }));
        Console.WriteLine("[playtest] done");
        return 0;
    }

    private static void Keep(string folder, int seed)
    {
        string fights = Directory.CreateDirectory(Path.Combine(folder, "keep", "fights")).FullName;
        File.WriteAllText(Path.Combine(fights, "a.tsv"), "fight " + seed.ToString(CultureInfo.InvariantCulture));
        File.WriteAllText(Path.Combine(folder, "keep", "empty.txt"), "");
    }

    /// <summary>A link to a folder. Windows lets anyone make a junction, but not a symbolic link.</summary>
    private static async Task LinkAsync(string link, string target)
    {
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(link, target);
            return;
        }
        using Process made = Process.Start(new ProcessStartInfo("cmd.exe")
        {
            ArgumentList = { "/c", "mklink", "/J", link, Path.TrimEndingDirectorySeparator(target) }, UseShellExecute = false,
        })!;
        await made.WaitForExitAsync();
    }

    private static Process Start(params string[] args)
    {
        var start = new ProcessStartInfo("dotnet") { ArgumentList = { typeof(Program).Assembly.Location }, UseShellExecute = false };
        foreach (string arg in args)
            start.ArgumentList.Add(arg);
        return Process.Start(start)!;
    }
}
