using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace CountdownWidget.BehaviorTests;

[Collection(AppCollection.Name)]
public sealed partial class CountdownBehaviorTests(AppFixture app)
{
    // Browser clock is frozen at this instant (Europe/Oslo is UTC+1 in January).
    private static readonly DateTime Now = new(2030, 1, 1, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime FrozenAt = Now.AddMinutes(1);
    private const string TargetLocal = "03/01/2030 12:31"; // 11:31 UTC: 2 days, 1 hour, 30 minutes after FrozenAt
    private const string PastLocal = "31/12/2029 12:00";

    [Fact]
    public async Task GivenFirstVisit_WhenPageLoads_ThenEmptyStateIsShown()
    {
        await using var context = await app.NewContextAsync();
        var page = await OpenAsync(context);

        await Assertions.Expect(page.GetByText("Pick a date and time to start counting down.")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Group, new() { Name = "Days" })).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task GivenFutureTarget_WhenClockAdvances_ThenTilesShowRemainingTimeAndTickDown()
    {
        await using var context = await app.NewContextAsync();
        var page = await OpenAsync(context);

        await EnterTargetAsync(page, TargetLocal);

        await ExpectTilesAsync(page, days: 2, hours: 1, minutes: 30, seconds: 0);
        await Assertions.Expect(page.GetByText("Thursday, 3 January 2030 12:31")).ToBeVisibleAsync();

        await page.Clock.RunForAsync(5000);

        await ExpectTilesAsync(page, days: 2, hours: 1, minutes: 29, seconds: 55);
    }

    [Fact]
    public async Task GivenSavedTarget_WhenPageReloads_ThenTargetSurvivesAsUtcIsoString()
    {
        await using var context = await app.NewContextAsync();
        var page = await OpenAsync(context);
        await EnterTargetAsync(page, TargetLocal);
        await ExpectTilesAsync(page, days: 2, hours: 1, minutes: 30, seconds: 0);

        var stored = await page.EvaluateAsync<string>("() => localStorage.getItem('countdown.target')");
        Assert.Matches(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|\+00:00)$", stored);
        Assert.Equal(new DateTime(2030, 1, 3, 11, 31, 0, DateTimeKind.Utc), DateTime.Parse(stored, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal));

        // A paused clock would stall the runtime boot, so let it run again before reloading.
        await page.Clock.ResumeAsync();
        await page.ReloadAsync();

        await Assertions.Expect(Field(page)).ToHaveValueAsync(TargetLocal);
        await Assertions.Expect(page.GetByRole(AriaRole.Group, new() { Name = "Days" })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task GivenFutureTarget_WhenTilesRender_ThenScopedStylesheetIsApplied()
    {
        await using var context = await app.NewContextAsync();
        var page = await OpenAsync(context);

        await EnterTargetAsync(page, TargetLocal);

        // Background is set only in Home.razor.css (scoped bundle): --tile-yellow, light.
        await Assertions.Expect(page.GetByRole(AriaRole.Group, new() { Name = "Days" }))
            .ToHaveCSSAsync("background-color", "rgb(252, 244, 52)");
    }

    [Fact]
    public async Task GivenColorSchemes_WhenTilesRender_ThenEachTileHasItsOwnFlagColourAndDarkModeKeepsThemDistinct()
    {
        string[] labels = ["Days", "Hours", "Minutes", "Seconds"];
        string[] tileTokens = ["--tile-yellow", "--tile-white", "--tile-purple", "--tile-black"];

        var surfaces = new List<string>();
        foreach (var scheme in new[] { ColorScheme.Light, ColorScheme.Dark })
        {
            await using var context = await app.NewContextAsync(scheme);
            var page = await OpenAsync(context);
            await EnterTargetAsync(page, TargetLocal);

            var tiles = new List<string>();
            foreach (var label in labels)
            {
                var tile = page.GetByRole(AriaRole.Group, new() { Name = label });
                await Assertions.Expect(tile).ToBeVisibleAsync();
                tiles.Add(await tile.EvaluateAsync<string>("e => getComputedStyle(e).backgroundColor"));
            }

            var surface = await page.EvaluateAsync<string>("() => getComputedStyle(document.body).backgroundColor");
            surfaces.Add(surface);

            // Expected colours come from the design tokens, resolved to rgb() by the browser.
            var flagTiles = await ThemeProbe.ResolveAsync(page, tileTokens);
            Assert.Equal(flagTiles, tiles);
            Assert.Equal(4, tiles.Distinct().Count());

            // The black tile must stand out from the page: by its outline in dark mode.
            var blackOutline = await page.GetByRole(AriaRole.Group, new() { Name = "Seconds" })
                .EvaluateAsync<string>("e => getComputedStyle(e).borderTopColor");
            if (scheme == ColorScheme.Dark)
            {
                Assert.NotEqual(surface, blackOutline);
                Assert.NotEqual(tiles[3], blackOutline);

                // The flag band's black stripe sits on the top of the purple page gradient: a thin edge keeps it readable.
                var colours = await ThemeProbe.ResolveAsync(page, "--page-gradient-start", "--flag-black", "--flag-band-edge");
                var bandEdge = await page.Locator(".flag-band").EvaluateAsync<string>("e => getComputedStyle(e).borderBottomColor");
                Assert.Equal(colours[2], bandEdge);
                Assert.NotEqual(colours[0], bandEdge);
                Assert.NotEqual(colours[1], bandEdge);
            }
        }

        Assert.Equal(2, surfaces.Distinct().Count());
    }

    [Fact]
    public async Task GivenPastTarget_WhenEntered_ThenTimeIsUpIsShown()
    {
        await using var context = await app.NewContextAsync();
        var page = await OpenAsync(context);

        await EnterTargetAsync(page, PastLocal);

        await Assertions.Expect(page.GetByText("Time's up")).ToBeVisibleAsync();
        await ExpectTilesAsync(page, days: 0, hours: 0, minutes: 0, seconds: 0);
    }

    [Theory]
    [InlineData(ColorScheme.Light, "rgb(255, 251, 255)")] // --md-sys-color-surface, light
    [InlineData(ColorScheme.Dark, "rgb(30, 27, 33)")]     // --md-sys-color-surface, dark
    public async Task GivenColorScheme_WhenPageLoads_ThenBodyUsesMatchingSurfaceColor(ColorScheme scheme, string expected)
    {
        await using var context = await app.NewContextAsync(scheme);
        var page = await OpenAsync(context);

        var background = await page.EvaluateAsync<string>("() => getComputedStyle(document.body).backgroundColor");

        Assert.Equal(expected, background);
    }

    [Theory]
    [InlineData("nb-NO", "nb", "Nedtelling")]
    [InlineData("no", "nb", "Nedtelling")]
    [InlineData("sv-SE", "sv", "Nedräkning")]
    [InlineData("pl-PL", "pl", "Odliczanie")]
    [InlineData("en-GB", "en", "Countdown")]
    [InlineData("de-DE", "en", "Countdown")]
    public async Task GivenBrowserLanguage_WhenPageLoads_ThenUiLanguageFollowsSupportedMapping(string locale, string lang, string heading)
    {
        await using var context = await app.NewContextAsync(locale: locale);
        var page = await context.NewPageAsync();
        await page.GotoAsync(app.BaseUrl);

        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync(heading);
        await Assertions.Expect(page.Locator("html")).ToHaveAttributeAsync("lang", lang);
        if (locale == "pl-PL")
        {
            await Assertions.Expect(page.Locator("#target-input")).ToHaveAttributeAsync("placeholder", new Regex(@"^\d{2}\.\d{2}\.\d{4} 09:00$")); // ICU pl-PL "g" format in the real WASM runtime
        }
        if (locale == "de-DE")
        {
            await Assertions.Expect(page.Locator("#target-input")).ToHaveAttributeAsync("placeholder", new Regex(@"^\d{2}/\d{2}/\d{4} 09:00$")); // en-GB fallback format (clock is not frozen here)
        }
    }

    /// <summary>Installs a fake browser clock, loads the app, then freezes time so assertions are deterministic.</summary>
    private async Task<IPage> OpenAsync(IBrowserContext context, string? initScript = null)
    {
        var page = await context.NewPageAsync();
        if (initScript is not null)
        {
            await page.AddInitScriptAsync(initScript);
        }
        await page.Clock.InstallAsync(new() { TimeDate = Now });
        await page.GotoAsync(app.BaseUrl);
        await Assertions.Expect(Field(page)).ToBeVisibleAsync();
        await page.Clock.PauseAtAsync(FrozenAt);
        return page;
    }

    /// <summary>The typed date-time field: the only textbox on the page, whatever the UI language.</summary>
    private static ILocator Field(IPage page) => page.GetByRole(AriaRole.Textbox);

    private static async Task EnterTargetAsync(IPage page, string text, string commitKey = "Tab")
    {
        var field = Field(page);
        await field.FillAsync(text);
        await field.PressAsync(commitKey); // commits the change event
    }

    private static async Task ExpectTilesAsync(IPage page, int days, int hours, int minutes, int seconds)
    {
        await ExpectTileAsync(page, "Days", days);
        await ExpectTileAsync(page, "Hours", hours);
        await ExpectTileAsync(page, "Minutes", minutes);
        await ExpectTileAsync(page, "Seconds", seconds);
    }

    private static Task ExpectTileAsync(IPage page, string label, int value) =>
        Assertions.Expect(page.GetByRole(AriaRole.Group, new() { Name = label }))
            .ToHaveTextAsync(new Regex($@"^\s*{value}\s*{label}\s*$"));
}
