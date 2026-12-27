using System.Text.RegularExpressions;

namespace Modelr.Core.Tests;

/// <summary>Keeps Docs right: a page nobody can find, or a pointer to nothing, is worse than none. Modules' pages are checked with the modules.</summary>
public sealed partial class DocsTests
{
    private static readonly string Docs = RepositoryPaths.Resolve("Docs");

    [Fact]
    public void EveryLinkLeadsSomewhere()
    {
        List<string> dead = [];
        foreach (string file in RepositoryFiles.Authored().Where(f => Path.GetExtension(f) == ".md"))
        {
            foreach (string link in Links(file))
            {
                string[] parts = link.Split('#');
                string target = parts[0].Length == 0 ? file : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, parts[0]));
                if (!File.Exists(target) && !Directory.Exists(target) || parts.Length > 1 && !Headings(target).Contains(parts[1]))
                    dead.Add($"{Path.GetRelativePath(RepositoryPaths.Root, file)}: {link}");
            }
        }
        dead.Should().BeEmpty();
    }

    [Fact]
    public void EveryPageIsInAnIndex()
    {
        HashSet<string> listed = [.. Directory.EnumerateFiles(Docs, "README.md", SearchOption.AllDirectories)
            .SelectMany(index => Links(index).Select(link => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(index)!, link.Split('#')[0]))))];
        Directory.EnumerateFiles(Docs, "*.md", SearchOption.AllDirectories).Where(page => page != Path.Combine(Docs, "README.md") && !listed.Contains(page))
            .Select(page => Path.GetRelativePath(Docs, page)).Should().BeEmpty("Docs/README.md, or its folder's own, is where they are looked for");
    }

    /// <summary>A code file or folder named on a page and since moved sends the reader looking for nothing.</summary>
    [Fact]
    public void EveryFileNamedInFullIsThere() =>
        Directory.EnumerateFiles(Docs, "*.md", SearchOption.AllDirectories)
            .SelectMany(page => NamedFile().Matches(File.ReadAllText(page)).Select(m => m.Groups[1].Value))
            .Where(path => !path.Contains("Modules.Resize", StringComparison.Ordinal)) // the example of a new one
            .Distinct().Where(path => !Path.Exists(RepositoryPaths.Resolve(path))).Should().BeEmpty();

    [Fact]
    public void EveryCommandIsOnTheCommandsPage()
    {
        string page = File.ReadAllText(Path.Combine(Docs, "cli", "README.md"));
        List<string> commands = [.. Command().Matches(File.ReadAllText(RepositoryPaths.Resolve("Src/Modelr.Cli/CommandLine.cs"))).Select(m => m.Groups[1].Value)];
        commands.Should().HaveCountGreaterThan(10);
        commands.Where(name => !Regex.IsMatch(page, $"`modelr {name}[` ]")).Should().BeEmpty();
    }

    private static IEnumerable<string> Links(string file) =>
        Link().Matches(Example().Replace(File.ReadAllText(file), "")).Select(m => m.Groups[1].Value).Where(link => !link.Contains("://", StringComparison.Ordinal));

    /// <summary>As GitHub turns headings into anchors.</summary>
    private static IEnumerable<string> Headings(string file) => File.ReadLines(file).Where(line => line.StartsWith('#'))
        .Select(line => NotInAnAnchor().Replace(line.TrimStart('#').Trim().ToLowerInvariant(), "").Replace(' ', '-'));

    [GeneratedRegex(@"\]\(([^)\s]+)\)")]
    private static partial Regex Link();

    [GeneratedRegex("```.*?```", RegexOptions.Singleline)]
    private static partial Regex Example();

    [GeneratedRegex(@"`((?:Src|Tests|Deploy|Scripts)/[\w./-]+)`")]
    private static partial Regex NamedFile();

    [GeneratedRegex(@"AddCommand<\w+>\(""(\w+)""\)")]
    private static partial Regex Command();

    [GeneratedRegex(@"[^\w\- ]")]
    private static partial Regex NotInAnAnchor();
}
