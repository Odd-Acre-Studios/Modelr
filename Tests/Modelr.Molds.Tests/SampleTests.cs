using System.Text.Json;
using MoldKit;

namespace Modelr.Molds.Tests;

/// <summary>Molds that take some seconds to make, made once for all the tests that look at them.</summary>
internal static class Molds
{
    private static readonly Lazy<MadeMold> Made = new(() => MoldOrder.Ball(160, 120, new MoldSettings()).Make());

    public static MadeMold Ball => Made.Value;
}

public sealed class SampleTests
{
    /// <summary>The numbers each sample gave when its mold was designed. A change to the mechanism changes them on purpose, or not at all.</summary>
    [Theory]
    [InlineData("NewShape", "NewShape.stl")]
    [InlineData("vase", "vase.csv")]
    [InlineData("ball-160x120", null)]
    public void ASampleStillMakesTheSameMoldAndPassesEveryCheck(string sample, string? file)
    {
        ShapeFile? shape = file is null ? null : ShapeFile.Open(Sample(file));
        MadeMold made = shape is null ? Molds.Ball : MoldOrder.From(shape, shape.Guess, new MoldSettings()).Make(cancellationToken: TestContext.Current.CancellationToken);
        made.Checks.Where(c => !c.Passed).Should().BeEmpty();

        using JsonDocument expected = JsonDocument.Parse(File.ReadAllText(Sample(sample + ".expected.json")));
        JsonElement now = JsonSerializer.SerializeToElement(new { made.Mold.Dimensions, made.Mold.Release }, JsonSerializerOptions.Web);
        foreach (string part in (string[])["dimensions", "release"])
        {
            foreach (JsonProperty number in expected.RootElement.GetProperty(part).EnumerateObject())
            {
                double was = number.Value.GetDouble();
                now.GetProperty(part).GetProperty(number.Name).GetDouble()
                    .Should().BeApproximately(was, number.Name.Contains("Volume", StringComparison.Ordinal) ? was * 0.005 : 0.1, number.Name);
            }
        }
    }

    private static string Sample(string name) => Path.Combine(AppContext.BaseDirectory, "samples", name);
}
