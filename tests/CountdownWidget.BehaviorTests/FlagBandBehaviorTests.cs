using Microsoft.Playwright;

namespace CountdownWidget.BehaviorTests;

[Collection(AppCollection.Name)]
public sealed class FlagBandBehaviorTests(AppFixture app)
{
    private const string BandScript = """
        () => {
            const band = document.querySelector('.flag-band');
            const r = band.getBoundingClientRect();
            const spans = [...band.querySelectorAll(':scope > span')];
            return {
                count: document.querySelectorAll('.flag-band').length,
                spans: spans.length,
                first: getComputedStyle(spans[0]).backgroundColor,
                ariaHidden: band.getAttribute('aria-hidden'),
                x: r.x, y: r.y, width: r.width, height: r.height,
            };
        }
        """;

    private sealed record Band(int Count, int Spans, string First, string AriaHidden, double X, double Y, double Width, double Height);

    private static async Task<Band> ReadAsync(IPage page)
    {
        var json = await page.EvaluateAsync<System.Text.Json.JsonElement>(BandScript);
        return new Band(
            json.GetProperty("count").GetInt32(),
            json.GetProperty("spans").GetInt32(),
            json.GetProperty("first").GetString()!,
            json.GetProperty("ariaHidden").GetString()!,
            json.GetProperty("x").GetDouble(),
            json.GetProperty("y").GetDouble(),
            json.GetProperty("width").GetDouble(),
            json.GetProperty("height").GetDouble());
    }

    [Fact]
    public async Task GivenAppNeverBoots_WhenPageIsFirstPainted_ThenFlagBandIsAlreadyAtTheTop()
    {
        await using var context = await app.NewContextAsync();
        var page = await context.NewPageAsync();
        await page.RouteAsync("**/_framework/blazor.webassembly*.js", route => route.AbortAsync());

        await page.GotoAsync(app.BaseUrl, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Assertions.Expect(page.Locator(".loading-progress")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Textbox)).ToHaveCountAsync(0);

        var band = await ReadAsync(page);
        Assert.Equal(1, band.Count);
        Assert.Equal(4, band.Spans);
        Assert.Equal("true", band.AriaHidden);
        Assert.Equal("rgb(252, 244, 52)", band.First);
        Assert.Equal(0, band.X);
        Assert.Equal(0, band.Y);
        Assert.Equal(24, band.Height);
    }

    [Fact]
    public async Task GivenAppBoots_WhenBandIsCompared_ThenSingleBandAtTheSameRectAsBeforeBoot()
    {
        await using var blockedContext = await app.NewContextAsync();
        var blocked = await blockedContext.NewPageAsync();
        await blocked.RouteAsync("**/_framework/blazor.webassembly*.js", route => route.AbortAsync());
        await blocked.GotoAsync(app.BaseUrl, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Assertions.Expect(blocked.Locator(".loading-progress")).ToBeVisibleAsync();
        var before = await ReadAsync(blocked);

        await using var bootedContext = await app.NewContextAsync();
        var booted = await bootedContext.NewPageAsync();
        await booted.GotoAsync(app.BaseUrl);
        await Assertions.Expect(booted.GetByRole(AriaRole.Textbox)).ToBeVisibleAsync();
        var after = await ReadAsync(booted);

        Assert.Equal(1, after.Count);
        Assert.Equal(4, after.Spans);
        Assert.Equal(before, after);
        Assert.Equal((0, 0, 24), (after.X, after.Y, after.Height));
    }
}
