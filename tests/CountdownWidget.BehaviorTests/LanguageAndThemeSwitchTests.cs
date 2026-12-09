using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace CountdownWidget.BehaviorTests;

// Language and theme segmented controls: live switching, persistence, keyboard and narrow layout.
// Browser clock is frozen at 2030-01-01 10:01 UTC (Tuesday), 11:01 in Europe/Oslo.
[Collection(AppCollection.Name)]
public sealed class LanguageAndThemeSwitchTests(AppFixture app)
{
    private static readonly DateTime Now = new(2030, 1, 1, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime FrozenAt = Now.AddMinutes(1);
    private const string EnglishTarget = "24/12/2030 18:00"; // Tuesday 24 December 2030

    [Theory]
    [InlineData("Norsk", "nb", "Nedtelling", "Dato og klokkeslett", new[] { "Dager", "Timer", "Minutter", "Sekunder" },
        new[] { "I morgen 09:00", "Neste mandag", "Nyttår" }, "02.01.2030 09:00", "24.12.2030 18:00", @"tirsdag.*24.*desember.*2030.*18:00")]
    [InlineData("Svenska", "sv", "Nedräkning", "Datum och tid", new[] { "Dagar", "Timmar", "Minuter", "Sekunder" },
        new[] { "Imorgon 09:00", "Nästa måndag", "Nyår" }, "2030-01-02 09:00", "2030-12-24 18:00", @"tisdag.*24.*december.*2030.*18:00")]
    [InlineData("Polski", "pl", "Odliczanie", "Data i godzina", new[] { "Dni", "Godziny", "Minuty", "Sekundy" },
        new[] { "Jutro 09:00", "Następny poniedziałek", "Nowy Rok" }, "02.01.2030 09:00", "24.12.2030 18:00", @"wtorek.*24.*grudnia.*2030.*18:00")]
    public async Task GivenEnglishWithTarget_WhenSwitchingLanguage_ThenEverythingChangesLiveWithoutReloadAndTileNumbersStay(
        string option, string lang, string heading, string fieldLabel, string[] tiles, string[] chips, string placeholder, string fieldText, string targetLine)
    {
        await using var context = await app.NewContextAsync(locale: "en-GB");
        var page = await OpenAsync(context);
        await EnterTargetAsync(page, EnglishTarget);
        await Assertions.Expect(page.Locator(".tile")).ToHaveCountAsync(4);
        var numbers = await page.Locator(".tile-value").AllInnerTextsAsync();
        await page.EvaluateAsync("() => { window.__noReload = true; }");

        await LanguageRadio(page, option).CheckAsync();

        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync(heading);
        await Assertions.Expect(page.Locator("html")).ToHaveAttributeAsync("lang", lang);
        await Assertions.Expect(page).ToHaveTitleAsync(heading);
        foreach (var tile in tiles)
        {
            await Assertions.Expect(page.GetByRole(AriaRole.Group, new() { Name = tile })).ToBeVisibleAsync();
            await Assertions.Expect(page.Locator(".tile-label").GetByText(tile, new() { Exact = true })).ToBeVisibleAsync();
        }
        foreach (var chip in chips)
        {
            await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = chip })).ToBeVisibleAsync();
        }
        await Assertions.Expect(page.GetByRole(AriaRole.Textbox, new() { Name = fieldLabel })).ToHaveValueAsync(fieldText);
        await Assertions.Expect(Field(page)).ToHaveAttributeAsync("placeholder", placeholder);
        await Assertions.Expect(page.Locator(".target-local")).ToHaveTextAsync(new Regex(targetLine));
        await Assertions.Expect(page.Locator(".tile-value")).ToHaveTextAsync(numbers);
        await Assertions.Expect(LanguageRadio(page, option)).ToBeCheckedAsync();
        Assert.True(await page.EvaluateAsync<bool>("() => window.__noReload === true"), "page was reloaded");
    }

    [Fact]
    public async Task GivenSvenska_WhenTypingInItsFormat_ThenTilesUpdate()
    {
        await using var context = await app.NewContextAsync(locale: "en-GB");
        var page = await OpenAsync(context);
        await LanguageRadio(page, "Svenska").CheckAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync("Nedräkning");

        await EnterTargetAsync(page, "2030-12-25 09:00", "Enter");

        // 09:00 Oslo is 08:00 UTC; 358 days after the frozen instant is 10:01 UTC on 25 December.
        string[] labels = ["Dagar", "Timmar", "Minuter", "Sekunder"];
        int[] values = [357, 21, 59, 0];
        for (var i = 0; i < labels.Length; i++)
        {
            await Assertions.Expect(page.GetByRole(AriaRole.Group, new() { Name = labels[i] }))
                .ToHaveTextAsync(new Regex($@"^\s*{values[i]}\s*{labels[i]}\s*$"));
        }
        await Assertions.Expect(Field(page)).Not.ToHaveAttributeAsync("aria-invalid", "true");
        await Assertions.Expect(Field(page)).ToHaveValueAsync("2030-12-25 09:00");
    }

    [Theory]
    [InlineData("Norsk", "Neste mandag", "07.01.2030 09:00")]
    [InlineData("Svenska", "Imorgon 09:00", "2030-01-02 09:00")]
    [InlineData("Svenska", "Nästa måndag", "2030-01-07 09:00")]
    [InlineData("Svenska", "Nyår", "2031-01-01 00:00")]
    [InlineData("Polski", "Jutro 09:00", "02.01.2030 09:00")]
    [InlineData("Polski", "Nowy Rok", "01.01.2031 00:00")]
    public async Task GivenSwitchedLanguage_WhenChipIsClicked_ThenTargetIsSetAndShownInThatFormat(string option, string chip, string expectedField)
    {
        await using var context = await app.NewContextAsync(locale: "en-GB");
        var page = await OpenAsync(context);
        await LanguageRadio(page, option).CheckAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = chip })).ToBeVisibleAsync();

        await page.GetByRole(AriaRole.Button, new() { Name = chip }).ClickAsync();

        await Assertions.Expect(Field(page)).ToHaveValueAsync(expectedField);
        await Assertions.Expect(page.Locator(".tile")).ToHaveCountAsync(4);
    }

    [Fact]
    public async Task GivenInvalidText_WhenOnlyThemeChanges_ThenErrorStays()
    {
        await using var context = await app.NewContextAsync(locale: "en-GB");
        var page = await OpenAsync(context);
        await EnterTargetAsync(page, "nonsense", "Enter");
        await Assertions.Expect(Field(page)).ToHaveAttributeAsync("aria-invalid", "true");

        await ThemeRadio(page, "Dark").CheckAsync();

        await Assertions.Expect(page.Locator("html")).ToHaveAttributeAsync("data-theme", "dark");
        await Assertions.Expect(Field(page)).ToHaveAttributeAsync("aria-invalid", "true");
        await Assertions.Expect(page.GetByText("Enter a date and time like 02/01/2030 09:00.")).ToBeVisibleAsync();
        await Assertions.Expect(Field(page)).ToHaveValueAsync("nonsense");
    }

    [Fact]
    public async Task GivenInvalidTextWithoutTarget_WhenLanguageChanges_ThenErrorStaysInTheNewLanguage()
    {
        await using var context = await app.NewContextAsync(locale: "en-GB");
        var page = await OpenAsync(context);
        await EnterTargetAsync(page, "nonsense", "Enter");
        await Assertions.Expect(Field(page)).ToHaveAttributeAsync("aria-invalid", "true");

        await LanguageRadio(page, "Norsk").CheckAsync();

        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync("Nedtelling");
        await Assertions.Expect(Field(page)).ToHaveAttributeAsync("aria-invalid", "true");
        await Assertions.Expect(Field(page)).ToHaveValueAsync("nonsense");
        await Assertions.Expect(page.Locator("#target-help")).ToContainTextAsync("Skriv inn dato og klokkeslett");
    }

    [Fact]
    public async Task GivenSvenskaChosen_WhenPageReloads_ThenItIsStillSvenskaAndStored()
    {
        await using var context = await app.NewContextAsync(locale: "en-GB");
        var page = await OpenAsync(context);
        await LanguageRadio(page, "Svenska").CheckAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync("Nedräkning");
        Assert.Equal("sv-SE", await StoredAsync(page, "countdown.language"));

        await page.Clock.ResumeAsync(); // a paused clock would stall the runtime boot
        await page.ReloadAsync();

        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync("Nedräkning");
        await Assertions.Expect(page.Locator("html")).ToHaveAttributeAsync("lang", "sv");
        await Assertions.Expect(LanguageRadio(page, "Svenska")).ToBeCheckedAsync();
        Assert.Equal("sv-SE", await StoredAsync(page, "countdown.language"));
    }

    [Theory]
    [InlineData("de-DE", "Countdown", "en")]
    [InlineData("nb-NO", "Nedtelling", "nb")]
    public async Task GivenChosenLanguage_WhenAutoIsChosen_ThenKeyIsRemovedAndBrowserLocaleWinsAgain(string locale, string heading, string lang)
    {
        await using var context = await app.NewContextAsync(locale: locale);
        var page = await OpenAsync(context);
        await LanguageRadio(page, "Svenska").CheckAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync("Nedräkning");
        Assert.Equal("sv-SE", await StoredAsync(page, "countdown.language"));

        await LanguageRadio(page, "Auto").CheckAsync();

        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync(heading);
        await Assertions.Expect(page.Locator("html")).ToHaveAttributeAsync("lang", lang);
        Assert.Null(await StoredAsync(page, "countdown.language"));

        await page.Clock.ResumeAsync();
        await page.ReloadAsync();

        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync(heading);
        await Assertions.Expect(LanguageRadio(page, "Auto")).ToBeCheckedAsync();
    }

    [Theory]
    [InlineData("xx-XX")]
    [InlineData("nb-no")]
    [InlineData("")]
    [InlineData("{}")]
    public async Task GivenGarbageSavedLanguage_WhenPageLoads_ThenItIsIgnoredAndTheBrowserLocaleApplies(string garbage)
    {
        await using var context = await app.NewContextAsync(locale: "nb-NO");
        var page = await context.NewPageAsync();
        await page.AddInitScriptAsync($"localStorage.setItem('countdown.language', {JsonSerializer.Serialize(garbage)});");

        await page.GotoAsync(app.BaseUrl);

        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync("Nedtelling");
        await Assertions.Expect(LanguageRadio(page, "Auto")).ToBeCheckedAsync();
    }

    [Theory]
    [InlineData(ColorScheme.Light, "Dark", "dark")]
    [InlineData(ColorScheme.Dark, "Light", "light")]
    public async Task GivenOsScheme_WhenOppositeThemeIsChosenThenSystem_ThenForcedSchemeAppliesAndSystemFollowsTheOsAgain(ColorScheme os, string option, string attribute)
    {
        await using var context = await app.NewContextAsync(os);
        var page = await OpenAsync(context);
        var osSurface = (await ThemeProbe.ResolveAsync(page, "--md-sys-color-surface"))[0];
        await Assertions.Expect(page.Locator("body")).ToHaveCSSAsync("background-color", osSurface);

        await ThemeRadio(page, option).CheckAsync();

        await Assertions.Expect(page.Locator("html")).ToHaveAttributeAsync("data-theme", attribute);
        var forcedSurface = (await ThemeProbe.ResolveAsync(page, "--md-sys-color-surface"))[0];
        Assert.NotEqual(osSurface, forcedSurface);
        await Assertions.Expect(page.Locator("body")).ToHaveCSSAsync("background-color", forcedSurface);
        Assert.Equal(attribute, await StoredAsync(page, "countdown.theme"));

        await ThemeRadio(page, "System").CheckAsync();

        await Assertions.Expect(page.Locator("html")).Not.ToHaveAttributeAsync("data-theme", new Regex(".*"));
        await Assertions.Expect(page.Locator("body")).ToHaveCSSAsync("background-color", osSurface);
        Assert.Null(await StoredAsync(page, "countdown.theme"));
    }

    [Fact]
    public async Task GivenThemeAndLanguageChosen_WhenPageReloads_ThenChoicesPersistAndRadiosReflectThem()
    {
        await using var context = await app.NewContextAsync(ColorScheme.Light, "en-GB");
        var page = await OpenAsync(context);
        await ThemeRadio(page, "Dark").CheckAsync();
        await LanguageRadio(page, "Polski").CheckAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync("Odliczanie");

        await page.Clock.ResumeAsync();
        await page.ReloadAsync();

        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync("Odliczanie");
        await Assertions.Expect(page.Locator("html")).ToHaveAttributeAsync("data-theme", "dark");
        await Assertions.Expect(ThemeRadio(page, "Ciemny")).ToBeCheckedAsync();
        await Assertions.Expect(LanguageRadio(page, "Polski")).ToBeCheckedAsync();
        Assert.Equal("dark", await StoredAsync(page, "countdown.theme"));
    }

    [Fact]
    public async Task GivenPreseededLowercaseTheme_WhenAppHasBooted_ThenThemeStaysAppliedAndItsRadioIsChecked()
    {
        await using var context = await app.NewContextAsync(ColorScheme.Light);
        var page = await context.NewPageAsync();
        await page.AddInitScriptAsync("localStorage.setItem('countdown.theme', 'dark');");

        await page.GotoAsync(app.BaseUrl);

        await Assertions.Expect(ThemeRadio(page, "Dark")).ToBeCheckedAsync(); // radios render only after the app has read its preferences
        await Assertions.Expect(page.Locator("html")).ToHaveAttributeAsync("data-theme", "dark");
    }

    [Fact]
    public async Task GivenLanguageGroup_WhenPressingArrowKeys_ThenSelectionMovesWithinTheGroupAndAppliesLive()
    {
        await using var context = await app.NewContextAsync(locale: "en-GB");
        var page = await OpenAsync(context);
        var heading = page.GetByRole(AriaRole.Heading, new() { Level = 1 });
        await LanguageRadio(page, "Auto").FocusAsync();

        await page.Keyboard.PressAsync("ArrowRight");
        await Assertions.Expect(LanguageRadio(page, "English")).ToBeCheckedAsync();
        await Assertions.Expect(LanguageRadio(page, "English")).ToBeFocusedAsync();

        await page.Keyboard.PressAsync("ArrowRight");
        await Assertions.Expect(LanguageRadio(page, "Norsk")).ToBeCheckedAsync();
        await Assertions.Expect(heading).ToHaveTextAsync("Nedtelling");

        await page.Keyboard.PressAsync("ArrowLeft");
        await Assertions.Expect(LanguageRadio(page, "English")).ToBeCheckedAsync();
        await Assertions.Expect(heading).ToHaveTextAsync("Countdown");
        await Assertions.Expect(page.Locator("#language-group input:checked")).ToHaveCountAsync(1);
    }

    [Fact]
    public async Task GivenLanguageGroupFocused_WhenPressingTab_ThenFocusMovesToTheThemeGroupAndArrowsStayInIt()
    {
        await using var context = await app.NewContextAsync(locale: "en-GB");
        var page = await OpenAsync(context);
        await LanguageRadio(page, "Auto").FocusAsync();

        await page.Keyboard.PressAsync("Tab");

        await Assertions.Expect(ThemeRadio(page, "System")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("ArrowRight");
        await Assertions.Expect(ThemeRadio(page, "Light")).ToBeCheckedAsync();
        await Assertions.Expect(page.Locator("html")).ToHaveAttributeAsync("data-theme", "light");
        await Assertions.Expect(LanguageRadio(page, "Auto")).ToBeCheckedAsync();
    }

    [Fact]
    public async Task GivenKeyboardFocus_WhenSegmentIsFocused_ThenItShowsAVisibleFocusRing()
    {
        await using var context = await app.NewContextAsync(locale: "en-GB");
        var page = await OpenAsync(context);
        await LanguageRadio(page, "Auto").FocusAsync();
        await page.Keyboard.PressAsync("ArrowRight"); // keyboard modality makes :focus-visible match

        var focused = page.Locator("#language-group .segment").Filter(new() { Has = page.Locator("input:focus-visible") });
        await Assertions.Expect(focused).ToHaveCountAsync(1);
        await Assertions.Expect(focused).ToHaveCSSAsync("outline-style", "solid");
        await Assertions.Expect(focused).ToHaveCSSAsync("outline-width", "2px");

        var unfocused = page.Locator("#language-group .segment").Filter(new() { Has = page.Locator("input:not(:focus)") }).First;
        await Assertions.Expect(unfocused).ToHaveCSSAsync("outline-style", "none");
    }

    [Fact]
    public async Task GivenNarrowViewportWithTarget_WhenSettingsRender_ThenNothingOverflowsOptionsWrapAndSettingsSitBelowTheTargetLine()
    {
        await using var context = await app.NewContextAsync(locale: "en-GB");
        var page = await OpenAsync(context);
        await page.SetViewportSizeAsync(360, 800);
        await EnterTargetAsync(page, EnglishTarget);
        await Assertions.Expect(page.Locator(".target-local")).ToBeVisibleAsync();

        await AssertNoOverflowAsync(page);

        var tops = await page.Locator("#language-group .segment").EvaluateAllAsync<double[]>("els => els.map(e => Math.round(e.getBoundingClientRect().top))");
        Assert.Equal(5, tops.Length);
        Assert.True(tops.Distinct().Count() > 1, "five language options should wrap onto more than one row");

        var target = await page.Locator(".target-local").BoundingBoxAsync();
        var settings = await page.Locator(".settings").BoundingBoxAsync();
        Assert.NotNull(target);
        Assert.NotNull(settings);
        Assert.True(settings.Y >= target.Y + target.Height, $"settings ({settings.Y}) should start below the target line bottom ({target.Y + target.Height})");
    }

    [Fact]
    public async Task GivenNarrowViewport_WhenALanguageIsSelected_ThenNoSegmentWidensAndNothingOverflows()
    {
        await using var context = await app.NewContextAsync(locale: "en-GB");
        var page = await OpenAsync(context);
        await page.SetViewportSizeAsync(360, 800);
        await Assertions.Expect(page.Locator("#language-group .segment")).ToHaveCountAsync(5);
        await page.EvaluateAsync("() => document.fonts.ready"); // Roboto Flex loads with display=swap; measure after it settled
        var before = await SegmentWidthsAsync(page);

        await LanguageRadio(page, "Svenska").CheckAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync("Nedräkning");

        Assert.Equal(before, await SegmentWidthsAsync(page)); // language names are not translated, so widths must be identical
        await AssertNoOverflowAsync(page);
    }

    private static async Task<double[]> SegmentWidthsAsync(IPage page) =>
        await page.Locator("#language-group .segment").EvaluateAllAsync<double[]>("els => els.map(e => e.getBoundingClientRect().width)");

    private static async Task AssertNoOverflowAsync(IPage page)
    {
        Assert.True(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= document.documentElement.clientWidth"), "page scrolls horizontally");
        var overflowing = await page.EvaluateAsync<string[]>("""
            () => [...document.querySelectorAll('.segment')].filter(s => {
                const box = s.getBoundingClientRect();
                const container = s.closest('.segments').getBoundingClientRect();
                return s.scrollWidth > s.clientWidth || box.left < container.left - 0.5 || box.right > container.right + 0.5;
            }).map(s => s.textContent.trim())
            """);
        Assert.Empty(overflowing);
    }

    private static ILocator LanguageRadio(IPage page, string name) =>
        page.Locator("#language-group").GetByRole(AriaRole.Radio, new() { Name = name, Exact = true });

    private static ILocator ThemeRadio(IPage page, string name) =>
        page.Locator("#theme-group").GetByRole(AriaRole.Radio, new() { Name = name, Exact = true });

    private static ILocator Field(IPage page) => page.GetByRole(AriaRole.Textbox);

    private static Task<string?> StoredAsync(IPage page, string key) =>
        page.EvaluateAsync<string?>("k => localStorage.getItem(k)", key);

    private static async Task EnterTargetAsync(IPage page, string text, string commitKey = "Tab")
    {
        await Field(page).FillAsync(text);
        await Field(page).PressAsync(commitKey); // commits the change event
        // Focusing the field opens the date picker popup, which overlays the settings below: close it so these tests can reach the radios.
        await Field(page).PressAsync("Escape");
        await Assertions.Expect(page.GetByRole(AriaRole.Dialog)).ToHaveCountAsync(0);
    }

    /// <summary>Installs a fake browser clock, loads the app, then freezes time so assertions are deterministic.</summary>
    private async Task<IPage> OpenAsync(IBrowserContext context)
    {
        var page = await context.NewPageAsync();
        await page.Clock.InstallAsync(new() { TimeDate = Now });
        await page.GotoAsync(app.BaseUrl);
        await Assertions.Expect(Field(page)).ToBeVisibleAsync();
        await page.Clock.PauseAtAsync(FrozenAt);
        return page;
    }
}
