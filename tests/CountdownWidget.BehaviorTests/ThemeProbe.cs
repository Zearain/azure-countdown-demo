using Microsoft.Playwright;

namespace CountdownWidget.BehaviorTests;

/// <summary>
/// Resolves design tokens to the browser's computed rgb() strings. Custom properties are not resolved by
/// getComputedStyle (with light-dark() they come back as the raw declared text), so each token is applied
/// to a probe element through var() and read back as a computed background-color.
/// </summary>
internal static class ThemeProbe
{
    private const string ResolveScript = """
        names => names.map(n => {
            const probe = document.createElement('i');
            probe.style.backgroundColor = `var(${n})`;
            document.body.appendChild(probe);
            const colour = getComputedStyle(probe).backgroundColor;
            probe.remove();
            return colour;
        })
        """;

    public static Task<string[]> ResolveAsync(IPage page, params string[] tokens) =>
        page.EvaluateAsync<string[]>(ResolveScript, tokens);
}
