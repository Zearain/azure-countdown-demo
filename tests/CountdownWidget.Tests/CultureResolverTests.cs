using System.Globalization;
using CountdownWidget.Services;

namespace CountdownWidget.Tests;

public class CultureResolverTests
{
    [Theory]
    [InlineData("en-US", "en-GB")]
    [InlineData("en-GB", "en-GB")]
    [InlineData("nb-NO", "nb-NO")]
    [InlineData("nb", "nb-NO")]
    [InlineData("no", "nb-NO")]
    [InlineData("nn-NO", "en-GB")]
    [InlineData("sv-SE", "sv-SE")]
    [InlineData("sv-FI", "sv-SE")]
    [InlineData("pl", "pl-PL")]
    [InlineData("pl-PL", "pl-PL")]
    [InlineData("de-DE", "en-GB")]
    public void Resolve_MapsByLanguage(string input, string expected)
    {
        Assert.Equal(expected, CultureResolver.Resolve(CultureInfo.GetCultureInfo(input)).Name);
    }

    [Fact]
    public void Resolve_Invariant_FallsBackToEnGb()
    {
        Assert.Equal("en-GB", CultureResolver.Resolve(CultureInfo.InvariantCulture).Name);
    }
}
