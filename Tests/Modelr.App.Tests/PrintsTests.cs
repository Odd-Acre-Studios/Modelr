using Avalonia.Controls;
using Avalonia.VisualTree;
using Modelr.App.ViewModels;
using Modelr.App.ViewModels.Prints;
using Modelr.Client.Prints;

namespace Modelr.App.Tests;

/// <summary>The Prints page, which needs no Mac.</summary>
public sealed class PrintsTests : IDisposable
{
    private readonly string _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "Modelr.Tests", Guid.NewGuid().ToString("N"))).FullName;

    [Fact]
    public Task APrintGoesFromAddedToPrintedWithItsNotes() => TestApp.Run(async () =>
    {
        await using UiHarness ui = UiHarness.Start();
        PrintsViewModel prints = await WithAsync(ui, "mug.stl", "bowl.stl");
        ui.Text("NoPrints").Should().BeEmpty();
        prints.Shown.Select(p => p.Name).Should().Equal("mug", "bowl");

        ui.Type("PrintNameBox", "Belly mug");
        ui.Type("PrintLinkBox", "example.com/mug");
        ui.Type("PrintSettingsBox", "0.2 mm, 4 walls");
        ui.TypeLines("PrintNotesBox", "Lifted at a corner.", "Use a brim.");
        ui.Picture("prints");
        ui.Click("OpenLinkButton");
        ui.Click("OpenInStudioButton");
        ui.Click("ShowPrintButton");
        string file = ui.Host.Prints.PathOf(prints.Selected!.Item);
        ui.Shell.Opened.Should().Equal("open https://example.com/mug", "studio " + file, "show " + file);

        ui.Click("PrintStartedButton");
        prints.Shelf.State.Should().Be(PrintState.Printing);
        ui.Click("PrintFailedButton");
        ui.Text("PrintHistory").Should().EndWith("failed");
        ui.Click("PrintAgainButton");
        prints.Shown.Select(p => p.Name).Should().Equal("bowl", "Belly mug");
        ui.Click("PrintFirstButton");
        prints.Shown.Select(p => p.Name).Should().Equal("Belly mug", "bowl");
        ui.Click("PrintWorkedButton");
        prints.Shelves.Select(s => s.Text).Should().Equal("To print (1)", "Printing", "Printed (1)");
        ui.Picture("prints-done");

        PrintItem mug = ui.Host.Prints.Read().Items.Single(i => i.State == PrintState.Done);
        (mug.Name, mug.Link, mug.Settings).Should().Be(("Belly mug", "example.com/mug", "0.2 mm, 4 walls"));
        mug.Notes.ReplaceLineEndings("\n").Should().Be("Lifted at a corner.\nUse a brim.");
        mug.Runs.Select(r => r.Worked).Should().Equal(false, true);
    });

    [Fact]
    public Task WhatIsTypedIsSavedWithoutAButtonAndStaysWithItsPrint() => TestApp.Run(async () =>
    {
        await using UiHarness ui = UiHarness.Start();
        PrintsViewModel prints = await WithAsync(ui, "mug.stl", "bowl.stl");
        ui.Type("PrintNotesBox", "for the mug");
        ui.Click(ui.Named<ListBox>("PrintRows").GetVisualDescendants().OfType<ListBoxItem>().Last());
        prints.Selected!.Name.Should().Be("bowl");
        ui.Named<TextBox>("PrintNotesBox").Text.Should().BeNullOrEmpty();
        await ui.UntilAsync(() => ui.Host.Prints.Read().Items.Single(i => i.Name == "mug").Notes == "for the mug", "it is saved");
        ui.Host.Prints.Read().Items.Single(i => i.Name == "bowl").Notes.Should().BeEmpty();

        ui.Type("PrintSearchBox", "THE mug");
        prints.Shown.Select(p => p.Name).Should().Equal("mug");
        ui.Type("PrintSearchBox", "teapot");
        ui.Text("NoPrints").Should().Be("Nothing has those words.");
    });

    [Fact]
    public Task RemovingAsksFirst() => TestApp.Run(async () =>
    {
        await using UiHarness ui = UiHarness.Start();
        PrintsViewModel prints = await WithAsync(ui, "mug.stl");
        ui.Click("RemovePrintButton");
        ui.Click("KeepPrintButton");
        prints.Shown.Should().ContainSingle();
        ui.Click("RemovePrintButton");
        ui.Click("ConfirmRemovePrintButton");
        prints.Shown.Should().BeEmpty();
        ui.Host.Prints.Read().Items.Should().BeEmpty();
        File.Exists(Path.Combine(_root, "mug.stl")).Should().BeTrue("the file it was added from is not Modelr's");
    });

    [Fact]
    public Task WhatCantBeOpenedIsSaid() => TestApp.Run(async () =>
    {
        await using UiHarness ui = UiHarness.Start();
        PrintsViewModel prints = await WithAsync(ui, "mug.stl");
        ui.Shell.HasBambuStudio = false;
        ui.Click("OpenInStudioButton");
        ui.Text("PrintsMessage").Should().Contain("Bambu Studio couldn't be started");
        ui.Type("PrintLinkBox", @"C:\Windows\notepad.exe");
        ui.Click("OpenLinkButton");
        ui.Text("PrintsMessage").Should().Be("That isn't a web address.");
        File.Delete(ui.Host.Prints.PathOf(prints.Selected!.Item));
        ui.Click("OpenInStudioButton");
        ui.Text("PrintsMessage").Should().StartWith("Its file is gone");
        ui.Shell.Opened.Should().BeEmpty();
    });

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private async Task<PrintsViewModel> WithAsync(UiHarness ui, params string[] names)
    {
        PrintsViewModel prints = ((MainWindowViewModel)ui.Window.DataContext!).Prints;
        ui.Click("PrintsTab");
        foreach (string name in names)
            File.WriteAllText(Path.Combine(_root, name), "solid");
        prints.AskForFiles = () => Task.FromResult<IReadOnlyList<string>>([.. names.Select(n => Path.Combine(_root, n))]);
        ui.Click("AddPrintsButton");
        await ui.UntilAsync(() => prints.Shown.Count == names.Length && !prints.IsAdding, "they are added");
        return prints;
    }
}
