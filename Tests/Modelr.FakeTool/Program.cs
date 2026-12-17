using System.Diagnostics;
using System.Globalization;
using System.Text;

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
            // Starts another that sleeps, and waits with it or leaves it behind.
            case ["parent", var then]:
                using (Process child = Start("sleep", "120"))
                {
                    Console.WriteLine("child " + child.Id.ToString(CultureInfo.InvariantCulture));
                    await Task.Delay(TimeSpan.FromSeconds(then == "leave" ? 2 : 120));
                }
                return 0;
            case ["read"]:
                Console.WriteLine("input: " + (await Console.In.ReadLineAsync() ?? "none"));
                return 0;
            default:
                return 2;
        }
    }

    private static Process Start(params string[] args)
    {
        var start = new ProcessStartInfo("dotnet") { ArgumentList = { typeof(Program).Assembly.Location }, UseShellExecute = false };
        foreach (string arg in args)
            start.ArgumentList.Add(arg);
        return Process.Start(start)!;
    }
}
