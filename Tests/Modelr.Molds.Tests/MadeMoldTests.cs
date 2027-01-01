using Modelr.Client.Prints;
using Modelr.Core.Settings;
using MoldKit;

namespace Modelr.Molds.Tests;

/// <summary>What is done with a mold once it is made.</summary>
public sealed class MadeMoldTests : IDisposable
{
    private readonly string _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "Modelr.Tests", Guid.NewGuid().ToString("N"))).FullName;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>Proof that the checks can fail: the same good mold with one part put in the wrong place.</summary>
    [Theory]
    [InlineData("lid", 15)]
    [InlineData("nut", 120)]
    public void TheChecksCatchAPartTurnedWrong(string id, double degrees)
    {
        MoldResult good = Molds.Ball.Mold;
        MoldPart[] parts = [.. good.Parts.Select(p => p.Id != id ? p
            : p with { Placements = [.. p.Placements.Select(at => at with { TurnDegrees = at.TurnDegrees + degrees })] })];
        MoldChecker.Check(good with { Parts = parts }, Token).Where(c => !c.Passed).Should().NotBeEmpty();
    }

    [Fact]
    public void PartsTooBigForThePrinterAreNamed()
    {
        Molds.Ball.TooBig(new PrinterBed()).Should().BeNull();
        Molds.Ball.TooBig(new PrinterBed(100, 300, 300)).Should().StartWith("Too big for your printer's 100 x 300 x 300 mm: Lid (");
        Molds.Ball.TooBig(new PrinterBed(300, 300, 130)).Should().Contain("Core (").And.NotContain("Side (");
    }

    [Fact]
    public void SavingAgainMakesAnotherFolder()
    {
        string first = Molds.Ball.Save(_root);
        string second = Molds.Ball.Save(_root);
        (Path.GetFileName(first), Path.GetFileName(second)).Should().Be(("Ball 160x120 mold", "Ball 160x120 mold 2"));
        Directory.EnumerateFiles(first).Select(Path.GetFileName).Should().BeEquivalentTo("core.stl", "key.stl", "side.stl", "lid.stl", "nut.stl",
            "fit-test-rail.stl", "fit-test-slot.stl", "all-parts.3mf", "report.json");
        Action failed = () => (Molds.Ball with { Checks = [new CheckResult("No parts overlap", false, "")] }).Save(_root);
        failed.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public async Task AddedToThePrintsTheFitTestComesFirst()
    {
        var prints = new PrintList(Path.Combine(_root, "prints"), TimeProvider.System);
        (_, string? problem) = await Molds.Ball.AddToAsync(prints, Token);
        problem.Should().BeNull();
        IReadOnlyList<PrintItem> items = prints.Read().Items;
        items.Select(i => i.Name).Should().Equal("Ball 160x120 mold, fit test, rail", "Ball 160x120 mold, fit test, slot", "Ball 160x120 mold, all parts");
        items.Should().OnlyContain(i => File.Exists(prints.PathOf(i)));
        items[2].Notes.Should().Contain("Pull the core straight up");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
