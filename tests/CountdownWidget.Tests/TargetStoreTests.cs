using System.Globalization;
using Bunit;
using CountdownWidget.Services;

namespace CountdownWidget.Tests;

public class TargetStoreTests : IDisposable
{
    private const string Key = "countdown.target";
    private readonly BunitContext _ctx = new();

    public void Dispose() => _ctx.Dispose();

    private TargetStore Create() => new(_ctx.JSInterop.JSRuntime);

    [Fact]
    public async Task LoadAsync_MissingKey_ReturnsNull()
    {
        _ctx.JSInterop.Setup<string?>("localStorage.getItem", Key).SetResult(null);

        Assert.Null(await Create().LoadAsync());
    }

    [Fact]
    public async Task LoadAsync_GarbageValue_ReturnsNull()
    {
        _ctx.JSInterop.Setup<string?>("localStorage.getItem", Key).SetResult("not a date");

        Assert.Null(await Create().LoadAsync());
    }

    [Fact]
    public async Task LoadAsync_OffsetLessValue_IsTreatedAsUtcUnderNonInvariantCulture()
    {
        var original = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("nb-NO");
        try
        {
            _ctx.JSInterop.Setup<string?>("localStorage.getItem", Key).SetResult("2030-06-01T12:30:00");

            var loaded = await Create().LoadAsync();

            Assert.Equal(new DateTimeOffset(2030, 6, 1, 12, 30, 0, TimeSpan.Zero), loaded);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public async Task SaveAsync_WritesUtcIso8601String()
    {
        _ctx.JSInterop.SetupVoid("localStorage.setItem", _ => true).SetVoidResult();
        var local = new DateTimeOffset(2030, 6, 1, 14, 30, 0, TimeSpan.FromHours(2));

        await Create().SaveAsync(local);

        var invocation = Assert.Single(_ctx.JSInterop.Invocations["localStorage.setItem"]);
        Assert.Equal(Key, invocation.Arguments[0]);
        Assert.Equal("2030-06-01T12:30:00.0000000+00:00", invocation.Arguments[1]);
    }

    [Fact]
    public async Task SaveThenLoad_RoundTripsSameInstant()
    {
        var target = new DateTimeOffset(2030, 6, 1, 14, 30, 0, TimeSpan.FromHours(2));
        _ctx.JSInterop.SetupVoid("localStorage.setItem", _ => true).SetVoidResult();
        var store = Create();

        await store.SaveAsync(target);
        var stored = (string?)_ctx.JSInterop.Invocations["localStorage.setItem"].Single().Arguments[1];
        _ctx.JSInterop.Setup<string?>("localStorage.getItem", Key).SetResult(stored);

        var loaded = await store.LoadAsync();

        Assert.Equal(target, loaded);
        Assert.Equal(TimeSpan.Zero, loaded!.Value.Offset);
    }
}
