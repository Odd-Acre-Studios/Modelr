using System.IO.Compression;
using Modelr.Client.Prints;

namespace Modelr.Client.Tests;

public sealed class PrintListTests : IDisposable
{
    private readonly string _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "Modelr.Tests", Guid.NewGuid().ToString("N"))).FullName;

    private string Kept => Path.Combine(_root, "prints");

    private PrintList List() => new(Kept, TimeProvider.System);

    [Fact]
    public async Task APrintIsKeptWithItsOwnCopyAndEverythingThatHappenedToIt()
    {
        PrintList list = List();
        (IReadOnlyList<PrintItem> added, string? problem) = await list.AddAsync([Model("mug.stl")], TestContext.Current.CancellationToken);
        problem.Should().BeNull();
        PrintItem mug = added.Should().ContainSingle().Subject;
        File.Delete(Path.Combine(_root, "mug.stl"));
        File.Exists(list.PathOf(mug)).Should().BeTrue("the download can be tidied away");

        list.Edit(mug.Id, i => i with { Link = "https://example.com/mug", Notes = "needs a brim" }).Should().BeNull();
        list.Start(mug.Id).Should().BeNull();
        list.Finish(mug.Id, worked: false).Should().BeNull();
        list.Again(mug.Id).Should().BeNull();
        list.Finish(mug.Id, worked: true).Should().BeNull();

        PrintItem now = List().Read().Items.Should().ContainSingle().Subject;
        now.State.Should().Be(PrintState.Done);
        now.Notes.Should().Be("needs a brim");
        now.Runs.Select(r => r.Worked).Should().Equal(false, true);
        now.Runs[0].StartedUtc.Should().NotBeNull();
        now.Runs[1].StartedUtc.Should().BeNull("nobody said when");
    }

    [Fact]
    public async Task WhatCantBeAddedIsSaidAndTheRestStillIs()
    {
        PrintList list = List();
        (IReadOnlyList<PrintItem> added, string? problem) =
            await list.AddAsync([Model("notes.txt"), Path.Combine(_root, "gone.stl"), Model("cup.STL")], TestContext.Current.CancellationToken);
        added.Select(i => i.Name).Should().Equal("cup");
        problem.Should().Contain("notes.txt isn't a").And.Contain("gone.stl couldn't be added");
        Directory.GetDirectories(Path.Combine(Kept, "files")).Should().ContainSingle("nothing is left of the one that failed");
    }

    [Fact]
    public async Task TwoOfOneNameEachKeepTheirFileAndCanBePutInOrder()
    {
        PrintList list = List();
        string path = Model("cup.stl", "one");
        PrintItem one = (await list.AddAsync([path], TestContext.Current.CancellationToken)).Added[0];
        File.WriteAllText(path, "two");
        PrintItem two = (await list.AddAsync([path], TestContext.Current.CancellationToken)).Added[0];
        (File.ReadAllText(list.PathOf(one)), File.ReadAllText(list.PathOf(two))).Should().Be(("one", "two"));

        list.First(two.Id).Should().BeNull();
        list.Read().Items.Select(i => i.Id).Should().Equal(two.Id, one.Id);

        list.Remove(two.Id).Should().BeNull();
        list.Read().Items.Select(i => i.Id).Should().Equal(one.Id);
        File.Exists(list.PathOf(two)).Should().BeFalse();
        File.Exists(path).Should().BeTrue("only Modelr's copy goes");
    }

    /// <summary>It was all typed by hand: a damaged list is never replaced by an empty one.</summary>
    [Fact]
    public async Task ADamagedListIsLeftAsItIs()
    {
        string index = Path.Combine(Kept, "prints.json");
        Directory.CreateDirectory(Kept);
        File.WriteAllText(index, "[{ half");
        PrintList list = List();
        list.Read().Problem.Should().Contain("damaged");
        (await list.AddAsync([Model("cup.stl")], TestContext.Current.CancellationToken)).Problem.Should().Contain("damaged");
        File.ReadAllText(index).Should().Be("[{ half");
    }

    [Fact]
    public void A3mfSaysWhatItIsAndHasAPicture()
    {
        string path = Path.Combine(_root, "mug.3mf");
        using (ZipArchive zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            using (var model = new StreamWriter(zip.CreateEntry("3D/3dmodel.model").Open()))
                model.Write("<model><metadata name=\"Designer\">Someone</metadata><metadata name=\"Title\">Mug &amp; lid</metadata>" + new string(' ', 200_000));
            using Stream picture = zip.CreateEntry("Metadata/plate_1.png").Open();
            picture.Write([1, 2, 3]);
        }
        ModelFile.Design(path).Should().Be("Mug & lid by Someone");
        ModelFile.Picture(path).Should().Equal(1, 2, 3);

        ModelFile.Design(Model("broken.3mf")).Should().BeEmpty();
        ModelFile.Picture(Model("cup.stl")).Should().BeNull();
    }

    [Theory]
    [InlineData("https://example.com/models/1", "https://example.com/models/1")]
    [InlineData(" example.com/models/1 ", "https://example.com/models/1")]
    [InlineData("file:///C:/Windows/notepad.exe", null)]
    [InlineData(@"C:\Windows\notepad.exe", null)]
    [InlineData("notepad", null)]
    [InlineData("", null)]
    public void OnlyAWebAddressIsOpened(string typed, string? address) => PrintLink.Address(typed).Should().Be(address);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Model(string name, string text = "solid")
    {
        string path = Path.Combine(_root, name);
        File.WriteAllText(path, text);
        return path;
    }
}
