using System.Globalization;
using Bunit;
using CountdownWidget.Components;
using CountdownWidget.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace CountdownWidget.Tests;

// Changing the language mutates the process-wide culture, so these tests share the non-parallel collection.
[Collection("Culture")]
public class DatePickerPopupTests : BunitContext
{
    private static readonly DateTimeOffset Now = new(2030, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private readonly CultureInfo _originalCulture = CultureInfo.CurrentCulture;
    private readonly CultureInfo _originalUiCulture = CultureInfo.CurrentUICulture;
    private readonly CultureInfo? _originalDefaultCulture = CultureInfo.DefaultThreadCurrentCulture;
    private readonly CultureInfo? _originalDefaultUiCulture = CultureInfo.DefaultThreadCurrentUICulture;
    private readonly List<DateTimeOffset> _confirmed = [];
    private int _closed;

    public DatePickerPopupTests()
    {
        var english = CultureInfo.GetCultureInfo("en-GB");
        CultureInfo.CurrentCulture = english;
        CultureInfo.CurrentUICulture = english;
        CultureInfo.DefaultThreadCurrentCulture = english;
        CultureInfo.DefaultThreadCurrentUICulture = english;

        Services.AddSingleton<TimeProvider>(new FakeTimeProvider(Now));
        Services.AddSingleton<TargetInput>();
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

    private static DateTimeOffset LocalToUtc(DateTime local) =>
        new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local)).ToUniversalTime();

    private IRenderedComponent<DatePickerPopup> RenderPopup(DateTimeOffset? value = null, bool open = true)
    {
        Prefs.InitializeAsync().GetAwaiter().GetResult();
        return Render<DatePickerPopup>(p => p
            .Add(c => c.Open, open)
            .Add(c => c.Value, value)
            .Add(c => c.OnConfirm, EventCallback.Factory.Create<DateTimeOffset>(this, d => _confirmed.Add(d)))
            .Add(c => c.OnClose, EventCallback.Factory.Create(this, () => _closed++)));
    }

    private static string MonthLabel(IRenderedComponent<DatePickerPopup> cut) => cut.Find(".month-label").TextContent.Trim();

    private static void Press(AngleSharp.Dom.IElement element, string key) =>
        element.KeyDown(new KeyboardEventArgs { Key = key });

    private static string? SelectedDate(IRenderedComponent<DatePickerPopup> cut) =>
        cut.Find("[aria-selected=true]").GetAttribute("data-date");

    [Fact]
    public void GivenClosed_WhenRendered_ThenNothingIsRendered()
    {
        var cut = RenderPopup(open: false);

        Assert.Empty(cut.FindAll("[role=dialog]"));
    }

    [Fact]
    public void GivenOpenWithValue_WhenRendered_ThenViewsTheValuesMonthWithItSelected()
    {
        var value = LocalToUtc(new DateTime(2030, 3, 15, 10, 30, 0));

        var cut = RenderPopup(value);

        Assert.Equal("March 2030", MonthLabel(cut));
        Assert.Equal("2030-03-15", SelectedDate(cut));
        Assert.Equal("10", cut.Find("input[aria-label=Hour]").GetAttribute("value"));
        Assert.Equal("30", cut.Find("input[aria-label=Minute]").GetAttribute("value"));
        Assert.Equal(42, cut.FindAll("[role=gridcell] button").Count);
    }

    [Fact]
    public void GivenOpenWithoutValue_WhenRendered_ThenSelectsTodayAtNineOClock()
    {
        var cut = RenderPopup();

        Assert.Equal("January 2030", MonthLabel(cut));
        Assert.Equal(TimeZoneInfo.ConvertTime(Now, TimeZoneInfo.Local).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), SelectedDate(cut));
        Assert.Equal("09", cut.Find("input[aria-label=Hour]").GetAttribute("value")?.PadLeft(2, '0'));
        Assert.Equal("date", Assert.Single(cut.FindAll("[aria-current=date]")).GetAttribute("aria-current"));
    }

    [Fact]
    public async Task GivenNorwegian_WhenRendered_ThenWeekStartsOnMondayAndMonthIsLocalized()
    {
        var nb = CultureInfo.GetCultureInfo("nb-NO");
        var cut = RenderPopup(LocalToUtc(new DateTime(2030, 3, 15, 10, 0, 0)));

        await Prefs.SetLanguageAsync("nb-NO");
        cut.WaitForAssertion(() => Assert.Equal("Mars 2030", MonthLabel(cut)));

        var weekdays = cut.FindAll("[role=columnheader]").Select(h => h.TextContent.Trim()).ToList();
        Assert.Equal(7, weekdays.Count);
        Assert.Equal(nb.DateTimeFormat.ShortestDayNames[1], weekdays[0]);
        Assert.Equal(nb.DateTimeFormat.ShortestDayNames[0], weekdays[6]);
        Assert.Equal("Mars 2030", MonthLabel(cut));
        Assert.Equal("Forrige måned", cut.Find("button.prev").GetAttribute("aria-label"));
        Assert.Equal("Avbryt", cut.Find("button.cancel").TextContent.Trim());
    }

    [Fact]
    public void GivenEnglish_WhenRendered_ThenWeekStartsOnMonday()
    {
        var cut = RenderPopup(LocalToUtc(new DateTime(2030, 3, 15, 10, 0, 0)));

        var first = cut.FindAll("[role=columnheader]").First().TextContent.Trim();
        Assert.Equal(CultureInfo.GetCultureInfo("en-GB").DateTimeFormat.ShortestDayNames[1], first);
        Assert.Equal("2030-02-25", cut.FindAll("[role=gridcell] button").First().GetAttribute("data-date"));
    }

    [Fact]
    public void GivenSelectedDayAndChangedTime_WhenOk_ThenConfirmsTheUtcInstantAndCloses()
    {
        var cut = RenderPopup(LocalToUtc(new DateTime(2030, 3, 15, 10, 30, 0)));

        cut.Find("[data-date='2030-03-20']").Click();
        cut.Find("input[aria-label=Hour]").Change("14");
        cut.Find("input[aria-label=Minute]").Change("45");
        cut.Find("button.ok").Click();

        Assert.Equal(LocalToUtc(new DateTime(2030, 3, 20, 14, 45, 0)), Assert.Single(_confirmed));
        Assert.Equal(1, _closed);
    }

    [Fact]
    public void GivenOutOfRangeTime_WhenChanged_ThenItIsClamped()
    {
        var cut = RenderPopup(LocalToUtc(new DateTime(2030, 3, 15, 10, 30, 0)));

        cut.Find("input[aria-label=Hour]").Change("99");
        cut.Find("input[aria-label=Minute]").Change("-5");
        cut.Find("button.ok").Click();

        Assert.Equal(LocalToUtc(new DateTime(2030, 3, 15, 23, 0, 0)), Assert.Single(_confirmed));
    }

    [Fact]
    public void GivenOpen_WhenCancel_ThenClosesWithoutConfirming()
    {
        var cut = RenderPopup(LocalToUtc(new DateTime(2030, 3, 15, 10, 30, 0)));

        cut.Find("button.cancel").Click();

        Assert.Empty(_confirmed);
        Assert.Equal(1, _closed);
    }

    [Fact]
    public void GivenOpen_WhenEscape_ThenCloses()
    {
        var cut = RenderPopup(LocalToUtc(new DateTime(2030, 3, 15, 10, 30, 0)));

        Press(cut.Find("[role=dialog]"), "Escape");

        Assert.Equal(1, _closed);
        Assert.Empty(_confirmed);
    }

    [Fact]
    public void GivenOpen_WhenNavigatingMonths_ThenLabelChanges()
    {
        var cut = RenderPopup(LocalToUtc(new DateTime(2030, 3, 15, 10, 30, 0)));

        cut.Find("button.next").Click();
        Assert.Equal("April 2030", MonthLabel(cut));

        cut.Find("button.prev").Click();
        cut.Find("button.prev").Click();
        Assert.Equal("February 2030", MonthLabel(cut));
    }

    [Fact]
    public void GivenDayInAdjacentMonth_WhenClicked_ThenNavigatesThereAndSelectsIt()
    {
        var cut = RenderPopup(LocalToUtc(new DateTime(2030, 3, 15, 10, 30, 0)));

        cut.Find("[data-date='2030-04-02']").Click();

        Assert.Equal("April 2030", MonthLabel(cut));
        Assert.Equal("2030-04-02", SelectedDate(cut));
    }

    [Fact]
    public void GivenSelectedDay_WhenArrowKeys_ThenSelectionMovesByDayWeekAndMonth()
    {
        var cut = RenderPopup(LocalToUtc(new DateTime(2030, 3, 15, 10, 30, 0)));

        Press(cut.Find("[role=grid]"), "ArrowRight");
        Assert.Equal("2030-03-16", SelectedDate(cut));

        Press(cut.Find("[role=grid]"), "ArrowLeft");
        Press(cut.Find("[role=grid]"), "ArrowDown");
        Assert.Equal("2030-03-22", SelectedDate(cut));

        Press(cut.Find("[role=grid]"), "ArrowUp");
        Assert.Equal("2030-03-15", SelectedDate(cut));

        Press(cut.Find("[role=grid]"), "PageDown");
        Assert.Equal("2030-04-15", SelectedDate(cut));
        Assert.Equal("April 2030", MonthLabel(cut));

        Press(cut.Find("[role=grid]"), "PageUp");
        Assert.Equal("2030-03-15", SelectedDate(cut));
    }

    [Fact]
    public void GivenSelectedDay_WhenArrowCrossesMonthEnd_ThenViewFollows()
    {
        var cut = RenderPopup(LocalToUtc(new DateTime(2030, 3, 31, 10, 30, 0)));

        Press(cut.Find("[role=grid]"), "ArrowRight");

        Assert.Equal("2030-04-01", SelectedDate(cut));
        Assert.Equal("April 2030", MonthLabel(cut));
    }

    [Fact]
    public void GivenDateOutsideSupportedRange_WhenOk_ThenStaysOpenAndDoesNotConfirm()
    {
        // 1900-01-02 is the earliest month the target accepts; December 1899 is out of range.
        var cut = RenderPopup(LocalToUtc(new DateTime(1900, 1, 2, 12, 0, 0)));

        cut.Find("button.prev").Click();
        cut.Find("[data-date='1899-12-15']").Click();
        cut.Find("button.ok").Click();

        Assert.Empty(_confirmed);
        Assert.Equal(0, _closed);
        Assert.NotEmpty(cut.FindAll("[role=dialog]"));
    }

    private void Rerender(IRenderedComponent<DatePickerPopup> cut, DateTimeOffset? value) =>
        cut.Render(p => p.Add(c => c.Open, true).Add(c => c.Value, value));

    [Fact]
    public void GivenOpen_WhenValueChanges_ThenViewSelectionAndTimeFollowIt()
    {
        var cut = RenderPopup(LocalToUtc(new DateTime(2030, 3, 15, 10, 30, 0)));

        Rerender(cut, LocalToUtc(new DateTime(2031, 7, 4, 16, 45, 0)));

        Assert.Equal("July 2031", MonthLabel(cut));
        Assert.Equal("2031-07-04", SelectedDate(cut));
        Assert.Equal("16", cut.Find("input[aria-label=Hour]").GetAttribute("value"));
        Assert.Equal("45", cut.Find("input[aria-label=Minute]").GetAttribute("value"));
    }

    [Fact]
    public void GivenOpenWithEdits_WhenRerenderedWithSameValue_ThenEditsAreKept()
    {
        var value = LocalToUtc(new DateTime(2030, 3, 15, 10, 30, 0));
        var cut = RenderPopup(value);

        cut.Find("[data-date='2030-03-20']").Click();
        cut.Find("input[aria-label=Hour]").Change("14");
        Rerender(cut, value);

        Assert.Equal("2030-03-20", SelectedDate(cut));
        Assert.Equal("14", cut.Find("input[aria-label=Hour]").GetAttribute("value"));
    }

    [Fact]
    public void GivenOpenWithEdits_WhenValueBecomesNull_ThenStateIsLeftAlone()
    {
        var cut = RenderPopup(LocalToUtc(new DateTime(2030, 3, 15, 10, 30, 0)));

        cut.Find("[data-date='2030-03-20']").Click();
        Rerender(cut, null);

        Assert.Equal("2030-03-20", SelectedDate(cut));
        Assert.Equal("March 2030", MonthLabel(cut));
    }

    [Fact]
    public async Task GivenOpen_WhenLanguageSwitches_ThenLabelAndWeekdaysUpdateLive()
    {
        var cut = RenderPopup(LocalToUtc(new DateTime(2030, 3, 15, 10, 30, 0)));
        Assert.Equal("March 2030", MonthLabel(cut));

        await Prefs.SetLanguageAsync("sv-SE");

        cut.WaitForAssertion(() => Assert.Equal("Mars 2030", MonthLabel(cut)));
        Assert.Equal("Föregående månad", cut.Find("button.prev").GetAttribute("aria-label"));
    }

    [Fact]
    public async Task GivenDisposedComponent_WhenPreferencesChange_ThenNoRenderHappens()
    {
        var cut = RenderPopup(LocalToUtc(new DateTime(2030, 3, 15, 10, 30, 0)));
        var renders = cut.RenderCount;

        await DisposeComponentsAsync();
        await Prefs.SetThemeAsync(ThemeChoice.Light);

        Assert.Equal(renders, cut.RenderCount);
    }
}
