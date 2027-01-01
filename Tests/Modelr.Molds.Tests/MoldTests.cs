using MoldKit;

namespace Modelr.Molds.Tests;

/// <summary>What can be made into a mold, and what is said when it can't.</summary>
public sealed class MoldTests : IDisposable
{
    private readonly string _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "Modelr.Tests", Guid.NewGuid().ToString("N"))).FullName;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(160, 150, null, "narrowest part")]
    [InlineData(60, 40, null, "too small")]
    [InlineData(160, 120, 22.0, "core")]
    [InlineData(160, 120, 60.0, "core")]
    public void AShapeThatCantWorkIsRefusedWithTheReason(double width, double height, double? core, string says)
    {
        Action make = () => MoldOrder.Ball(width, height, new MoldSettings { CoreHalfWidth = core }).Make(cancellationToken: Token);
        make.Should().Throw<MoldDesignException>().WithMessage($"*{says}*");
    }

    [Fact]
    public void AModelThatIsntRoundIsRefused()
    {
        string path = Path.Combine(_root, "cube.stl");
        using (Solid cube = Solid.Box(-40, -40, 0, 40, 40, 80))
            MeshFiles.WriteStl(path, cube.ToMesh());
        ShapeFile file = ShapeFile.Open(path);
        Action read = () => file.Outline(file.Guess);
        read.Should().Throw<MoldDesignException>().WithMessage("*isn't round*");
    }

    [Theory]
    [InlineData("broken.stl", "nothing like one", "*isn't an STL*")]
    [InlineData("broken.csv", "height,radius\n0,40\n10;45", "*10;45*")]
    [InlineData("notes.txt", "", "*Choose an STL*")]
    public void AFileThatCantBeReadIsRefused(string name, string text, string says)
    {
        string path = Path.Combine(_root, name);
        File.WriteAllText(path, text);
        Action open = () => ShapeFile.Open(path);
        open.Should().Throw<MoldDesignException>().WithMessage(says);
    }

    [Fact]
    public void ItStopsWhenCanceled()
    {
        using var cancel = new CancellationTokenSource();
        List<string> steps = [];
        Action make = () => MoldOrder.Ball(160, 120, new MoldSettings()).Make(new Listener(step =>
        {
            steps.Add(step);
            if (steps.Count == 2)
                cancel.Cancel();
        }), cancel.Token);
        make.Should().Throw<OperationCanceledException>();
        steps.Should().HaveCount(2);
    }

    [Fact]
    public void ClayThatShrinksNeedsABiggerMold()
    {
        Profile outline = Profile.CutSphere(160, 120);
        MoldOrder.Sizes(outline, 12).Should().Be(
            "The mold will be 181.8 mm wide and 136.4 mm tall. Once fired, the inside of the pot will be 160 mm wide and 120 mm tall.");
        MoldOrder.Ball(160, 120, new MoldSettings { ClayShrinkagePercent = 12 }).Make(cancellationToken: Token)
            .Mold.Dimensions.Width.Should().BeApproximately(181.8, 0.1);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private sealed class Listener(Action<string> said) : IProgress<string>
    {
        public void Report(string value) => said(value);
    }
}
