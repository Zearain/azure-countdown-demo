using System.Globalization;
using Bunit;
using CountdownWidget.Pages;
using CountdownWidget.Services;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Microsoft.JSInterop;

namespace CountdownWidget.Tests;

// UseCulture sets the process-wide CultureInfo.DefaultThreadCurrent(UI)Culture and restores it in Dispose.
// Other test classes must not depend on the default culture, because xUnit runs classes in parallel.
[Collection("Culture")]
public class HomeTests : BunitContext
{
    private const string Key = "countdown.target";
    private const string AttachCall = "pickerDismiss.attach";
    private const string DetachCall = "pickerDismiss.detach";
    private static readonly DateTimeOffset Now = new(2030, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private readonly FakeTimeProvider _time = new(Now);
    private readonly CultureInfo _originalCulture = CultureInfo.CurrentCulture;
    private readonly CultureInfo _originalUiCulture = CultureInfo.CurrentUICulture;
    private readonly CultureInfo? _originalDefaultCulture = CultureInfo.DefaultThreadCurrentCulture;
    private readonly CultureInfo? _originalDefaultUiCulture = CultureInfo.DefaultThreadCurrentUICulture;

    public HomeTests()
    {
        Services.AddSingleton<TimeProvider>(_time);
        Services.AddSingleton<CountdownCalculator>();
        Services.AddSingleton<TargetStore>();
        Services.AddSingleton<TargetInput>();
        Services.AddSingleton(_ => new Preferences(JSInterop.JSRuntime));
        UseCulture("en-GB");
        JSInterop.SetupVoid("localStorage.setItem", _ => true).SetVoidResult();
        JSInterop.SetupVoid("localStorage.removeItem", _ => true).SetVoidResult();
        JSInterop.SetupVoid("document.documentElement.removeAttribute", _ => true).SetVoidResult();
        JSInterop.Setup<string?>("localStorage.getItem", "countdown.language").SetResult(null);
        JSInterop.Setup<string?>("localStorage.getItem", "countdown.theme").SetResult(null);
        JSInterop.SetupVoid("document.documentElement.setAttribute", _ => true).SetVoidResult();
        JSInterop.SetupVoid(AttachCall, _ => true).SetVoidResult();
        JSInterop.SetupVoid(DetachCall, _ => true).SetVoidResult();
    }

    protected override void Dispose(bool disposing)
    {
        CultureInfo.CurrentCulture = _originalCulture;
        CultureInfo.CurrentUICulture = _originalUiCulture;
        CultureInfo.DefaultThreadCurrentCulture = _originalDefaultCulture;
        CultureInfo.DefaultThreadCurrentUICulture = _originalDefaultUiCulture;
        base.Dispose(disposing);
    }

    private void UseCulture(string name)
    {
        var culture = CultureInfo.GetCultureInfo(name);
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
    }

    private IRenderedComponent<Home> RenderWithStored(string? stored)
    {
        JSInterop.Setup<string?>("localStorage.getItem", Key).SetResult(stored);
        Services.GetRequiredService<Preferences>().InitializeAsync().GetAwaiter().GetResult(); // as Program.cs does before RunAsync
        return Render<Home>();
    }

    private static string Iso(DateTimeOffset value) => value.ToString("O", CultureInfo.InvariantCulture);

    private static DateTimeOffset LocalToUtc(DateTime local) =>
        new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local)).ToUniversalTime();

    private DateTimeOffset SavedTarget() =>
        DateTimeOffset.Parse((string)JSInterop.Invocations["localStorage.setItem"].Single(i => (string?)i.Arguments[0] == Key).Arguments[1]!, CultureInfo.InvariantCulture);

    private static string Tile(IRenderedComponent<Home> cut, string label) =>
        cut.Find($"[role=group][aria-label='{label}'] .tile-value").TextContent.Trim();

    [Fact]
    public void NoStoredTarget_ShowsEmptyState()
    {
        var cut = RenderWithStored(null);

        Assert.Contains("Pick a date and time to start counting down.", cut.Markup);
        Assert.Empty(cut.FindAll("[role=group]"));
    }

    [Fact]
    public void StoredTarget_ShowsRemainingTimeAndLocalTarget()
    {
        var target = Now + new TimeSpan(2, 3, 4, 5);
        var cut = RenderWithStored(Iso(target));

        Assert.Equal("2", Tile(cut, "Days"));
        Assert.Equal("3", Tile(cut, "Hours"));
        Assert.Equal("4", Tile(cut, "Minutes"));
        Assert.Equal("5", Tile(cut, "Seconds"));
        var local = TimeZoneInfo.ConvertTime(target, TimeZoneInfo.Local);
        Assert.Equal(local.ToString("g", CultureInfo.CurrentCulture), cut.Find("#target-input").GetAttribute("value"));
        Assert.Contains(local.ToString("f"), cut.Find(".target-local").TextContent);
    }

    [Fact]
    public void InputHasAccessibleNameAndCulturePlaceholder()
    {
        var cut = RenderWithStored(null);
        var targetInput = Services.GetRequiredService<TargetInput>();

        var input = cut.Find("input[type=text]");
        Assert.Equal("Target date and time", cut.Find($"label[for='{input.Id}']").TextContent.Trim());
        Assert.Equal(targetInput.Format(targetInput.QuickTargets().Tomorrow, CultureInfo.CurrentCulture),
            input.GetAttribute("placeholder"));
        Assert.Null(input.GetAttribute("aria-invalid"));
    }

    [Fact]
    public void TypingValidValue_SavesUtcAndShowsCountdown()
    {
        var cut = RenderWithStored(null);
        var expectedUtc = LocalToUtc(new DateTime(2030, 1, 3, 12, 0, 0));

        cut.Find("#target-input").Change("03/01/2030 12:00");

        cut.WaitForAssertion(() => Assert.Equal(expectedUtc, SavedTarget()));
        Assert.NotEmpty(cut.FindAll("[role=group]"));
        Assert.DoesNotContain("Pick a date and time", cut.Markup);
        Assert.Null(cut.Find("#target-input").GetAttribute("aria-invalid"));
    }

    [Theory]
    [InlineData("not a date")]
    [InlineData("")]
    public void InvalidOrEmptyText_ShowsErrorAndLeavesTargetUnchanged(string text)
    {
        var cut = RenderWithStored(Iso(Now + TimeSpan.FromDays(2)));

        cut.Find("#target-input").Change(text);

        var input = cut.Find("#target-input");
        Assert.Equal("true", input.GetAttribute("aria-invalid"));
        Assert.Equal("target-help", input.GetAttribute("aria-describedby"));
        Assert.Equal($"Enter a date and time like {input.GetAttribute("placeholder")}.", cut.Find("#target-help").TextContent.Trim());
        Assert.Equal("polite", cut.Find("#target-help").GetAttribute("aria-live"));
        Assert.Empty(JSInterop.Invocations["localStorage.setItem"]);
        Assert.Equal("2", Tile(cut, "Days"));
    }

    [Fact]
    public void ValidTextAfterInvalid_ClearsError()
    {
        var cut = RenderWithStored(null);
        cut.Find("#target-input").Change("nope");
        Assert.NotNull(cut.Find("#target-input").GetAttribute("aria-invalid"));

        cut.Find("#target-input").Change("03/01/2030 12:00");

        cut.WaitForAssertion(() => Assert.Equal("", cut.Find("#target-help").TextContent.Trim()));
        Assert.Null(cut.Find("#target-input").GetAttribute("aria-invalid"));
        Assert.Null(cut.Find("#target-input").GetAttribute("aria-describedby"));
    }

    [Fact]
    public void HelperLiveRegion_ExistsAndIsEmptyWhileValid()
    {
        var cut = RenderWithStored(null);

        var help = cut.Find("#target-help");
        Assert.Equal("polite", help.GetAttribute("aria-live"));
        Assert.Equal("", help.TextContent.Trim());
        Assert.Null(cut.Find("#target-input").GetAttribute("aria-describedby"));
    }

    [Fact]
    public void StatusLiveRegion_ExistsAndIsEmptyBeforeTimesUp()
    {
        var cut = RenderWithStored(Iso(Now + TimeSpan.FromHours(1)));

        Assert.Equal("", cut.Find("[role=status]").TextContent.Trim());
    }

    [Fact]
    public void SaveFailure_KeepsInMemoryTargetAndDoesNotThrow()
    {
        JSInterop.SetupVoid("localStorage.setItem", _ => true).SetException(new JSException("SecurityError"));
        var cut = RenderWithStored(null);

        cut.Find("#target-input").Change("03/01/2030 12:00");

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("[role=group]")));
        Assert.Null(cut.Find("#target-input").GetAttribute("aria-invalid"));
        Assert.Equal("0", Tile(cut, "Seconds"));
        _time.Advance(TimeSpan.FromSeconds(1));
        cut.WaitForAssertion(() => Assert.Equal("59", Tile(cut, "Seconds")));
    }

    [Theory]
    [InlineData("01/01/0001 00:00")]
    [InlineData("31/12/9999 23:59")]
    public void OutOfRangeYear_ShowsInvalidStateWithoutThrowing(string text)
    {
        var cut = RenderWithStored(null);

        cut.Find("#target-input").Change(text);

        Assert.Equal("true", cut.Find("#target-input").GetAttribute("aria-invalid"));
        Assert.Empty(JSInterop.Invocations["localStorage.setItem"]);
    }

    [Theory]
    [InlineData("Tomorrow 09:00", 2030, 1, 2, 9)]
    [InlineData("Next Monday", 2030, 1, 7, 9)] // 2030-01-01 is a Tuesday
    [InlineData("New Year", 2031, 1, 1, 0)]
    public void ChipClick_SetsAndSavesTarget(string chip, int y, int m, int d, int h)
    {
        var cut = RenderWithStored(null);
        var expected = LocalToUtc(new DateTime(y, m, d, h, 0, 0));

        cut.FindAll("button.chip").Single(b => b.TextContent.Trim() == chip).Click();

        cut.WaitForAssertion(() => Assert.Equal(expected, SavedTarget()));
        Assert.NotEmpty(cut.FindAll("[role=group]"));
        Assert.Equal(Services.GetRequiredService<TargetInput>().Format(expected, CultureInfo.CurrentCulture),
            cut.Find("#target-input").GetAttribute("value"));
    }

    private static string Dialog => "[role=dialog]";

    [Fact]
    public void Picker_IsClosedInitially_AndFieldAdvertisesPopup()
    {
        var cut = RenderWithStored(null);

        Assert.Empty(cut.FindAll(Dialog));
        Assert.Empty(cut.FindAll("input[type=date]"));
        var input = cut.Find("#target-input");
        Assert.Equal("dialog", input.GetAttribute("aria-haspopup"));
        Assert.Equal("false", input.GetAttribute("aria-expanded"));
        Assert.Equal("Open calendar", cut.Find("button.icon-button").GetAttribute("aria-label"));
    }

    [Fact]
    public void FocusingField_OpensPicker()
    {
        var cut = RenderWithStored(null);

        cut.Find("#target-input").Focus();

        Assert.Single(cut.FindAll(Dialog));
        Assert.Equal("true", cut.Find("#target-input").GetAttribute("aria-expanded"));
        Assert.Single(cut.FindAll(".field [role=dialog]"));
        JSInterop.VerifyInvoke(AttachCall);
    }

    [Fact]
    public void ClickingField_OpensPicker()
    {
        var cut = RenderWithStored(null);

        cut.Find("#target-input").Click();

        Assert.Single(cut.FindAll(Dialog));
    }

    [Fact]
    public void ClickingCalendarButton_OpensPicker()
    {
        var cut = RenderWithStored(null);

        cut.Find("button.icon-button").Click();

        Assert.Single(cut.FindAll(Dialog));
        Assert.Equal("true", cut.Find("#target-input").GetAttribute("aria-expanded"));
    }

    [Fact]
    public void Ok_WithPickedDay_UpdatesFieldSavesAndCloses()
    {
        var cut = RenderWithStored(null);
        var expected = LocalToUtc(new DateTime(2030, 1, 15, 9, 0, 0));
        cut.Find("#target-input").Focus();

        cut.Find("button.day[data-date='2030-01-15']").Click();
        cut.Find("button.ok").Click();

        cut.WaitForAssertion(() => Assert.Equal(expected, SavedTarget()));
        Assert.Empty(cut.FindAll(Dialog));
        Assert.Equal(Services.GetRequiredService<TargetInput>().Format(expected, CultureInfo.CurrentCulture),
            cut.Find("#target-input").GetAttribute("value"));
        Assert.NotEmpty(cut.FindAll("[role=group]"));
        Assert.Equal("false", cut.Find("#target-input").GetAttribute("aria-expanded"));
    }

    [Fact]
    public void Ok_KeepsTimeOfDayOfCurrentTarget()
    {
        var cut = RenderWithStored(Iso(LocalToUtc(new DateTime(2030, 1, 3, 18, 45, 0))));
        cut.Find("button.icon-button").Click();

        cut.Find("button.day[data-date='2030-01-10']").Click();
        cut.Find("button.ok").Click();

        cut.WaitForAssertion(() => Assert.Equal(LocalToUtc(new DateTime(2030, 1, 10, 18, 45, 0)), SavedTarget()));
    }

    [Fact]
    public void Cancel_ClosesWithoutChangingTarget()
    {
        var cut = RenderWithStored(Iso(Now + TimeSpan.FromDays(2)));
        var text = cut.Find("#target-input").GetAttribute("value");
        cut.Find("#target-input").Focus();
        cut.Find("button.day[data-date='2030-01-20']").Click();

        cut.Find("button.cancel").Click();

        Assert.Empty(cut.FindAll(Dialog));
        Assert.Empty(JSInterop.Invocations["localStorage.setItem"]);
        Assert.Equal(text, cut.Find("#target-input").GetAttribute("value"));
        Assert.Equal("2", Tile(cut, "Days"));
    }

    [Fact]
    public void EscapeInsidePopup_ClosesWithoutChangingTarget()
    {
        var cut = RenderWithStored(null);
        cut.Find("#target-input").Focus();

        cut.Find(Dialog).KeyDown(new KeyboardEventArgs { Key = "Escape" });

        Assert.Empty(cut.FindAll(Dialog));
        Assert.Empty(JSInterop.Invocations["localStorage.setItem"]);
        Assert.Empty(cut.FindAll("[role=group]"));
    }

    [Fact]
    public void EscapeInField_ClosesPicker()
    {
        var cut = RenderWithStored(null);
        cut.Find("#target-input").Focus();

        cut.Find("#target-input").KeyDown(new KeyboardEventArgs { Key = "Escape" });

        Assert.Empty(cut.FindAll(Dialog));
    }

    [Fact]
    public async Task OutsideClick_ThroughJsCallback_ClosesPicker()
    {
        var cut = RenderWithStored(null);
        cut.Find("#target-input").Focus();

        await cut.InvokeAsync(() => cut.Instance.ClosePicker());

        Assert.Empty(cut.FindAll(Dialog));
        JSInterop.VerifyInvoke(DetachCall);
    }

    [Fact]
    public void FocusReturnAfterClose_DoesNotReopenPicker()
    {
        var cut = RenderWithStored(null);
        cut.Find("#target-input").Focus();
        cut.Find("button.cancel").Click();
        Assert.Empty(cut.FindAll(Dialog));
        JSInterop.VerifyFocusAsyncInvoke();

        cut.Find("#target-input").Focus(); // the browser's focus event from the returned focus

        Assert.Empty(cut.FindAll(Dialog));
    }

    [Fact]
    public void FocusReturnAfterOk_DoesNotReopenPicker()
    {
        var cut = RenderWithStored(null);
        cut.Find("#target-input").Focus();
        cut.Find("button.ok").Click();

        cut.Find("#target-input").Focus();

        Assert.Empty(cut.FindAll(Dialog));
    }

    [Fact]
    public void AfterFocusReturn_NextClickOrFocusOpensAgain()
    {
        var cut = RenderWithStored(null);
        cut.Find("#target-input").Focus();
        cut.Find("button.cancel").Click();
        cut.Find("#target-input").Focus();
        Assert.Empty(cut.FindAll(Dialog));

        cut.Find("#target-input").Click();

        Assert.Single(cut.FindAll(Dialog));
    }

    [Fact]
    public void Typing_WithPickerOpen_UpdatesTargetAndKeepsPickerOpen()
    {
        var cut = RenderWithStored(null);
        var expectedUtc = LocalToUtc(new DateTime(2030, 1, 3, 12, 0, 0));
        cut.Find("#target-input").Focus();

        cut.Find("#target-input").Change("03/01/2030 12:00");

        cut.WaitForAssertion(() => Assert.Equal(expectedUtc, SavedTarget()));
        Assert.Single(cut.FindAll(Dialog));
        Assert.NotEmpty(cut.FindAll("[role=group]"));
    }

    [Fact]
    public void Reopening_AfterTyping_StartsOnTypedDate()
    {
        var cut = RenderWithStored(null);
        cut.Find("#target-input").Change("03/01/2030 12:00");

        cut.Find("button.icon-button").Click();

        Assert.Equal("true", cut.Find("button.day[data-date='2030-01-03']").GetAttribute("aria-selected"));
    }

    [Fact]
    public void JsInteropFailures_DoNotBreakPage()
    {
        JSInterop.SetupVoid(AttachCall, _ => true).SetException(new JSException("boom"));
        var cut = RenderWithStored(null);

        cut.Find("#target-input").Focus();

        Assert.Single(cut.FindAll(Dialog));
        Assert.Contains("Pick a date and time", cut.Markup);
    }

    [Theory]
    [InlineData("nb-NO", "Dato og klokkeslett", "I morgen 09:00", "Neste mandag", "Nyttår", "Åpne kalender")]
    [InlineData("sv-SE", "Datum och tid", "Imorgon 09:00", "Nästa måndag", "Nyår", "Öppna kalender")]
    [InlineData("pl-PL", "Data i godzina", "Jutro 09:00", "Następny poniedziałek", "Nowy Rok", "Otwórz kalendarz")]
    public void Labels_AreLocalised(string culture, string label, string c1, string c2, string c3, string calendar)
    {
        UseCulture(culture);
        var cut = RenderWithStored(null);

        Assert.Equal(label, cut.Find("label[for=target-input]").TextContent.Trim());
        Assert.Equal([c1, c2, c3], cut.FindAll("button.chip").Select(b => b.TextContent.Trim()));
        Assert.Equal(calendar, cut.Find("button.icon-button").GetAttribute("aria-label"));
    }

    // Subscribed before Home renders, so it runs first on Changed and resets the thread culture to en-GB.
    // That proves Home formats with Prefs.Culture rather than relying on the ambient CurrentCulture.
    private void ResetAmbientCultureOnChange()
    {
        Services.GetRequiredService<Preferences>().Changed += () =>
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-GB");
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-GB");
        };
    }

    [Fact]
    public async Task ChangingLanguage_RelabelsTilesAndReformatsField()
    {
        var target = Now + new TimeSpan(2, 3, 4, 5);
        ResetAmbientCultureOnChange();
        var cut = RenderWithStored(Iso(target));
        var prefs = Services.GetRequiredService<Preferences>();
        var local = TimeZoneInfo.ConvertTime(target, TimeZoneInfo.Local);
        Assert.Equal(local.ToString("g", CultureInfo.GetCultureInfo("en-GB")), cut.Find("#target-input").GetAttribute("value"));

        await cut.InvokeAsync(() => prefs.SetLanguageAsync("nb-NO"));

        Assert.Equal("Nedtelling", cut.Find("h1").TextContent);
        Assert.Equal("2", Tile(cut, "Dager"));
        Assert.Equal("Sekunder", cut.Find("[role=group]:last-child .tile-label").TextContent);
        Assert.Equal("Dato og klokkeslett", cut.Find("label[for=target-input]").TextContent.Trim());
        Assert.Equal(local.ToString("g", CultureInfo.GetCultureInfo("nb-NO")), cut.Find("#target-input").GetAttribute("value"));
        Assert.Contains(local.ToString("f", CultureInfo.GetCultureInfo("nb-NO")), cut.Find(".target-local").TextContent);
        Assert.NotEqual(local.ToString("f", CultureInfo.GetCultureInfo("en-GB")), local.ToString("f", CultureInfo.GetCultureInfo("nb-NO")));
    }

    [Fact]
    public async Task ChangingToPolish_ReformatsLocalTargetLine()
    {
        var target = Now + new TimeSpan(2, 3, 4, 5);
        ResetAmbientCultureOnChange();
        var cut = RenderWithStored(Iso(target));
        var local = TimeZoneInfo.ConvertTime(target, TimeZoneInfo.Local);

        await cut.InvokeAsync(() => Services.GetRequiredService<Preferences>().SetLanguageAsync("pl-PL"));

        Assert.Contains(local.ToString("f", CultureInfo.GetCultureInfo("pl-PL")), cut.Find(".target-local").TextContent);
        Assert.NotEqual(local.ToString("f", CultureInfo.GetCultureInfo("en-GB")), local.ToString("f", CultureInfo.GetCultureInfo("pl-PL")));
    }

    [Fact]
    public async Task ChangingTheme_KeepsInvalidState_ButLanguageChangeClearsIt()
    {
        var cut = RenderWithStored(Iso(Now + TimeSpan.FromDays(2)));
        var prefs = Services.GetRequiredService<Preferences>();
        cut.Find("#target-input").Change("nope");

        await cut.InvokeAsync(() => prefs.SetThemeAsync(ThemeChoice.Dark));

        Assert.Equal("true", cut.Find("#target-input").GetAttribute("aria-invalid"));
        Assert.Equal("nope", cut.Find("#target-input").GetAttribute("value"));

        await cut.InvokeAsync(() => prefs.SetLanguageAsync("nb-NO"));

        Assert.Null(cut.Find("#target-input").GetAttribute("aria-invalid"));
        Assert.NotEqual("nope", cut.Find("#target-input").GetAttribute("value"));
    }

    [Fact]
    public async Task ChangingLanguage_WithoutTarget_KeepsInvalidStateAndRerendersMessageInNewLanguage()
    {
        var cut = RenderWithStored(null);
        cut.Find("#target-input").Change("nope");
        Assert.Equal("true", cut.Find("#target-input").GetAttribute("aria-invalid"));

        await cut.InvokeAsync(() => Services.GetRequiredService<Preferences>().SetLanguageAsync("nb-NO"));

        Assert.Equal("true", cut.Find("#target-input").GetAttribute("aria-invalid"));
        Assert.Equal("nope", cut.Find("#target-input").GetAttribute("value"));
        Assert.StartsWith("Skriv inn dato og klokkeslett", cut.Find("#target-help").TextContent);
    }

    [Fact]
    public async Task ChangingLanguage_ClearsInvalidStateAndKeepsTarget()
    {
        var cut = RenderWithStored(Iso(Now + TimeSpan.FromDays(2)));
        cut.Find("#target-input").Change("nope");
        Assert.Equal("true", cut.Find("#target-input").GetAttribute("aria-invalid"));

        await cut.InvokeAsync(() => Services.GetRequiredService<Preferences>().SetLanguageAsync("pl-PL"));

        Assert.Null(cut.Find("#target-input").GetAttribute("aria-invalid"));
        Assert.Equal("Odliczanie", cut.Find("h1").TextContent);
        Assert.Equal("2", Tile(cut, "Dni"));
    }

    [Fact]
    public async Task AfterSwitchingLanguage_TypedTextIsParsedWithNewCulture()
    {
        var cut = RenderWithStored(null);
        await cut.InvokeAsync(() => Services.GetRequiredService<Preferences>().SetLanguageAsync("pl-PL"));
        var expectedUtc = LocalToUtc(new DateTime(2030, 1, 3, 12, 0, 0));

        cut.Find("#target-input").Change("03.01.2030 12:00");

        cut.WaitForAssertion(() => Assert.Equal(expectedUtc, SavedTarget()));
    }

    [Fact]
    public void PastTarget_ShowsTimesUp()
    {
        var cut = RenderWithStored(Iso(Now - TimeSpan.FromHours(1)));

        Assert.Contains("Time's up", cut.Markup);
        Assert.Equal("0", Tile(cut, "Seconds"));
    }

    [Fact]
    public void Tick_UpdatesTilesEachSecond()
    {
        var cut = RenderWithStored(Iso(Now + TimeSpan.FromSeconds(10)));
        Assert.Equal("10", Tile(cut, "Seconds"));

        _time.Advance(TimeSpan.FromSeconds(3));

        cut.WaitForAssertion(() => Assert.Equal("7", Tile(cut, "Seconds")));
    }

    [Fact]
    public void Tick_ReachingTarget_ShowsTimesUp()
    {
        var cut = RenderWithStored(Iso(Now + TimeSpan.FromSeconds(2)));
        Assert.DoesNotContain("Time's up", cut.Markup);

        _time.Advance(TimeSpan.FromSeconds(2));

        cut.WaitForAssertion(() => Assert.Contains("Time's up", cut.Markup));
    }

    [Fact]
    public async Task Dispose_CompletesCleanlyAndTimerStopsFiring()
    {
        var cut = RenderWithStored(Iso(Now + TimeSpan.FromSeconds(10)));
        var renders = cut.RenderCount;

        await DisposeComponentsAsync();
        _time.Advance(TimeSpan.FromSeconds(3));

        Assert.Equal(renders, cut.RenderCount);
    }
}
