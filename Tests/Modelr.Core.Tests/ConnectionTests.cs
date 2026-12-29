using Modelr.Core.Connection;
using Modelr.Core.Diagnostics;

namespace Modelr.Core.Tests;

public sealed class ConnectionTests
{
    private static readonly ConnectionSettings Good = new()
    {
        Address = "192.0.2.10",
        User = "someone",
        Alias = "my-mac",
        SshProgram = @"C:\ssh\ssh.exe",
        SshConfig = @"C:\ssh\config",
        KeyFile = @"C:\ssh\my key",
    };

    [Fact]
    public void GoodDetailsHaveNoProblemsAndEmptyOnesSayWhatIsNeeded()
    {
        ConnectionRules.Problems(Good).Should().BeEmpty();
        ConnectionRules.Problems(Good with { Address = "my-mac.local", KeyFile = "" }).Should().BeEmpty();
        ConnectionRules.Problems(new ConnectionSettings()).Keys.Should().BeEquivalentTo("Address", "User", "Alias", "SshProgram", "SshConfig");
    }

    /// <summary>Any of these could otherwise become an option to ssh or a line in its config.</summary>
    [Theory]
    [InlineData("-oProxyCommand=calc", "someone", "mac")]
    [InlineData("192.0.2.10\n  ProxyCommand calc", "someone", "mac")]
    [InlineData("192.0.2.10", "-l root", "mac")]
    [InlineData("192.0.2.10", "someone", "-F")]
    [InlineData("192.0.2.10", "someone", "*")]
    [InlineData("192.0.2.10", "someone", "mac & calc")]
    [InlineData("192.0.2.10", "someone", "mac\n")]
    public void DetailsThatCouldMeanSomethingElseAreRefused(string address, string user, string alias) =>
        ConnectionRules.Problems(Good with { Address = address, User = user, Alias = alias }).Should().HaveCount(1);

    [Fact]
    public void AKeyPathCantEndItsQuotes() =>
        ConnectionRules.Problems(Good with { KeyFile = "C:\\a\"\nProxyCommand calc" }).Should().ContainKey("KeyFile");

    [Fact]
    public void TheAliasGoesAtTheEndAndTheRestStaysExactlyAsItWas()
    {
        const string Existing = "# mine\r\nHost other\r\n\tHostName 192.0.2.1\r\n  LocalForward 1 localhost:1";
        SshConfigChange change = SshConfigEditor.Plan(Existing, Good);

        change.Text.Should().StartWith(Existing + "\r\n\r\n" + SshConfigEditor.Start + "\r\nHost my-mac\r\n    HostName 192.0.2.10\r\n")
            .And.Contain("    IdentityFile \"C:/ssh/my key\"\r\n").And.EndWith(SshConfigEditor.End + "\r\n");
        SshConfigEditor.Plan(change.Text, Good).AlreadyThere.Should().BeTrue();
    }

    [Fact]
    public void ChangingTheDetailsReplacesOnlyOurSection()
    {
        string first = SshConfigEditor.Plan("Host before\n", Good).Text + "Host after\n  User x\n";
        string second = SshConfigEditor.Plan(first, Good with { Alias = "renamed", Address = "192.0.2.20" }).Text;
        second.Should().StartWith("Host before\n").And.EndWith("\nHost after\n  User x\n").And.Contain("Host renamed").And.NotContain("my-mac");
        second.Split(SshConfigEditor.Start).Should().HaveCount(2);
    }

    [Theory]
    [InlineData("Host my-mac\n")]
    [InlineData("  host other \"MY-MAC\"\n")]
    [InlineData("Host=my-mac\n")]
    public void ANameThatIsTakenIsLeftAlone(string existing) =>
        SshConfigEditor.Plan(existing, Good).Problem.Should().Contain("already in this file");

    [Fact]
    public void ADamagedSectionIsNotGuessedAt() =>
        SshConfigEditor.Plan(SshConfigEditor.Start + "\nHost my-mac\n", Good).Problem.Should().Contain("lost its last line");

    [Theory]
    [InlineData("someone@192.0.2.10: Permission denied (publickey).", "Create key")]
    [InlineData("WARNING: UNPROTECTED PRIVATE KEY FILE!\nsomeone@192.0.2.10: Permission denied (publickey).", "other accounts on this PC")]
    [InlineData("Host key verification failed.", "hasn't met this Mac")]
    [InlineData("@ WARNING: REMOTE HOST IDENTIFICATION HAS CHANGED! @\nHost key verification failed.", "not the one this PC knows")]
    [InlineData("ssh: connect to host 192.0.2.10 port 22: Connection timed out", "didn't answer")]
    [InlineData("Connection timed out during banner exchange\r\nConnection to 192.0.2.10 port 22 timed out", "too busy")]
    [InlineData("C:/ssh/config: line 3: Bad configuration option: usekeychain", "line 3")]
    [InlineData("something new", "SSH said: something new")]
    [InlineData("", "without saying why")]
    public void WhatSshSaysBecomesWhatToDo(string errors, string meaning) => SshText.Explain(errors).Should().Contain(meaning);

    [Fact]
    public void AnEarlierEntryThatWinsIsNoticed()
    {
        const string Effective = "user someone\nhostname 192.0.2.10\nport 22\n";
        SshText.Differs(Effective, Good).Should().BeNull();
        SshText.Differs(Effective.Replace("someone", "other"), Good).Should().Contain("user name");
        SshText.Differs(Effective + "localforward 1 x:1\n", Good).Should().Contain("forwards ports");
    }

    [Fact]
    public void TheMacsDetailsAreHiddenFromTheLog()
    {
        var redactor = new LogRedactor();
        redactor.Hide(["my-mac.invalid", "someone", "mac", ""]);
        redactor.Redact("ssh someone@my-mac.invalid as mac, not machine").Should().NotContain("someone").And.NotContain("my-mac").And.EndWith("not machine");
    }
}
