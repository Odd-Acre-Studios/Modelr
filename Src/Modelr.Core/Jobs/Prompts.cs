namespace Modelr.Core.Jobs;

/// <summary>Several prompts typed at once, one per line, become one job each.</summary>
public static class Prompts
{
    public static IReadOnlyList<string> Split(string typed) =>
        [.. typed.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0)];
}
