using Modelr.Core.Diagnostics;

namespace Modelr.Core.Tests;

public sealed class LogRedactorTests
{
    [Theory]
    [InlineData("Saved /Users/jsmith/data/output/fox.png", "Saved ~/data/output/fox.png")]
    [InlineData("in /home/jsmith/x", "in ~/x")]
    [InlineData(@"C:\Users\J.Smith\x", @"%USERPROFILE%\x")]
    [InlineData("at 192.168.1.20:22", "at <lan-address>:22")]
    [InlineData("from someone@example.invalid", "from <email>")]
    [InlineData("Authorization: Bearer abc.def", "Authorization: Bearer <redacted>")]
    [InlineData("using hf_0123456789abcdef here", "using <redacted> here")]
    [InlineData("token=abc123 next", "token=<redacted> next")]
    public void PersonalDetailsAndSecretsAreMasked(string line, string expected) =>
        new LogRedactor().Redact(line).Should().Be(expected);

    [Theory]
    [InlineData("listening on 127.0.0.1:5280")]
    [InlineData("step 3 of 8, 45% done")]
    [InlineData("https://example.invalid/home/page")]
    public void OrdinaryLinesAreLeftAlone(string line) => new LogRedactor().Redact(line).Should().Be(line);
}
