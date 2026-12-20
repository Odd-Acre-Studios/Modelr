using Modelr.Core.Modules;

namespace Modelr.Core.Tests;

public sealed class ValueRulesTests
{
    private static readonly ModuleDescription Module = new("test", "Test",
    [
        new("prompt", "Prompt", InputType.Text) { Required = true },
        new("name", "Name", InputType.Name),
        new("seconds", "Seconds", InputType.Integer) { Default = "3", Min = 1, Max = 360 },
        new("height", "Height", InputType.Number) { Min = 0 },
        new("kind", "Kind", InputType.Choice) { Choices = ["effect", "music"], Default = "effect" },
        new("picture", "Picture", InputType.File) { Accepts = ["png"] },
    ]);

    private static CheckedValues Check(params (string Id, string Value)[] values) =>
        ValueRules.Check(Module, values.ToDictionary(v => v.Id, v => v.Value));

    [Fact]
    public void DefaultsFillInAndEmptyOptionalInputsAreLeftOut()
    {
        CheckedValues found = Check(("prompt", "a fox"), ("name", ""));
        found.Problems.Should().BeEmpty();
        found.Values.Should().BeEquivalentTo(
            new Dictionary<string, string> { ["prompt"] = "a fox", ["seconds"] = "3", ["kind"] = "effect" });
    }

    [Fact]
    public void AMissingRequiredInputIsAProblem() => Check(("prompt", "  ")).Problems.Should().ContainKey("prompt");

    [Theory]
    [InlineData("name", "../up")]
    [InlineData("name", "fox.png")]
    [InlineData("name", "fox\n")]
    [InlineData("seconds", "0")]
    [InlineData("seconds", "361")]
    [InlineData("seconds", "2.5")]
    [InlineData("height", "-1")]
    [InlineData("height", "NaN")]
    [InlineData("height", "1,5")]
    [InlineData("kind", "Music")]
    [InlineData("picture", "/etc/passwd")]
    [InlineData("prompt", "a\0b")]
    [InlineData("nonsense", "x")]
    public void AValueThatDoesntFitIsAProblem(string id, string value) =>
        Check((id, value)).Problems.Should().ContainKey(id).WhoseValue.Should().NotBe("This is needed.");

    [Fact]
    public void ADescriptionThatCouldntWorkIsCaught()
    {
        var module = new ModuleDescription("Bad Id", "",
        [
            new("kind", "Kind", InputType.Choice),
            new("kind", "Kind", InputType.Integer) { Default = "x" },
            new("file", "File", InputType.File),
        ]);
        ModuleRules.Problems(module).Should().HaveCount(6);
        ModuleRules.Problems(Module).Should().BeEmpty();
    }

    [Fact]
    public void ModelsNeedUsableIdsNamesThatDifferAndANameEach()
    {
        ModuleRules.Problems(Module with { Models = [new("small", "Small"), new("large-2", "Large")] }).Should().BeEmpty();
        ModuleRules.Problems(Module with { Models = [new("big.1", "Big"), new("same", "One"), new("same", "Two"), new("nameless", " ")] })
            .Should().BeEquivalentTo(
                "the model id 'big.1' must be lowercase letters, digits and dashes", "two models are called 'same'", "the model 'nameless' has no name");
    }
}
