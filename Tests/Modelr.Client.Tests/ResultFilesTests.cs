namespace Modelr.Client.Tests;

public sealed class ResultFilesTests : IDisposable
{
    private readonly string _folder = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "Modelr.Tests", Guid.NewGuid().ToString("N"))).FullName;

    /// <summary>
    /// The record of results from before they could be removed is read as it was: what was saved stays saved, and is not
    /// downloaded again. A saved result whose file is then deleted is removed, for good.
    /// </summary>
    [Fact]
    public void ResultsSavedBeforeStaySavedAndADeletedOneIsRemovedForGood()
    {
        string picture = Path.Combine(_folder, "fox.png"), index = Path.Combine(_folder, "results.json");
        File.WriteAllText(picture, "x");
        File.WriteAllText(index, System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, string> { ["id1"] = picture }));

        var results = new ResultFiles(index);
        results.PathOf("id1").Should().Be(picture);
        results.Saved().Select(f => f.Name).Should().Equal("fox.png");
        results.IsRemoved("id1").Should().BeFalse();

        File.Delete(picture);
        results.IsRemoved("id1").Should().BeTrue();
        new ResultFiles(index).IsRemoved("id1").Should().BeTrue("remembered");
        new ResultFiles(index).Saved().Should().BeEmpty();
    }

    [Fact]
    public void WhereAJobsResultsGoIsRememberedForTheNewestJobs()
    {
        string index = Path.Combine(_folder, "results.json");
        new ResultFiles(index).SendTo(@"D:\reports", ["job-0001"]);
        new ResultFiles(index).SendTo("", ["job-0002"]);
        new ResultFiles(index).FolderOf("job-0001").Should().Be(@"D:\reports");
        new ResultFiles(index).FolderOf("job-0002").Should().Be("", "the usual folder was asked for");
        new ResultFiles(index).FolderOf("job-0003").Should().BeNull("it wasn't queued here");

        new ResultFiles(index).SendTo("", Enumerable.Range(3, 1000).Select(n => $"job-{n:0000}"));
        new ResultFiles(index).FolderOf("job-0001").Should().BeNull("it is the oldest of too many");
    }

    /// <summary>The tests' own cleaning up, which failed on GitHub over a file Windows still held for a moment.</summary>
    [Fact]
    public async Task ATestFolderHeldForAMomentIsStillDeleted()
    {
        string folder = Directory.CreateDirectory(Path.Combine(_folder, "held")).FullName;
        var held = new FileStream(Path.Combine(folder, "check.cpp"), FileMode.Create, FileAccess.Write, FileShare.None);
        Task deleting = TestFolder.DeleteAsync(folder);
        if (OperatingSystem.IsWindows())
            deleting.IsCompleted.Should().BeFalse("Windows won't delete an open file");
        await held.DisposeAsync();
        await deleting;
        Directory.Exists(folder).Should().BeFalse();
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}
