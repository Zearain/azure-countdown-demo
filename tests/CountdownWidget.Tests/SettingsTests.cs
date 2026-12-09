using System.Globalization;
using Bunit;
using CountdownWidget.Components;
using CountdownWidget.Pages;
using CountdownWidget.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace CountdownWidget.Tests;

// Changing the language mutates the process-wide culture, so these tests share the non-parallel collection.
[Collection("Culture")]
public class SettingsTests : BunitContext
{
    private readonly CultureInfo _originalCulture = CultureInfo.CurrentCulture;
    private readonly CultureInfo _originalUiCulture = CultureInfo.CurrentUICulture;
    private readonly CultureInfo? _originalDefaultCulture = CultureInfo.DefaultThreadCurrentCulture;
    private readonly CultureInfo? _originalDefaultUiCulture = CultureInfo.DefaultThreadCurrentUICulture;

    public SettingsTests()
    {
        var english = CultureInfo.GetCultureInfo("en-GB");
        CultureInfo.CurrentCulture = english;
        CultureInfo.CurrentUICulture = english;
        CultureInfo.DefaultThreadCurrentCulture = english;
        CultureInfo.DefaultThreadCurrentUICulture = english;

        Services.AddSingleton(_ => new Preferences(JSInterop.JSRuntime));
        JSInterop.Mode = JSRuntimeMode.Loose;
        JSInterop.Setup<string?>("localStorage.getItem", _ => true).SetResult(null);
    }

    protected override void Dispose(bool disposing)
    {
        CultureInfo.CurrentCulture = _originalCulture;
        CultureInfo.CurrentUICulture = _originalUiCulture;
        CultureInfo.DefaultThreadCurrentCulture = _originalDefaultCulture;
        CultureInfo.DefaultThreadCurrentUICulture = _originalDefaultUiCulture;
        base.Dispose(disposing);
    }

    private Preferences Prefs => Services.GetRequiredService<Preferences>();

    private IRenderedComponent<Settings> RenderInitialized()
    {
        Prefs.InitializeAsync().GetAwaiter().GetResult();
        return Render<Settings>();
    }

    private static string[] Labels(IRenderedComponent<Settings> cut, string groupId) =>
        [.. cut.FindAll($"#{groupId} label").Select(l => l.TextContent.Trim())];

    [Fact]
    public void GivenEnglish_WhenRendered_ThenAllLanguageAndThemeOptionsAreShown()
    {
        var cut = RenderInitialized();

        Assert.Equal("Language", cut.Find("#language-group legend").TextContent);
        Assert.Equal("Theme", cut.Find("#theme-group legend").TextContent);
        Assert.Equal(["Auto", "English", "Norsk", "Svenska", "Polski"], Labels(cut, "language-group"));
        Assert.Equal(["System", "Light", "Dark"], Labels(cut, "theme-group"));
    }

    [Fact]
    public void GivenRendered_WhenInspectingLanguageNames_ThenEachNamedLanguageHasItsLangAndAutoHasNone()
    {
        var cut = RenderInitialized();

        string?[] langs = [.. cut.FindAll("#language-group .segment-label").Select(l => l.GetAttribute("lang"))];

        Assert.Equal([null, "en", "nb", "sv", "pl"], langs);
    }

    [Fact]
    public async Task GivenNorwegian_WhenRendered_ThenLegendsAndThemeLabelsAreLocalizedButLanguageNamesAreNot()
    {
        await Prefs.InitializeAsync();
        await Prefs.SetLanguageAsync("nb-NO");

        var cut = Render<Settings>();

        Assert.Equal("Språk", cut.Find("#language-group legend").TextContent);
        Assert.Equal("Tema", cut.Find("#theme-group legend").TextContent);
        Assert.Equal(["Auto", "English", "Norsk", "Svenska", "Polski"], Labels(cut, "language-group"));
        Assert.Equal(["System", "Lyst", "Mørkt"], Labels(cut, "theme-group"));
    }

    [Fact]
    public async Task GivenPolish_WhenRendered_ThenLegendsAndThemeLabelsAreLocalized()
    {
        await Prefs.InitializeAsync();
        await Prefs.SetLanguageAsync("pl-PL");

        var cut = Render<Settings>();

        Assert.Equal("Język", cut.Find("#language-group legend").TextContent);
        Assert.Equal("Motyw", cut.Find("#theme-group legend").TextContent);
        Assert.Equal(["System", "Jasny", "Ciemny"], Labels(cut, "theme-group"));
    }

    [Fact]
    public void GivenDefaults_WhenRendered_ThenAutoAndSystemAreChecked()
    {
        var cut = RenderInitialized();

        var language = cut.FindAll("#language-group input").Where(i => i.HasAttribute("checked")).ToList();
        var theme = cut.FindAll("#theme-group input").Where(i => i.HasAttribute("checked")).ToList();
        Assert.Equal("auto", Assert.Single(language).GetAttribute("value"));
        Assert.Equal("System", Assert.Single(theme).GetAttribute("value"));
    }

    [Fact]
    public async Task GivenSavedChoices_WhenRendered_ThenThoseRadiosAreChecked()
    {
        await Prefs.InitializeAsync();
        await Prefs.SetLanguageAsync("sv-SE");
        await Prefs.SetThemeAsync(ThemeChoice.Dark);

        var cut = Render<Settings>();

        Assert.Equal("sv-SE", Assert.Single(cut.FindAll("#language-group input"), i => i.HasAttribute("checked")).GetAttribute("value"));
        Assert.Equal("Dark", Assert.Single(cut.FindAll("#theme-group input"), i => i.HasAttribute("checked")).GetAttribute("value"));
    }

    [Fact]
    public void GivenSettings_WhenSelectingALanguage_ThenPreferencesChangeAndItIsChecked()
    {
        var cut = RenderInitialized();

        cut.Find("#language-group input[value=pl-PL]").Change("pl-PL");

        cut.WaitForAssertion(() => Assert.True(cut.Find("#language-group input[value=pl-PL]").HasAttribute("checked")));
        Assert.Equal("pl-PL", Prefs.LanguageChoice);
        Assert.False(cut.Find("#language-group input[value=auto]").HasAttribute("checked"));
    }

    [Fact]
    public void GivenSettings_WhenSelectingAutoAfterALanguage_ThenLanguageChoiceIsNullAgain()
    {
        var cut = RenderInitialized();
        cut.Find("#language-group input[value=nb-NO]").Change("nb-NO");
        cut.WaitForAssertion(() => Assert.Equal("nb-NO", Prefs.LanguageChoice));

        cut.Find("#language-group input[value=auto]").Change("auto");

        cut.WaitForAssertion(() => Assert.Null(Prefs.LanguageChoice));
        cut.WaitForAssertion(() => Assert.True(cut.Find("#language-group input[value=auto]").HasAttribute("checked")));
    }

    [Fact]
    public void GivenSettings_WhenSelectingATheme_ThenPreferencesChangeAndItIsChecked()
    {
        var cut = RenderInitialized();

        cut.Find("#theme-group input[value=Dark]").Change("Dark");

        cut.WaitForAssertion(() => Assert.True(cut.Find("#theme-group input[value=Dark]").HasAttribute("checked")));
        Assert.Equal(ThemeChoice.Dark, Prefs.ThemeChoice);
        Assert.False(cut.Find("#theme-group input[value=System]").HasAttribute("checked"));
    }

    [Fact]
    public void GivenRendered_WhenInspectingRadios_ThenEachGroupSharesOneNameAndGroupsDiffer()
    {
        var cut = RenderInitialized();

        var languageNames = cut.FindAll("#language-group input[type=radio]").Select(i => i.GetAttribute("name")).Distinct().ToList();
        var themeNames = cut.FindAll("#theme-group input[type=radio]").Select(i => i.GetAttribute("name")).Distinct().ToList();

        Assert.Equal(5, cut.FindAll("#language-group input[type=radio]").Count);
        Assert.Equal(3, cut.FindAll("#theme-group input[type=radio]").Count);
        Assert.Single(languageNames);
        Assert.Single(themeNames);
        Assert.NotEqual(languageNames[0], themeNames[0]);
    }

    [Fact]
    public void GivenEnglish_WhenSwitchingToNorwegian_ThenLabelsReRenderInNorwegian()
    {
        var cut = RenderInitialized();

        cut.Find("#language-group input[value=nb-NO]").Change("nb-NO");

        cut.WaitForAssertion(() => Assert.Equal("Språk", cut.Find("#language-group legend").TextContent));
        Assert.Equal(["System", "Lyst", "Mørkt"], Labels(cut, "theme-group"));
    }

    [Fact]
    public async Task GivenDisposedComponent_WhenPreferencesChange_ThenNoRenderHappens()
    {
        var cut = RenderInitialized();
        var renders = cut.RenderCount;

        await DisposeComponentsAsync();
        await Prefs.SetThemeAsync(ThemeChoice.Light);

        Assert.Equal(renders, cut.RenderCount);
    }

    [Fact]
    public async Task GivenHome_WhenRenderedWithoutTarget_ThenSettingsAreShownAfterTheStatusRegion()
    {
        Services.AddSingleton<TimeProvider>(new FakeTimeProvider(new DateTimeOffset(2030, 1, 1, 12, 0, 0, TimeSpan.Zero)));
        Services.AddSingleton<CountdownCalculator>();
        Services.AddSingleton<TargetStore>();
        Services.AddSingleton<TargetInput>();
        await Prefs.InitializeAsync();

        var cut = Render<Home>();

        var markup = cut.Markup;
        Assert.True(markup.IndexOf("role=\"status\"", StringComparison.Ordinal) < markup.IndexOf("id=\"language-group\"", StringComparison.Ordinal));
        Assert.NotNull(cut.Find("#theme-group"));
    }

    [Fact]
    public async Task GivenHome_WhenRenderedWithTarget_ThenSettingsAreShownAfterTheTargetLine()
    {
        Services.AddSingleton<TimeProvider>(new FakeTimeProvider(new DateTimeOffset(2030, 1, 1, 12, 0, 0, TimeSpan.Zero)));
        Services.AddSingleton<CountdownCalculator>();
        Services.AddSingleton<TargetStore>();
        Services.AddSingleton<TargetInput>();
        JSInterop.Setup<string?>("localStorage.getItem", "countdown.target").SetResult("2030-01-03T11:31:00Z");
        await Prefs.InitializeAsync();

        var cut = Render<Home>();

        var markup = cut.Markup;
        var targetLine = markup.IndexOf("class=\"target-local\"", StringComparison.Ordinal);
        Assert.True(targetLine >= 0, "target line is rendered");
        Assert.True(targetLine < markup.IndexOf("id=\"language-group\"", StringComparison.Ordinal));
    }
}
