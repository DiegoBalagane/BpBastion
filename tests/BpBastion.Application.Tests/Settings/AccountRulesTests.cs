using BpBastion.Application.Identity;

namespace BpBastion.Application.Tests.Settings;

public class AccountRulesTests
{
    [Theory]
    [InlineData("ala@example.com", "ala@example.com")]
    [InlineData("  ala@example.com  ", "ala@example.com")]
    [InlineData("a.b+tag@sub.example.org", "a.b+tag@sub.example.org")]
    public void NormalizeEmail_ValidAddresses_AreTrimmed(string input, string expected)
    {
        AccountRules.NormalizeEmail(input).ShouldBe(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("no-at-sign")]
    [InlineData("a@localhost")] // a dot after the @ is required
    [InlineData("Ala <ala@example.com>")] // display-name form would parse, but is not the bare address
    [InlineData("two@example.com, other@example.com")]
    public void NormalizeEmail_InvalidAddresses_ReturnNull(string? input)
    {
        AccountRules.NormalizeEmail(input).ShouldBeNull();
    }

    [Fact]
    public void NormalizeEmail_LengthLimit_IsInclusive()
    {
        var at254 = new string('a', 254 - "@example.com".Length) + "@example.com";

        AccountRules.NormalizeEmail(at254).ShouldBe(at254);
        AccountRules.NormalizeEmail("a" + at254).ShouldBeNull();
    }

    [Theory]
    [InlineData("Ala", "Ala")]
    [InlineData("  Ala Kowalska ", "Ala Kowalska")]
    public void NormalizeDisplayName_Valid_IsTrimmed(string input, string expected)
    {
        AccountRules.NormalizeDisplayName(input).ShouldBe(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("\t")]
    [InlineData("tab\tinside")]
    public void NormalizeDisplayName_Invalid_ReturnsNull(string? input)
    {
        AccountRules.NormalizeDisplayName(input).ShouldBeNull();
    }

    [Fact]
    public void NormalizeDisplayName_LengthLimit_IsInclusive()
    {
        AccountRules.NormalizeDisplayName(new string('x', 80)).ShouldNotBeNull();
        AccountRules.NormalizeDisplayName(new string('x', 81)).ShouldBeNull();
    }
}
