using System.Globalization;
using CountdownWidget.Services;

namespace CountdownWidget.Tests;

public class TextsTests
{
    [Theory]
    [InlineData("en-GB")]
    [InlineData("nb-NO")]
    [InlineData("sv-SE")]
    [InlineData("pl-PL")]
    public void EveryString_IsNonEmpty(string culture)
    {
        var texts = Texts.For(CultureInfo.GetCultureInfo(culture));
        var strings = typeof(Texts).GetProperties()
            .Where(p => p.PropertyType == typeof(string) && p.DeclaringType == typeof(Texts))
            .ToList();

        Assert.NotEmpty(strings);
        foreach (var p in strings)
        {
            Assert.False(string.IsNullOrWhiteSpace((string?)p.GetValue(texts)), $"{culture}.{p.Name}");
        }
    }

    [Theory]
    [InlineData("en-GB")]
    [InlineData("nb-NO")]
    [InlineData("sv-SE")]
    [InlineData("pl-PL")]
    public void InvalidFormat_HasExamplePlaceholder(string culture)
    {
        Assert.Contains("{0}", Texts.For(CultureInfo.GetCultureInfo(culture)).InvalidFormat);
    }

    [Fact]
    public void For_Unsupported_ReturnsEnglish()
    {
        Assert.Same(Texts.English, Texts.For(CultureInfo.GetCultureInfo("de-DE")));
        Assert.Same(Texts.English, Texts.For(CultureInfo.InvariantCulture));
    }

    [Fact]
    public void For_MapsNorwegianAndSwedish()
    {
        Assert.Same(Texts.Norwegian, Texts.For(CultureInfo.GetCultureInfo("nb-NO")));
        Assert.Same(Texts.Swedish, Texts.For(CultureInfo.GetCultureInfo("sv-SE")));
    }

    [Fact]
    public void For_MapsPolish()
    {
        Assert.Same(Texts.Polish, Texts.For(CultureInfo.GetCultureInfo("pl-PL")));
        Assert.Equal("Odliczanie", Texts.Polish.Heading);
    }

    [Theory]
    [InlineData("en-GB", "Language", "Theme", "Auto", "System", "Light", "Dark")]
    [InlineData("nb-NO", "Språk", "Tema", "Auto", "System", "Lyst", "Mørkt")]
    [InlineData("sv-SE", "Språk", "Tema", "Auto", "System", "Ljust", "Mörkt")]
    [InlineData("pl-PL", "Język", "Motyw", "Auto", "System", "Jasny", "Ciemny")]
    public void SettingsLabels_AreTranslated(string culture, string language, string theme, string auto, string system, string light, string dark)
    {
        var t = Texts.For(CultureInfo.GetCultureInfo(culture));

        Assert.Equal([language, theme, auto, system, light, dark],
            [t.LanguageLabel, t.ThemeLabel, t.LanguageAuto, t.ThemeSystem, t.ThemeLight, t.ThemeDark]);
    }
}
