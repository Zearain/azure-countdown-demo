using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace CountdownWidget.BehaviorTests;

// Typed field, per-locale formats, chips, calendar button and narrow layouts.
// Browser clock is frozen at 2030-01-01 10:01 UTC (Tuesday), 11:01 in Europe/Oslo.
public sealed partial class CountdownBehaviorTests
{
    [Theory]
    [InlineData("Enter")]
    [InlineData("Tab")]
    public async Task GivenTypedValidText_WhenCommittedWithKey_ThenCountdownIsShown(string key)
    {
        await using var context = await app.NewContextAsync(locale: "en-GB");
        var page = await OpenAsync(context);

        await EnterTargetAsync(page, TargetLocal, key);

        await ExpectTilesAsync(page, days: 2, hours: 1, minutes: 30, seconds: 0);
        await Assertions.Expect(Field(page)).ToHaveValueAsync(TargetLocal);
    }

    [Theory]
    [InlineData("en-GB", "02/01/2030 09:00", "24/12/2030 18:00")]
    [InlineData("nb-NO", "02.01.2030 09:00", "24.12.2030 18:00")]
    [InlineData("sv-SE", "2030-01-02 09:00", "2030-12-24 18:00")]
    public async Task GivenLocale_WhenTypingInItsFormat_ThenPlaceholderAndCommittedTextUseThatFormat(string locale, string placeholder, string typed)
    {
        await using var context = await app.NewContextAsync(locale: locale);
        var page = await OpenAsync(context);
        await Assertions.Expect(Field(page)).ToHaveAttributeAsync("placeholder", placeholder);

        await EnterTargetAsync(page, typed, "Enter");

        await Assertions.Expect(Field(page)).ToHaveValueAsync(typed);
        await Assertions.Expect(page.Locator(".target-local")).ToHaveTextAsync(new Regex(@"24.*2030.*18:00"));
        await Assertions.Expect(Field(page)).Not.ToHaveAttributeAsync("aria-invalid", "true");
    }

    [Theory]
    [InlineData("en-GB", "Enter a date and time like 02/01/2030 09:00.")]
    [InlineData("nb-NO", "Skriv inn dato og klokkeslett, for eksempel 02.01.2030 09:00.")]
    public async Task GivenGarbageText_WhenCommitted_ThenLocalizedErrorShownAndPreviousCountdownKept(string locale, string helper)
    {
        await using var context = await app.NewContextAsync(locale: locale);
        var page = await OpenAsync(context);
        var valid = locale == "en-GB" ? TargetLocal : "03.01.2030 12:31";
        await EnterTargetAsync(page, valid);
        await ExpectTilesAsync(page, days: 2, hours: 1, minutes: 30, seconds: 0, locale);

        await EnterTargetAsync(page, "not a date", "Enter");

        await Assertions.Expect(Field(page)).ToHaveAttributeAsync("aria-invalid", "true");
        await Assertions.Expect(Field(page)).ToHaveValueAsync("not a date");
        var message = page.GetByText(helper);
        await Assertions.Expect(message).ToBeVisibleAsync();
        await Assertions.Expect(message).ToHaveAttributeAsync("aria-live", "polite");
        await ExpectTilesAsync(page, days: 2, hours: 1, minutes: 30, seconds: 0, locale);
    }

    [Fact]
    public async Task GivenCommittedTarget_WhenFieldIsEmptied_ThenErrorShownAndTargetIsNotCleared()
    {
        await using var context = await app.NewContextAsync(locale: "en-GB");
        var page = await OpenAsync(context);
        await EnterTargetAsync(page, TargetLocal);

        await EnterTargetAsync(page, "", "Enter");

        await Assertions.Expect(Field(page)).ToHaveAttributeAsync("aria-invalid", "true");
        await Assertions.Expect(page.GetByText("Enter a date and time like 02/01/2030 09:00.")).ToBeVisibleAsync();
        await ExpectTilesAsync(page, days: 2, hours: 1, minutes: 30, seconds: 0);
    }

    [Fact]
    public async Task GivenInvalidText_WhenValidTextIsCommitted_ThenErrorClears()
    {
        await using var context = await app.NewContextAsync(locale: "en-GB");
        var page = await OpenAsync(context);
        await EnterTargetAsync(page, "nonsense", "Enter");
        await Assertions.Expect(Field(page)).ToHaveAttributeAsync("aria-invalid", "true");

        await EnterTargetAsync(page, TargetLocal, "Enter");

        await Assertions.Expect(Field(page)).Not.ToHaveAttributeAsync("aria-invalid", "true");
        await Assertions.Expect(page.Locator("#target-help")).ToBeEmptyAsync(); // live region stays, text goes
        Assert.Equal(0, await page.Locator("#target-help").EvaluateAsync<double>("e => e.getBoundingClientRect().height + parseFloat(getComputedStyle(e).marginTop)"));
        await ExpectTilesAsync(page, days: 2, hours: 1, minutes: 30, seconds: 0);
    }

    // Frozen "now" is Tuesday 1 Jan 2030: tomorrow is Wed 2 Jan, the next Monday is 7 Jan, the next 1 Jan is 2031.
    [Theory]
    [InlineData("en-GB", "Tomorrow 09:00", "02/01/2030 09:00")]
    [InlineData("en-GB", "Next Monday", "07/01/2030 09:00")]
    [InlineData("en-GB", "New Year", "01/01/2031 00:00")]
    [InlineData("nb-NO", "I morgen 09:00", "02.01.2030 09:00")]
    [InlineData("nb-NO", "Neste mandag", "07.01.2030 09:00")]
    [InlineData("nb-NO", "Nyttår", "01.01.2031 00:00")]
    public async Task GivenChip_WhenClicked_ThenTargetIsSetFromFrozenClock(string locale, string chip, string expectedField)
    {
        await using var context = await app.NewContextAsync(locale: locale);
        var page = await OpenAsync(context);

        await page.GetByRole(AriaRole.Button, new() { Name = chip }).ClickAsync();

        await Assertions.Expect(Field(page)).ToHaveValueAsync(expectedField);
        await Assertions.Expect(page.Locator(".tile")).ToHaveCountAsync(4);
    }

    [Fact]
    public async Task GivenTomorrowChip_WhenClicked_ThenTilesCountDownToNineTomorrow()
    {
        await using var context = await app.NewContextAsync(locale: "en-GB");
        var page = await OpenAsync(context);

        await page.GetByRole(AriaRole.Button, new() { Name = "Tomorrow 09:00" }).ClickAsync();

        await ExpectTilesAsync(page, days: 0, hours: 21, minutes: 59, seconds: 0);
    }

    // ---- Docked date picker popup (Components/DatePickerPopup.razor) ----

    private static ILocator Popup(IPage page) => page.GetByRole(AriaRole.Dialog);

    private static ILocator Day(IPage page, string isoDate) => page.Locator($"button.day[data-date='{isoDate}']");

    private static ILocator HourInput(IPage page) => Popup(page).GetByLabel("Hour", new() { Exact = true });

    private static ILocator MinuteInput(IPage page) => Popup(page).GetByLabel("Minute", new() { Exact = true });

    private static Task<string?> StoredTargetAsync(IPage page) =>
        page.EvaluateAsync<string?>("() => localStorage.getItem('countdown.target')");

    private static async Task OpenPopupAsync(IPage page)
    {
        await Field(page).ClickAsync();
        await Assertions.Expect(Popup(page)).ToBeVisibleAsync();
    }

    // The browser's own local-time conversion (context timezone is fixed to Europe/Oslo), so the expectation is timezone-safe.
    private static async Task<DateTimeOffset> BrowserLocalToUtcAsync(IPage page, int year, int month, int day, int hour, int minute)
    {
        var ms = await page.EvaluateAsync<double>($"() => new Date({year}, {month - 1}, {day}, {hour}, {minute}).getTime()");
        return DateTimeOffset.FromUnixTimeMilliseconds((long)ms);
    }

    private static async Task SetTimeAsync(IPage page, string hour, string minute)
    {
        await HourInput(page).FillAsync(hour);
        await HourInput(page).PressAsync("Tab"); // commits the change event
        await MinuteInput(page).FillAsync(minute);
        await MinuteInput(page).PressAsync("Tab");
    }

    [Fact]
    public async Task GivenClosedPopup_WhenFieldIsClicked_ThenPopupOpensAndFieldIsExpanded()
    {
        await using var context = await app.NewContextAsync(locale: "en-GB");
        var page = await OpenAsync(context);
        await Assertions.Expect(Popup(page)).ToHaveCountAsync(0);
        await Assertions.Expect(Field(page)).ToHaveAttributeAsync("aria-expanded", "false");

        await Field(page).ClickAsync();

        await Assertions.Expect(Popup(page)).ToBeVisibleAsync();
        await Assertions.Expect(Field(page)).ToHaveAttributeAsync("aria-expanded", "true");
    }

    [Fact]
    public async Task GivenClosedPopup_WhenCalendarButtonIsClicked_ThenPopupOpens()
    {
        await using var context = await app.NewContextAsync(locale: "en-GB");
        var page = await OpenAsync(context);

        await page.GetByRole(AriaRole.Button, new() { Name = "Open calendar" }).ClickAsync();

        await Assertions.Expect(Popup(page)).ToBeVisibleAsync();
        await Assertions.Expect(Field(page)).ToHaveAttributeAsync("aria-expanded", "true");
    }

    [Fact]
    public async Task GivenOpenPopup_WhenDayAndTimePickedAndOkPressed_ThenTargetIsSavedAndShown()
    {
        await using var context = await app.NewContextAsync(locale: "en-GB");
        var page = await OpenAsync(context);
        await OpenPopupAsync(page);

        await Day(page, "2030-01-15").ClickAsync();
        await SetTimeAsync(page, "18", "30");
        await Popup(page).GetByRole(AriaRole.Button, new() { Name = "OK", Exact = true }).ClickAsync();

        await Assertions.Expect(Popup(page)).ToHaveCountAsync(0);
        await Assertions.Expect(Field(page)).ToHaveValueAsync("15/01/2030 18:30");
        await Assertions.Expect(page.Locator(".tile")).ToHaveCountAsync(4);
        await ExpectTilesAsync(page, days: 14, hours: 7, minutes: 29, seconds: 0); // 17:30 UTC minus frozen 10:01 UTC
        var expected = await BrowserLocalToUtcAsync(page, 2030, 1, 15, 18, 30);
        var stored = await StoredTargetAsync(page);
        Assert.NotNull(stored);
        Assert.Equal(expected, DateTimeOffset.Parse(stored, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal).ToUniversalTime());
        Assert.Matches(@"(Z|\+00:00)$", stored);
    }

    [Fact]
    public async Task GivenOpenPopupWithEditsAndSavedTarget_WhenEscapePressed_ThenPopupClosesAndTargetIsUnchanged()
    {
        await using var context = await app.NewContextAsync(locale: "en-GB");
        var page = await OpenAsync(context);
        await EnterTargetAsync(page, TargetLocal);
        var before = await StoredTargetAsync(page);
        await OpenPopupAsync(page);
        await Day(page, "2030-01-15").ClickAsync();

        await page.Keyboard.PressAsync("Escape");

        await Assertions.Expect(Popup(page)).ToHaveCountAsync(0);
        await Assertions.Expect(Field(page)).ToHaveValueAsync(TargetLocal);
        Assert.Equal(before, await StoredTargetAsync(page));
    }

    [Fact]
    public async Task GivenOpenPopup_WhenOutsideIsClicked_ThenPopupClosesAndTargetIsUnchanged()
    {
        await using var context = await app.NewContextAsync(locale: "en-GB");
        var page = await OpenAsync(context);
        await OpenPopupAsync(page);
        await Day(page, "2030-01-15").ClickAsync();

        await page.GetByRole(AriaRole.Heading, new() { Level = 1 }).ClickAsync();

        await Assertions.Expect(Popup(page)).ToHaveCountAsync(0);
        await Assertions.Expect(Field(page)).ToHaveAttributeAsync("aria-expanded", "false");
        Assert.Null(await StoredTargetAsync(page));
    }

    [Fact]
    public async Task GivenOpenPopupWithEdits_WhenCancelIsPressed_ThenPopupClosesAndTargetIsUnchanged()
    {
        await using var context = await app.NewContextAsync(locale: "en-GB");
        var page = await OpenAsync(context);
        await EnterTargetAsync(page, TargetLocal);
        var before = await StoredTargetAsync(page);
        await OpenPopupAsync(page);
        await Day(page, "2030-01-15").ClickAsync();

        await Popup(page).GetByRole(AriaRole.Button, new() { Name = "Cancel" }).ClickAsync();

        await Assertions.Expect(Popup(page)).ToHaveCountAsync(0);
        await Assertions.Expect(Field(page)).ToHaveValueAsync(TargetLocal);
        Assert.Equal(before, await StoredTargetAsync(page));
    }

    [Theory]
    [InlineData("OK")]
    [InlineData("Cancel")]
    [InlineData("Escape")]
    public async Task GivenPopupClosedFromInside_WhenFocusReturnsToField_ThenPopupStaysClosedUntilFieldIsClickedAgain(string how)
    {
        await using var context = await app.NewContextAsync(locale: "en-GB");
        var page = await OpenAsync(context);
        await OpenPopupAsync(page);
        await Day(page, "2030-01-15").ClickAsync(); // moves focus into the popup
        await page.EvaluateAsync("""
            () => {
                window.__popupAppeared = false;
                new MutationObserver(ms => {
                    if (ms.some(m => [...m.addedNodes].some(n => n.nodeType === 1 && (n.matches('[role=dialog]') || n.querySelector('[role=dialog]'))))) window.__popupAppeared = true;
                }).observe(document.body, { childList: true, subtree: true });
            }
            """);

        if (how == "Escape")
        {
            await page.Keyboard.PressAsync("Escape");
        }
        else
        {
            await Popup(page).GetByRole(AriaRole.Button, new() { Name = how, Exact = true }).ClickAsync();
        }

        await Assertions.Expect(Field(page)).ToBeFocusedAsync();
        await Assertions.Expect(Popup(page)).ToHaveCountAsync(0);
        Assert.False(await page.EvaluateAsync<bool>("() => window.__popupAppeared"), "popup reopened after closing"); // page timers are frozen, so no rAF/setTimeout waits
        await Assertions.Expect(Popup(page)).ToHaveCountAsync(0);
        await Assertions.Expect(Field(page)).ToHaveAttributeAsync("aria-expanded", "false");

        await Field(page).ClickAsync();

        await Assertions.Expect(Popup(page)).ToBeVisibleAsync();
    }

    [Fact]
    public async Task GivenOpenPopup_WhenValidDateIsTyped_ThenTargetIsSetAndPopupFollowsTypedDate()
    {
        await using var context = await app.NewContextAsync(locale: "en-GB");
        var page = await OpenAsync(context);
        await OpenPopupAsync(page);

        await Field(page).FillAsync("24/12/2030 18:45");
        await Field(page).PressAsync("Enter");

        await ExpectTilesAsync(page, days: 357, hours: 7, minutes: 44, seconds: 0);
        Assert.NotNull(await StoredTargetAsync(page));
        await Assertions.Expect(Popup(page)).ToBeVisibleAsync();
        await Assertions.Expect(Popup(page).Locator(".month-label")).ToHaveTextAsync("December 2030");
        await Assertions.Expect(Day(page, "2030-12-24")).ToHaveAttributeAsync("aria-selected", "true");
        await Assertions.Expect(HourInput(page)).ToHaveValueAsync("18");
        await Assertions.Expect(MinuteInput(page)).ToHaveValueAsync("45");
    }

    [Fact]
    public async Task GivenFocusedDay_WhenArrowKeysPressed_ThenSelectionMovesAndPageDoesNotScroll()
    {
        await using var context = await app.NewContextAsync(locale: "en-GB");
        var page = await OpenAsync(context);
        await page.SetViewportSizeAsync(400, 900);
        await OpenPopupAsync(page);
        // Size the viewport so the whole day grid is visible while the popup's lower part (time row, buttons) still overflows:
        // then focus() on a moved-to day cannot scroll, and any scroll comes from the arrow key's default action.
        var gridBottom = await page.Locator("[role=grid]").EvaluateAsync<double>("e => e.getBoundingClientRect().bottom");
        await page.SetViewportSizeAsync(400, (int)Math.Ceiling(gridBottom) + 10);
        await Day(page, "2030-01-15").ClickAsync(); // selects and focuses; Jan 2030 grid
        Assert.True(await page.EvaluateAsync<bool>("() => document.documentElement.scrollHeight > window.innerHeight"), "page must be scrollable for this test");
        var scrollBefore = await page.EvaluateAsync<double>("() => window.scrollY");

        await page.Keyboard.PressAsync("ArrowRight");
        await Assertions.Expect(Day(page, "2030-01-16")).ToHaveAttributeAsync("aria-selected", "true");
        await page.Keyboard.PressAsync("ArrowDown");
        await Assertions.Expect(Day(page, "2030-01-23")).ToHaveAttributeAsync("aria-selected", "true");
        await page.Keyboard.PressAsync("ArrowLeft");
        await Assertions.Expect(Day(page, "2030-01-22")).ToHaveAttributeAsync("aria-selected", "true");
        await page.Keyboard.PressAsync("ArrowUp");
        await Assertions.Expect(Day(page, "2030-01-15")).ToHaveAttributeAsync("aria-selected", "true");
        await Assertions.Expect(Day(page, "2030-01-15")).ToBeFocusedAsync();

        Assert.Equal(scrollBefore, await page.EvaluateAsync<double>("() => window.scrollY"));
    }

    [Fact]
    public async Task GivenNorwegianLanguage_WhenPopupOpens_ThenWeekStartsOnMondayAndMonthNameIsNorwegian()
    {
        await using var context = await app.NewContextAsync(locale: "en-GB");
        var page = await OpenAsync(context);
        await page.Locator("#language-group").GetByRole(AriaRole.Radio, new() { Name = "Norsk", Exact = true }).CheckAsync();

        await Field(page).ClickAsync();

        await Assertions.Expect(Popup(page)).ToBeVisibleAsync();
        var headers = Popup(page).GetByRole(AriaRole.Columnheader);
        await Assertions.Expect(headers).ToHaveCountAsync(7);
        await Assertions.Expect(headers.First).ToHaveAttributeAsync("aria-label", "mandag");
        await Assertions.Expect(headers.Last).ToHaveAttributeAsync("aria-label", "søndag");
        await Assertions.Expect(Popup(page).Locator(".month-label")).ToHaveTextAsync("Januar 2030");
        await Assertions.Expect(Popup(page).GetByRole(AriaRole.Button, new() { Name = "Avbryt" })).ToBeVisibleAsync();
    }

    [Theory]
    [InlineData(480)]
    [InlineData(360)]
    public async Task GivenNarrowViewportAndFourDigitDays_WhenTilesRender_ThenNothingOverflows(int width)
    {
        await using var context = await app.NewContextAsync(locale: "en-GB");
        var page = await OpenAsync(context);
        await page.SetViewportSizeAsync(width, 800);

        await EnterTargetAsync(page, "01/01/2033 12:00");

        await Assertions.Expect(page.GetByRole(AriaRole.Group, new() { Name = "Days" })).ToHaveTextAsync(new Regex(@"^\s*\d{4}\s*Days\s*$"));
        var overflow = await page.EvaluateAsync<string[]>("""
            () => [...document.querySelectorAll('.tile')]
                .filter(t => t.scrollWidth > t.clientWidth)
                .map(t => t.getAttribute('aria-label') + ' ' + t.scrollWidth + '>' + t.clientWidth)
            """);
        Assert.Empty(overflow);
        Assert.True(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= document.documentElement.clientWidth"), "page scrolls horizontally");
    }

    private static async Task ExpectTilesAsync(IPage page, int days, int hours, int minutes, int seconds, string locale)
    {
        if (locale != "nb-NO")
        {
            await ExpectTilesAsync(page, days, hours, minutes, seconds);
            return;
        }

        string[] labels = ["Dager", "Timer", "Minutter", "Sekunder"];
        int[] values = [days, hours, minutes, seconds];
        for (var i = 0; i < labels.Length; i++)
        {
            await Assertions.Expect(page.GetByRole(AriaRole.Group, new() { Name = labels[i] }))
                .ToHaveTextAsync(new Regex($@"^\s*{values[i]}\s*{labels[i]}\s*$"));
        }
    }
}
