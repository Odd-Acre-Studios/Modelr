using Avalonia.Controls;
using Modelr.App.ViewModels;
using Modelr.App.ViewModels.Molds;
using Modelr.Core.Settings;
using Modelr.Molds;
using MoldKit;

namespace Modelr.App.Tests;

/// <summary>The Molds page. Really makes a mold, without a Mac.</summary>
public sealed class MoldsTests : IDisposable
{
    private readonly string _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "Modelr.Tests", Guid.NewGuid().ToString("N"))).FullName;

    [Fact]
    public Task AMoldIsMadeSavedAndAddedToThePrints() => TestApp.Run(async () =>
    {
        await using UiHarness ui = UiHarness.Start();
        MoldsViewModel molds = Open(ui);
        ui.Type("BallWidthBox", "140");
        ui.Type("BallHeightBox", "100");
        ui.Type("ShrinkageBox", "12");
        await ui.UntilAsync(() => ui.Text("ShapeText").StartsWith("The mold will be 159.1 mm wide", StringComparison.Ordinal), "its size is shown");
        ui.Text("ShapeText").Should().EndWith("the inside of the pot will be 140 mm wide and 100 mm tall.");
        ui.Picture("molds");

        ui.Click("BuildMoldButton");
        await ui.UntilAsync(() => molds.HasMade || !molds.IsBuilding, "it is made", 90);
        ui.Text("MoldMessage").Should().BeEmpty();
        ui.Text("MoldChecks").Should().Be("It passed all 21 checks.");
        ui.Text("MoldSteps").Should().Contain("Pull the core straight up");
        molds.Core.Should().HaveCount(4);
        ui.Picture("molds-made");

        molds.AskForFolder = () => Task.FromResult<string?>(_root);
        ui.Click("SaveMoldButton");
        await ui.UntilAsync(() => molds.Saved is not null, "it is saved");
        File.Exists(Path.Combine(_root, "Ball 140x100 mold", "all-parts.3mf")).Should().BeTrue();
        ui.Click("ShowMoldButton");
        ui.Shell.Opened.Should().Equal("show " + molds.Saved);

        ui.Click("AddMoldToPrintsButton");
        var window = (MainWindowViewModel)ui.Window.DataContext!;
        await ui.UntilAsync(() => window.SelectedTab == MainWindowViewModel.PrintsTab && !molds.IsAdding, "it is on the Prints page");
        window.Prints.Shown.Select(p => p.Name).Should().Contain(
            ["Ball 140x100 mold, fit test, rail", "Ball 140x100 mold, fit test, slot", "Ball 140x100 mold, all parts"]);
        window.Prints.Selected!.Name.Should().Be("Ball 140x100 mold, fit test, rail");
        foreach (string id in window.Prints.Shown.Select(p => p.Item.Id).ToList())
            ui.Host.Prints.Remove(id).Should().BeNull();

        // What goes with the clay is filled in next time; a changed shape is another mold.
        ui.Store.Saved.Molds.Should().Be(new MoldPreferences { ShrinkagePercent = 12 });
        ui.Click("MoldsTab");
        ui.Type("BallWidthBox", "150");
        molds.HasMade.Should().BeFalse();
    });

    [Fact]
    public Task AFilesUnitIsGuessedAndCanBeChanged() => TestApp.Run(async () =>
    {
        await using UiHarness ui = UiHarness.Start();
        MoldsViewModel molds = Open(ui);
        string path = Path.Combine(_root, "pot.stl");
        using (Solid pot = Solid.Cylinder(0, 0, 0, 0.1, 0.06, segments: 128))
            MeshFiles.WriteStl(path, pot.ToMesh());
        ui.Click("FileChoice");
        ui.Text("ShapeText").Should().Be("Choose a file first.");
        molds.AskForFile = () => Task.FromResult<string?>(path);
        ui.Click("ChooseShapeButton");
        await ui.UntilAsync(() => ui.Text("ShapeText").StartsWith("The mold will be 120 mm wide and 100 mm tall", StringComparison.Ordinal), "its size is shown");
        ui.Text("ShapeFileName").Should().Be("pot");
        molds.Unit.Name.Should().Be("Meters");
        ui.Picture("molds-file");
        ui.Named<ComboBox>("ShapeUnitBox").SelectedItem = LengthUnit.All.Single(u => u.Name == "Inches");
        await ui.UntilAsync(() => ui.Text("ShapeText").Contains("3 mm wide", StringComparison.Ordinal), "the size follows the unit");
    });

    [Fact]
    public Task WhatCantBeMadeIsSaidAndMakingCanBeCanceled() => TestApp.Run(async () =>
    {
        await using UiHarness ui = UiHarness.Start();
        MoldsViewModel molds = Open(ui);
        ui.Type("BallWidthBox", "wide");
        ui.Click("BuildMoldButton");
        ui.Text("MoldMessage").Should().Be("The ball's width isn't a number: wide");
        ui.Type("BallWidthBox", "60");
        ui.Type("BallHeightBox", "40");
        ui.Click("BuildMoldButton");
        await ui.UntilAsync(() => molds.IsIdle, "it is refused");
        ui.Text("MoldMessage").Should().Contain("too small for the mechanism");

        ui.Type("BallWidthBox", "160");
        ui.Type("BallHeightBox", "120");
        ui.Click("BuildMoldButton");
        ui.Click("CancelMoldButton");
        await ui.UntilAsync(() => molds.IsIdle, "it has stopped", 60);
        ui.Text("MoldMessage").Should().Be("Canceled.");
        molds.HasMade.Should().BeFalse();
    });

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static MoldsViewModel Open(UiHarness ui)
    {
        ui.Click("MoldsTab");
        return ((MainWindowViewModel)ui.Window.DataContext!).Molds;
    }
}
