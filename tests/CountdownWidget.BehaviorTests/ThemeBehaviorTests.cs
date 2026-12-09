using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace CountdownWidget.BehaviorTests;

[Collection(AppCollection.Name)]
public sealed class ThemeBehaviorTests(AppFixture app)
{
    // The colour tokens exactly as resolved before the light-dark() conversion (commit 4003e07).
    private static readonly Dictionary<string, string> LightTokens = new()
    {
        ["--md-sys-color-primary"] = "rgb(122, 63, 176)",
        ["--md-sys-color-on-primary"] = "rgb(255, 255, 255)",
        ["--md-sys-color-primary-container"] = "rgb(236, 220, 255)",
        ["--md-sys-color-on-primary-container"] = "rgb(46, 10, 82)",
        ["--md-sys-color-tertiary-container"] = "rgb(252, 244, 52)",
        ["--md-sys-color-on-tertiary-container"] = "rgb(44, 44, 44)",
        ["--md-sys-color-surface"] = "rgb(255, 251, 255)",
        ["--md-sys-color-on-surface"] = "rgb(29, 27, 32)",
        ["--md-sys-color-surface-container"] = "rgb(243, 237, 247)",
        ["--md-sys-color-on-surface-variant"] = "rgb(73, 69, 79)",
        ["--md-sys-color-outline"] = "rgb(121, 116, 126)",
        ["--md-sys-color-error"] = "rgb(186, 26, 26)",
        ["--md-sys-color-on-error"] = "rgb(255, 255, 255)",
        ["--flag-yellow"] = "rgb(252, 244, 52)",
        ["--flag-white"] = "rgb(255, 255, 255)",
        ["--flag-purple"] = "rgb(156, 89, 209)",
        ["--flag-black"] = "rgb(44, 44, 44)",
        ["--flag-band-edge"] = "rgb(44, 44, 44)",
        ["--tile-yellow"] = "rgb(252, 244, 52)",
        ["--on-tile-yellow"] = "rgb(44, 44, 44)",
        ["--tile-white"] = "rgb(255, 255, 255)",
        ["--on-tile-white"] = "rgb(29, 27, 32)",
        ["--tile-white-outline"] = "rgb(121, 116, 126)",
        ["--tile-purple"] = "rgb(133, 69, 189)",
        ["--on-tile-purple"] = "rgb(255, 255, 255)",
        ["--tile-black"] = "rgb(44, 44, 44)",
        ["--on-tile-black"] = "rgb(255, 255, 255)",
        ["--tile-black-outline"] = "rgb(44, 44, 44)",
        ["--page-gradient-start"] = "rgb(227, 208, 245)",
    };

    private static readonly Dictionary<string, string> DarkTokens = new()
    {
        ["--md-sys-color-primary"] = "rgb(215, 184, 243)",
        ["--md-sys-color-on-primary"] = "rgb(59, 29, 90)",
        ["--md-sys-color-primary-container"] = "rgb(85, 48, 124)",
        ["--md-sys-color-on-primary-container"] = "rgb(239, 220, 255)",
        ["--md-sys-color-tertiary-container"] = "rgb(74, 71, 0)",
        ["--md-sys-color-on-tertiary-container"] = "rgb(252, 244, 52)",
        ["--md-sys-color-surface"] = "rgb(30, 27, 33)",
        ["--md-sys-color-on-surface"] = "rgb(230, 224, 233)",
        ["--md-sys-color-surface-container"] = "rgb(43, 40, 48)",
        ["--md-sys-color-on-surface-variant"] = "rgb(202, 196, 208)",
        ["--md-sys-color-outline"] = "rgb(148, 143, 153)",
        ["--md-sys-color-error"] = "rgb(255, 180, 171)",
        ["--md-sys-color-on-error"] = "rgb(105, 0, 5)",
        ["--flag-yellow"] = "rgb(252, 244, 52)",
        ["--flag-white"] = "rgb(255, 255, 255)",
        ["--flag-purple"] = "rgb(156, 89, 209)",
        ["--flag-black"] = "rgb(44, 44, 44)",
        ["--flag-band-edge"] = "rgb(148, 143, 153)",
        ["--tile-yellow"] = "rgb(252, 244, 52)",
        ["--on-tile-yellow"] = "rgb(44, 44, 44)",
        ["--tile-white"] = "rgb(255, 255, 255)",
        ["--on-tile-white"] = "rgb(29, 27, 32)",
        ["--tile-white-outline"] = "rgb(202, 196, 208)",
        ["--tile-purple"] = "rgb(133, 69, 189)",
        ["--on-tile-purple"] = "rgb(255, 255, 255)",
        ["--tile-black"] = "rgb(44, 44, 44)",
        ["--on-tile-black"] = "rgb(255, 255, 255)",
        ["--tile-black-outline"] = "rgb(148, 143, 153)",
        ["--page-gradient-start"] = "rgb(59, 35, 88)",
    };

    private const string FutureTargetScript = "localStorage.setItem('countdown.target', '2999-01-01T00:00:00Z');";

    private static Dictionary<string, string> Expected(ColorScheme scheme) => scheme == ColorScheme.Dark ? DarkTokens : LightTokens;

    [Theory]
    [InlineData(ColorScheme.Light)]
    [InlineData(ColorScheme.Dark)]
    public async Task GivenSystemTheme_WhenOsSchemeIs_ThenEveryColourTokenMatchesThePreChangeValue(ColorScheme scheme)
    {
        await using var context = await app.NewContextAsync(scheme);
        var page = await OpenAsync(context);

        var expected = Expected(scheme);
        var actual = await ThemeProbe.ResolveAsync(page, [.. expected.Keys]);

        Assert.Equal([.. expected.Values], actual);
        await Assertions.Expect(page.Locator("html")).Not.ToHaveAttributeAsync("data-theme", new Regex(".*"));
    }

    [Theory]
    [InlineData(ColorScheme.Light, "dark")]
    [InlineData(ColorScheme.Dark, "light")]
    public async Task GivenOppositeThemeIsForced_WhenPageRenders_ThenSurfaceAndTilesUseTheForcedSchemeValues(ColorScheme os, string forced)
    {
        await using var context = await app.NewContextAsync(os);
        var page = await OpenAsync(context, FutureTargetScript);
        var expected = Expected(forced == "dark" ? ColorScheme.Dark : ColorScheme.Light);
        var osValues = Expected(os);

        await page.EvaluateAsync("t => document.documentElement.setAttribute('data-theme', t)", forced);

        await Assertions.Expect(page.Locator("body")).ToHaveCSSAsync("background-color", expected["--md-sys-color-surface"]);
        Assert.NotEqual(osValues["--md-sys-color-surface"], expected["--md-sys-color-surface"]);

        // Tile fills are the same flag colours in both schemes; the white and black tiles differ by their outline.
        await Assertions.Expect(Tile(page, "Days")).ToHaveCSSAsync("background-color", expected["--tile-yellow"]);
        await Assertions.Expect(Tile(page, "Hours")).ToHaveCSSAsync("background-color", expected["--tile-white"]);
        await Assertions.Expect(Tile(page, "Minutes")).ToHaveCSSAsync("background-color", expected["--tile-purple"]);
        await Assertions.Expect(Tile(page, "Seconds")).ToHaveCSSAsync("background-color", expected["--tile-black"]);
        await Assertions.Expect(Tile(page, "Hours")).ToHaveCSSAsync("border-top-color", expected["--tile-white-outline"]);
        await Assertions.Expect(Tile(page, "Seconds")).ToHaveCSSAsync("border-top-color", expected["--tile-black-outline"]);
        Assert.NotEqual(osValues["--tile-black-outline"], expected["--tile-black-outline"]);
    }

    [Theory]
    [InlineData(ColorScheme.Light, "dark")]
    [InlineData(ColorScheme.Dark, "light")]
    public async Task GivenSavedTheme_WhenDocumentFinishesParsing_ThenThemeIsAlreadyAppliedBeforeTheAppBoots(ColorScheme os, string saved)
    {
        await using var context = await app.NewContextAsync(os);
        var page = await context.NewPageAsync();
        await page.AddInitScriptAsync($$"""
            localStorage.setItem('countdown.theme', '{{saved}}');
            document.addEventListener('DOMContentLoaded', () => {
                window.__atDomContentLoaded = {
                    theme: document.documentElement.dataset.theme ?? null,
                    background: getComputedStyle(document.body).backgroundColor,
                    appBooted: document.querySelector('input') !== null,
                };
            });
            """);

        await page.GotoAsync(app.BaseUrl);
        await Assertions.Expect(page.GetByRole(AriaRole.Textbox)).ToBeVisibleAsync();

        var snapshot = await page.EvaluateAsync<System.Text.Json.JsonElement>("() => window.__atDomContentLoaded");
        Assert.Equal(saved, snapshot.GetProperty("theme").GetString());
        Assert.False(snapshot.GetProperty("appBooted").GetBoolean());
        var surface = Expected(saved == "dark" ? ColorScheme.Dark : ColorScheme.Light)["--md-sys-color-surface"];
        Assert.Equal(surface, snapshot.GetProperty("background").GetString());
    }

    [Theory]
    [InlineData("purple")]
    [InlineData("DARK")]
    [InlineData("")]
    [InlineData("{}")]
    public async Task GivenGarbageSavedTheme_WhenPageLoads_ThenItIsIgnoredAndTheOsSchemeApplies(string garbage)
    {
        await using var context = await app.NewContextAsync(ColorScheme.Light);
        var page = await context.NewPageAsync();
        await page.AddInitScriptAsync($"localStorage.setItem('countdown.theme', {System.Text.Json.JsonSerializer.Serialize(garbage)});");

        await page.GotoAsync(app.BaseUrl);
        await Assertions.Expect(page.GetByRole(AriaRole.Textbox)).ToBeVisibleAsync();

        await Assertions.Expect(page.Locator("html")).Not.ToHaveAttributeAsync("data-theme", new Regex(".*"));
        await Assertions.Expect(page.Locator("body")).ToHaveCSSAsync("background-color", LightTokens["--md-sys-color-surface"]);
    }

    [Fact]
    public async Task GivenSettings_WhenClickingNorskAndDark_ThenHeadingSwitchesWithoutReloadAndThemeIsSet()
    {
        await using var context = await app.NewContextAsync();
        var page = await OpenAsync(context);
        await page.EvaluateAsync("() => { window.__noReload = true; }");

        await Assertions.Expect(page.GetByRole(AriaRole.Group, new() { Name = "Language" }).GetByRole(AriaRole.Radio)).ToHaveCountAsync(5);
        await Assertions.Expect(page.GetByRole(AriaRole.Group, new() { Name = "Theme" }).GetByRole(AriaRole.Radio)).ToHaveCountAsync(3);

        await page.GetByLabel("Norsk").CheckAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync("Nedtelling");

        await page.GetByLabel("Mørkt").CheckAsync();
        await Assertions.Expect(page.Locator("html")).ToHaveAttributeAsync("data-theme", "dark");
        Assert.True(await page.EvaluateAsync<bool>("() => window.__noReload === true"));
    }

    private static ILocator Tile(IPage page, string label) => page.GetByRole(AriaRole.Group, new() { Name = label });

    private async Task<IPage> OpenAsync(IBrowserContext context, string? initScript = null)
    {
        var page = await context.NewPageAsync();
        if (initScript is not null)
        {
            await page.AddInitScriptAsync(initScript);
        }
        await page.GotoAsync(app.BaseUrl);
        await Assertions.Expect(page.GetByRole(AriaRole.Textbox)).ToBeVisibleAsync();
        return page;
    }
}
