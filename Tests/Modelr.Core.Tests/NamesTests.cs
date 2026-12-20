using Modelr.Core.Modules;

namespace Modelr.Core.Tests;

public sealed class NamesTests
{
    private static readonly InputDescription Name = new("name", "File name", InputType.Name);

    [Theory]
    [InlineData("beaver-pelt.png", null, "beaver-pelt")]
    [InlineData("beaver-pelt.glb", "-game", "beaver-pelt-game")]
    [InlineData("beaver-pelt-game.glb", "-game", "beaver-pelt-game")]
    [InlineData("Beaver Pelt (final).FBX", "-game", "beaver-pelt-final-game")]
    [InlineData("C:\\models\\Peau de castor.png", null, "peau-de-castor")]
    [InlineData("...png", null, "result")]
    public void ANameFromAFileIsItsOwnWithTheSuffix(string file, string? suffix, string expected)
    {
        Names.FromFile(file, suffix).Should().Be(expected);
        ValueRules.Problem(Name, expected).Should().BeNull("it is always a name the module takes");
    }

    [Theory]
    [InlineData("A mossy stone lantern, three-quarter view, plain white background", "mossy-stone-lantern-three-quarter")]
    [InlineData("TrackType: SFX, a wooden door creaking open", "wooden-door-creaking-open")]
    [InlineData("the end", "end")]
    [InlineData("a", "a")]
    public void ANameFromAPromptIsItsFirstWordsThatSaySomething(string prompt, string expected)
    {
        Names.FromPrompt(prompt).Should().Be(expected);
        ValueRules.Problem(Name, expected).Should().BeNull();
    }

    [Fact]
    public void APromptWithNoWordsGivesNoName()
    {
        Names.FromPrompt("!!! ???").Should().BeNull();
        Names.FromFile(new string('x', 200) + ".png", "-game").Should().HaveLength(80).And.EndWith("-game");
    }
}
