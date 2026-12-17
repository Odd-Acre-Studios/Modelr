using System.Text.RegularExpressions;

namespace Modelr.Core.Tests;

/// <summary>Rules from STANDARDS.md that nothing else would notice being broken.</summary>
public sealed partial class ConventionTests
{
    [Fact]
    public void EverythingIsPlainAscii()
    {
        List<string> offenders = [];
        foreach (string file in RepositoryFiles.Authored())
        {
            foreach ((int number, string line) in File.ReadLines(file).Index())
            {
                if (line.Any(c => c > 0x7F))
                    offenders.Add($"{Path.GetRelativePath(RepositoryPaths.Root, file)}:{number + 1}");
            }
        }
        offenders.Should().BeEmpty("write \"-\", \"...\" and straight quotes, and other characters as escapes");
    }

    [Fact]
    public void CoreIsPure()
    {
        File.ReadAllText(RepositoryPaths.Resolve("Src/Modelr.Core/Modelr.Core.csproj"))
            .Should().NotContain("PackageReference").And.NotContain("ProjectReference");
        Directory.EnumerateFiles(RepositoryPaths.Resolve("Src/Modelr.Core"), "*.cs", SearchOption.AllDirectories)
            .Where(f => NativeCall().IsMatch(File.ReadAllText(f))).Should().BeEmpty();
    }

    /// <summary>What keeps one module from breaking another: it can't see them, or the agent.</summary>
    [Fact]
    public void AModuleReferencesOnlyCore()
    {
        foreach (string project in Directory.EnumerateFiles(RepositoryPaths.Resolve("Src/Modules"), "*.csproj", SearchOption.AllDirectories))
        {
            Reference().Matches(File.ReadAllText(project)).Select(m => Path.GetFileName(m.Groups[1].Value.Replace('\\', '/')))
                .Should().Equal(["Modelr.Core.csproj"], Path.GetFileName(project) + " must work without any other project");
        }
    }

    [Theory]
    [InlineData("useDefault = true")]
    [InlineData("id = \"non-placeholder-url\"")]
    [InlineData("id = \"user-folder-path\"")]
    [InlineData("id = \"mac-home-folder\"")]
    [InlineData("id = \"lan-address\"")]
    [InlineData("id = \"email-address\"")]
    public void TheSecretScanKeepsEveryRule(string rule) =>
        File.ReadAllText(RepositoryPaths.Resolve(".gitleaks.toml")).Should().Contain(rule);

    [Fact]
    public void TheSecretScanRunsBeforeCommitsAndOverTheWholeHistory()
    {
        File.ReadAllText(RepositoryPaths.Resolve(".githooks/pre-commit")).Should().Contain("gitleaks git --staged");
        File.ReadAllText(RepositoryPaths.Resolve(".github/workflows/ci.yml"))
            .Should().Contain("fetch-depth: 0").And.Contain("gitleaks git . --config .gitleaks.toml");
    }

    [Fact]
    public void TheOldScriptIsNeverPublished() =>
        File.ReadAllLines(RepositoryPaths.Resolve(".gitignore")).Should().Contain("/tools/");

    [GeneratedRegex(@"\[(DllImport|LibraryImport)\b")]
    private static partial Regex NativeCall();

    [GeneratedRegex("<ProjectReference Include=\"([^\"]+)\"")]
    private static partial Regex Reference();
}
