using System.Globalization;
using Microsoft.JSInterop;

namespace CountdownWidget.Services;

public enum ThemeChoice { System, Light, Dark }

/// <summary>
/// The user's language and theme choice. Persists to localStorage and applies the effective culture
/// (process-wide) and the theme (<c>data-theme</c> on &lt;html&gt;). Language <c>null</c> means Auto.
/// </summary>
public sealed class Preferences(IJSRuntime js)
{
    private const string LanguageKey = "countdown.language";
    private const string ThemeKey = "countdown.theme";
    private static readonly string[] SupportedLanguages = ["en-GB", "nb-NO", "sv-SE", "pl-PL"];

    // Captured once, before any override is applied, so a repeated InitializeAsync cannot mistake an overridden culture for the system's.
    private readonly CultureInfo _systemCulture = CultureResolver.Resolve(CultureInfo.CurrentCulture);

    public string? LanguageChoice { get; private set; }

    public ThemeChoice ThemeChoice { get; private set; }

    private CultureInfo? _culture;
    private Texts? _texts;

    // Before InitializeAsync (and after Auto) these follow the system culture.
    public CultureInfo Culture { get => _culture ?? _systemCulture; private set => _culture = value; }

    public Texts Texts { get => _texts ??= Texts.For(Culture); private set => _texts = value; }

    public event Action? Changed;

    public async Task InitializeAsync()
    {
        var language = await LoadAsync(LanguageKey);
        LanguageChoice = SupportedLanguages.Contains(language) ? language : null;
        var theme = await LoadAsync(ThemeKey);
        ThemeChoice = theme switch { "light" => ThemeChoice.Light, "dark" => ThemeChoice.Dark, _ => ThemeChoice.System }; // same lowercase values theme-init.js reads before first paint

        ApplyCulture();
        await SetLangAttributeAsync();
        await ApplyThemeAsync();
    }

    public async Task SetLanguageAsync(string? choice)
    {
        if (choice is not null && !SupportedLanguages.Contains(choice))
        {
            return;
        }

        LanguageChoice = choice;
        await SaveAsync(LanguageKey, choice);
        ApplyCulture();
        await SetLangAttributeAsync();
        Changed?.Invoke();
    }

    public async Task SetThemeAsync(ThemeChoice choice)
    {
        ThemeChoice = choice;
        await SaveAsync(ThemeKey, choice == ThemeChoice.System ? null : choice.ToString().ToLowerInvariant());
        await ApplyThemeAsync();
        Changed?.Invoke();
    }

    private async Task<string?> LoadAsync(string key)
    {
        try
        {
            return await js.InvokeAsync<string?>("localStorage.getItem", key);
        }
        catch (JSException)
        {
            return null; // localStorage blocked
        }
    }

    private async Task SaveAsync(string key, string? value)
    {
        try
        {
            if (value is null)
            {
                await js.InvokeVoidAsync("localStorage.removeItem", key);
            }
            else
            {
                await js.InvokeVoidAsync("localStorage.setItem", key, value);
            }
        }
        catch (JSException)
        {
            // localStorage blocked: the choice still applies, it just won't survive a reload.
        }
    }

    // Only DefaultThreadCurrent(UI)Culture is process-wide. The CurrentCulture/CurrentUICulture assignments are
    // async-local: they are undone when an awaited caller returns, but synchronous Changed subscribers see them
    // during Changed.Invoke(). Components must still format with Culture/Texts, not CurrentCulture.
    private void ApplyCulture()
    {
        Culture = LanguageChoice is null ? _systemCulture : CultureInfo.GetCultureInfo(LanguageChoice);
        Texts = Texts.For(Culture);
        CultureInfo.DefaultThreadCurrentCulture = Culture;
        CultureInfo.DefaultThreadCurrentUICulture = Culture;
        CultureInfo.CurrentCulture = Culture;
        CultureInfo.CurrentUICulture = Culture;
    }

    private async Task SetLangAttributeAsync()
    {
        try
        {
            await js.InvokeVoidAsync("document.documentElement.setAttribute", "lang", Culture.TwoLetterISOLanguageName);
        }
        catch (JSException)
        {
            // Page language is a nicety; ignore if unavailable.
        }
    }

    private async Task ApplyThemeAsync()
    {
        try
        {
            if (ThemeChoice == ThemeChoice.System)
            {
                await js.InvokeVoidAsync("document.documentElement.removeAttribute", "data-theme");
            }
            else
            {
                await js.InvokeVoidAsync("document.documentElement.setAttribute", "data-theme", ThemeChoice.ToString().ToLowerInvariant());
            }
        }
        catch (JSException)
        {
            // Theme is cosmetic; ignore if unavailable.
        }
    }
}
