using System.Globalization;
using Bunit;
using CountdownWidget.Services;
using Microsoft.JSInterop;

namespace CountdownWidget.Tests;

// These tests mutate the process-wide culture, so they share a non-parallel collection with HomeTests
// and restore the original values in Dispose.
[Collection("Culture")]
public class PreferencesTests : BunitContext
{
    private const string LangKey = "countdown.language";
    private const string ThemeKey = "countdown.theme";
    private const string SetAttr = "document.documentElement.setAttribute";
    private const string RemoveAttr = "document.documentElement.removeAttribute";

    private readonly CultureInfo _originalCulture = CultureInfo.CurrentCulture;
    private readonly CultureInfo _originalUiCulture = CultureInfo.CurrentUICulture;
    private readonly CultureInfo? _originalDefaultCulture = CultureInfo.DefaultThreadCurrentCulture;
    private readonly CultureInfo? _originalDefaultUiCulture = CultureInfo.DefaultThreadCurrentUICulture;

    public PreferencesTests()
    {
        UseSystemCulture("en-GB");
        JSInterop.SetupVoid("localStorage.setItem", _ => true).SetVoidResult();
        JSInterop.SetupVoid("localStorage.removeItem", _ => true).SetVoidResult();
        JSInterop.SetupVoid(SetAttr, _ => true).SetVoidResult();
        JSInterop.SetupVoid(RemoveAttr, _ => true).SetVoidResult();
        Stored(LangKey, null);
        Stored(ThemeKey, null);
    }

    protected override void Dispose(bool disposing)
    {
        CultureInfo.CurrentCulture = _originalCulture;
        CultureInfo.CurrentUICulture = _originalUiCulture;
        CultureInfo.DefaultThreadCurrentCulture = _originalDefaultCulture;
        CultureInfo.DefaultThreadCurrentUICulture = _originalDefaultUiCulture;
        base.Dispose(disposing);
    }

    private static void UseSystemCulture(string name)
    {
        var culture = CultureInfo.GetCultureInfo(name);
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
    }

    private void Stored(string key, string? value) => JSInterop.Setup<string?>("localStorage.getItem", key).SetResult(value);

    private async Task<Preferences> InitializedAsync()
    {
        var sut = new Preferences(JSInterop.JSRuntime);
        await sut.InitializeAsync();
        return sut;
    }

    private string? LastLang() =>
        JSInterop.Invocations[SetAttr].Where(i => (string?)i.Arguments[0] == "lang").Select(i => (string?)i.Arguments[1]).LastOrDefault();

    [Fact]
    public async Task Initialize_EmptyStorage_DefaultsToAutoSystemAndSystemCulture()
    {
        var sut = await InitializedAsync();

        Assert.Null(sut.LanguageChoice);
        Assert.Equal(ThemeChoice.System, sut.ThemeChoice);
        Assert.Equal("en-GB", sut.Culture.Name);
        Assert.Same(Texts.English, sut.Texts);
        Assert.Equal("en", LastLang());
        Assert.Contains(JSInterop.Invocations, i => i.Identifier == RemoveAttr && (string?)i.Arguments[0] == "data-theme");
    }

    [Theory]
    [InlineData("nb-NO", "nb")]
    [InlineData("pl-PL", "pl")]
    public async Task Initialize_StoredLanguage_IsApplied(string stored, string lang)
    {
        Stored(LangKey, stored);

        var sut = await InitializedAsync();

        Assert.Equal(stored, sut.LanguageChoice);
        Assert.Equal(stored, sut.Culture.Name);
        Assert.Equal(stored, CultureInfo.DefaultThreadCurrentUICulture!.Name);
        Assert.Equal(stored, CultureInfo.DefaultThreadCurrentCulture!.Name);
        Assert.Equal(lang, LastLang());
    }

    [Theory]
    [InlineData("dark", ThemeChoice.Dark)]
    [InlineData("light", ThemeChoice.Light)]
    public async Task Initialize_StoredTheme_IsApplied(string stored, ThemeChoice expected)
    {
        Stored(ThemeKey, stored);

        var sut = await InitializedAsync();

        Assert.Equal(expected, sut.ThemeChoice);
        Assert.Contains(JSInterop.Invocations, i => i.Identifier == SetAttr && (string?)i.Arguments[0] == "data-theme"
            && (string?)i.Arguments[1] == expected.ToString().ToLowerInvariant());
    }

    [Theory]
    [InlineData("de-DE", "banana")]
    [InlineData("", "")]
    [InlineData("en-us", "3")]
    public async Task Initialize_GarbageStoredValues_AreIgnored(string language, string theme)
    {
        Stored(LangKey, language);
        Stored(ThemeKey, theme);

        var sut = await InitializedAsync();

        Assert.Null(sut.LanguageChoice);
        Assert.Equal(ThemeChoice.System, sut.ThemeChoice);
        Assert.Equal("en-GB", sut.Culture.Name);
    }

    [Theory]
    [InlineData("de-DE", "en-GB")]
    [InlineData("nb-NO", "nb-NO")]
    [InlineData("pl-PL", "pl-PL")]
    [InlineData("sv-FI", "sv-SE")]
    public async Task Auto_ResolvesFromSystemCulture(string system, string expected)
    {
        UseSystemCulture(system);

        var sut = await InitializedAsync();

        Assert.Null(sut.LanguageChoice);
        Assert.Equal(expected, sut.Culture.Name);
        Assert.Equal(expected, CultureInfo.DefaultThreadCurrentUICulture!.Name);
    }

    [Fact]
    public async Task Initialize_CalledTwice_AutoStillFollowsTheOriginalSystemCulture()
    {
        UseSystemCulture("sv-SE");
        Stored(LangKey, "pl-PL");
        var sut = await InitializedAsync();
        Assert.Equal("pl-PL", sut.Culture.Name);

        Stored(LangKey, null);
        await sut.InitializeAsync();

        Assert.Null(sut.LanguageChoice);
        Assert.Equal("sv-SE", sut.Culture.Name);
    }

    [Fact]
    public async Task Initialize_BlockedStorage_DoesNotThrowAndUsesDefaults()
    {
        JSInterop.Setup<string?>("localStorage.getItem", LangKey).SetException(new JSException("SecurityError"));
        JSInterop.Setup<string?>("localStorage.getItem", ThemeKey).SetException(new JSException("SecurityError"));

        var sut = await InitializedAsync();

        Assert.Null(sut.LanguageChoice);
        Assert.Equal(ThemeChoice.System, sut.ThemeChoice);
        Assert.Equal("en-GB", sut.Culture.Name);
    }

    [Fact]
    public async Task SetLanguage_SavesAppliesCultureSetsLangAndRaisesChanged()
    {
        var sut = await InitializedAsync();
        var raised = 0;
        List<string> seen = [];
        sut.Changed += () =>
        {
            raised++;
            seen = [CultureInfo.CurrentCulture.Name, CultureInfo.CurrentUICulture.Name];
        };

        await sut.SetLanguageAsync("nb-NO");

        Assert.Equal("nb-NO", sut.LanguageChoice);
        Assert.Equal("nb-NO", sut.Culture.Name);
        Assert.Same(Texts.Norwegian, sut.Texts);
        Assert.Equal("nb-NO", CultureInfo.DefaultThreadCurrentCulture!.Name);
        Assert.Equal("nb-NO", CultureInfo.DefaultThreadCurrentUICulture!.Name);
        Assert.Equal(["nb-NO", "nb-NO"], seen); // CurrentCulture/CurrentUICulture as seen by Changed subscribers
        Assert.Equal("nb", LastLang());
        Assert.Equal([LangKey, "nb-NO"], JSInterop.Invocations["localStorage.setItem"].Single().Arguments);
        Assert.Equal(1, raised);
    }

    [Fact]
    public async Task SetLanguage_Null_RemovesOverrideAndReturnsToSystemCulture()
    {
        UseSystemCulture("sv-SE");
        Stored(LangKey, "pl-PL");
        var sut = await InitializedAsync();
        Assert.Equal("pl-PL", sut.Culture.Name);
        var raised = 0;
        sut.Changed += () => raised++;

        await sut.SetLanguageAsync(null);

        Assert.Null(sut.LanguageChoice);
        Assert.Equal("sv-SE", sut.Culture.Name);
        Assert.Equal("sv-SE", CultureInfo.DefaultThreadCurrentUICulture!.Name);
        Assert.Equal("sv", LastLang());
        Assert.Equal(LangKey, JSInterop.Invocations["localStorage.removeItem"].Single().Arguments[0]);
        Assert.Equal(1, raised);
    }

    [Fact]
    public async Task SetLanguage_Unknown_IsIgnored()
    {
        var sut = await InitializedAsync();
        var raised = 0;
        sut.Changed += () => raised++;

        await sut.SetLanguageAsync("de-DE");

        Assert.Null(sut.LanguageChoice);
        Assert.Equal("en-GB", sut.Culture.Name);
        Assert.Empty(JSInterop.Invocations["localStorage.setItem"]);
        Assert.Equal(0, raised);
    }

    [Fact]
    public async Task SetLanguage_BlockedStorage_StillChangesInMemory()
    {
        JSInterop.SetupVoid("localStorage.setItem", _ => true).SetException(new JSException("QuotaExceeded"));
        JSInterop.SetupVoid("localStorage.removeItem", _ => true).SetException(new JSException("SecurityError"));
        var sut = await InitializedAsync();
        var raised = 0;
        sut.Changed += () => raised++;

        await sut.SetLanguageAsync("pl-PL");
        Assert.Equal("pl-PL", sut.Culture.Name);
        Assert.Equal("pl-PL", CultureInfo.DefaultThreadCurrentCulture!.Name);

        await sut.SetLanguageAsync(null);
        Assert.Equal("en-GB", sut.Culture.Name);
        Assert.Equal(2, raised);
    }

    [Fact]
    public async Task SetLanguage_WhenLangAttributeFails_DoesNotThrow()
    {
        var sut = await InitializedAsync();
        JSInterop.SetupVoid(SetAttr, _ => true).SetException(new JSException("nope"));

        await sut.SetLanguageAsync("sv-SE");

        Assert.Equal("sv-SE", sut.Culture.Name);
    }

    [Theory]
    [InlineData(ThemeChoice.Dark, "dark")]
    [InlineData(ThemeChoice.Light, "light")]
    public async Task SetTheme_SavesAndSetsDataTheme(ThemeChoice choice, string value)
    {
        var sut = await InitializedAsync();
        var raised = 0;
        sut.Changed += () => raised++;

        await sut.SetThemeAsync(choice);

        Assert.Equal(choice, sut.ThemeChoice);
        Assert.Equal([ThemeKey, value], JSInterop.Invocations["localStorage.setItem"].Single().Arguments);
        Assert.Equal(["data-theme", value], JSInterop.Invocations[SetAttr].Last(i => (string?)i.Arguments[0] == "data-theme").Arguments);
        Assert.Equal(1, raised);
    }

    [Fact]
    public async Task SetTheme_System_RemovesSavedValueAndDataTheme()
    {
        Stored(ThemeKey, "dark");
        var sut = await InitializedAsync();
        var removes = JSInterop.Invocations[RemoveAttr].Count;

        await sut.SetThemeAsync(ThemeChoice.System);

        Assert.Equal(ThemeChoice.System, sut.ThemeChoice);
        Assert.Equal(ThemeKey, JSInterop.Invocations["localStorage.removeItem"].Single().Arguments[0]);
        Assert.Equal(removes + 1, JSInterop.Invocations[RemoveAttr].Count);
    }

    [Fact]
    public async Task SetTheme_BlockedStorage_StillChangesInMemory()
    {
        JSInterop.SetupVoid("localStorage.setItem", _ => true).SetException(new JSException("SecurityError"));
        JSInterop.SetupVoid(SetAttr, _ => true).SetException(new JSException("SecurityError"));
        var sut = await InitializedAsync();

        await sut.SetThemeAsync(ThemeChoice.Dark);

        Assert.Equal(ThemeChoice.Dark, sut.ThemeChoice);
    }
}
