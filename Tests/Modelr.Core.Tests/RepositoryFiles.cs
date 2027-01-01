namespace Modelr.Core.Tests;

/// <summary>The files a person wrote here, for the convention tests to walk.</summary>
internal static class RepositoryFiles
{
    private static readonly string[] Types =
    [
        ".cs", ".axaml", ".md", ".sh", ".py", ".csproj", ".props", ".targets", ".slnx", ".yml", ".json", ".manifest", ".toml",
    ];

    // Not tools/: that is the old script, kept only on Matt's computer to port from.
    private static readonly string[] Folders = ["Src", "Molds", "Tests", "Docs", "Scripts", ".github", ".githooks"];

    public static IEnumerable<string> Authored() =>
        Directory.EnumerateFiles(RepositoryPaths.Root)
            .Concat(Folders.Select(RepositoryPaths.Resolve).Where(Directory.Exists)
                .SelectMany(folder => Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)))
            .Where(file => Types.Contains(Path.GetExtension(file)) && !IsBuildOutput(file));

    private static bool IsBuildOutput(string file) =>
        Path.GetRelativePath(RepositoryPaths.Root, file).Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj");
}
