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

    /// <summary>
    /// What a person can do is written once, in Modelr.Client, for the window and the commands alike. It has no screen and no
    /// packages, and neither of those queues, sends or saves anything itself.
    /// </summary>
    [Fact]
    public void WhatThePersonCanDoIsOnlyInTheClient()
    {
        File.ReadAllText(RepositoryPaths.Resolve("Src/Modelr.Client/Modelr.Client.csproj")).Should().NotContain("PackageReference").And.NotContain("Windows");
        foreach (string folder in new[] { "Src/Modelr.App", "Src/Modelr.Agent/Commands" })
        {
            foreach (string file in Directory.EnumerateFiles(RepositoryPaths.Resolve(folder), "*.cs", SearchOption.AllDirectories))
                OwnWork().Matches(File.ReadAllText(file)).Select(m => m.Value).Should().BeEmpty(Path.GetFileName(file) + " leaves it to Modelr.Client");
        }
    }

    /// <summary>What keeps one module from breaking another: it can't see them, or the agent.</summary>
    [Fact]
    public void AModuleReferencesOnlyCoreAndTheKit()
    {
        foreach (string project in Directory.EnumerateFiles(RepositoryPaths.Resolve("Src/Modules"), "*.csproj", SearchOption.AllDirectories))
        {
            Reference().Matches(File.ReadAllText(project)).Select(m => Path.GetFileName(m.Groups[1].Value.Replace('\\', '/')))
                .Should().BeSubsetOf(["Modelr.Core.csproj", "Modelr.Kit.csproj"], Path.GetFileName(project) + " must work without any other project");
        }
    }

    /// <summary>A module that is in one solution and not the other would be built for the PC but never for the Mac.</summary>
    [Fact]
    public void EveryModuleIsInBothSolutions()
    {
        string all = File.ReadAllText(RepositoryPaths.Resolve("Modelr.slnx"));
        string agent = File.ReadAllText(RepositoryPaths.Resolve("Modelr.Agent.slnx"));
        foreach (string project in Directory.EnumerateFiles(RepositoryPaths.Resolve("Src/Modules"), "*.csproj", SearchOption.AllDirectories))
        {
            string path = Path.GetRelativePath(RepositoryPaths.Root, project).Replace('\\', '/');
            all.Should().Contain(path);
            agent.Should().Contain(path);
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

    /// <summary>Running a button's command skips the button: it could be covered, disabled or wired to nothing.</summary>
    [Fact]
    public void EveryButtonIsReallyClickedByATestAndNoTestRunsACommandInstead()
    {
        string tests = string.Concat(Directory.EnumerateFiles(RepositoryPaths.Resolve("Tests/Modelr.App.Tests"), "*.cs").Select(File.ReadAllText));
        CommandRun().Matches(tests).Select(m => m.Value).Should().BeEmpty("a test clicks the button");
        foreach (string view in Directory.EnumerateFiles(RepositoryPaths.Resolve("Src/Modelr.App"), "*.axaml", SearchOption.AllDirectories))
        {
            foreach (Match button in Button().Matches(File.ReadAllText(view)))
            {
                string name = ButtonName().Match(button.Value).Groups[1].Value;
                name.Should().NotBeEmpty("a test needs a name to click it by: " + button.Value);
                // Click("Name"), or a button on one row of a list, found by its name and clicked.
                tests.Should().Match(t => t.Contains($"Click(\"{name}\")") || t.Contains($"ClickWhenReadyAsync(\"{name}\")")
                    || t.Contains($"\"{name}\"));"), name + " is clicked by a test");
            }
        }
    }

    [GeneratedRegex(@"Command!?\??\.Execute|\.ExecuteAsync\(|RaiseEvent\(")]
    private static partial Regex CommandRun();

    [GeneratedRegex(@"new HttpClient|new NewJob|\.(QueueAsync|UploadAsync|DownloadAsync|DeleteFileAsync|SaveSettingsAsync|SaveSecretAsync|InstallUpdateAsync)\(client|client\.(QueueAsync|UploadAsync|DownloadAsync|DeleteFileAsync|SaveSettingsAsync|SaveSecretAsync|InstallUpdateAsync)\(")]
    private static partial Regex OwnWork();

    [GeneratedRegex("<Button[ >][^>]*>")]
    private static partial Regex Button();

    [GeneratedRegex("x:Name=\"(\\w+)\"")]
    private static partial Regex ButtonName();

    [GeneratedRegex(@"\[(DllImport|LibraryImport)\b")]
    private static partial Regex NativeCall();

    [GeneratedRegex("<ProjectReference Include=\"([^\"]+)\"")]
    private static partial Regex Reference();
}
