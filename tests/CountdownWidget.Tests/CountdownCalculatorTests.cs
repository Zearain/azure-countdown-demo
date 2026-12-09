using CountdownWidget.Services;
using Microsoft.Extensions.Time.Testing;

namespace CountdownWidget.Tests;

public class CountdownCalculatorTests
{
    private static readonly DateTimeOffset Now = new(2030, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private static (CountdownCalculator Calculator, FakeTimeProvider Time) Create()
    {
        var time = new FakeTimeProvider(Now);
        return (new CountdownCalculator(time), time);
    }

    [Fact]
    public void Remaining_FutureTarget_ReturnsDifference()
    {
        var (calculator, _) = Create();

        var remaining = calculator.Remaining(Now.AddHours(2));

        Assert.Equal(TimeSpan.FromHours(2), remaining);
    }

    [Fact]
    public void Remaining_PastTarget_ReturnsZero()
    {
        var (calculator, _) = Create();

        var remaining = calculator.Remaining(Now.AddMinutes(-5));

        Assert.Equal(TimeSpan.Zero, remaining);
    }

    [Fact]
    public void Remaining_TargetIsExactlyNow_ReturnsZero()
    {
        var (calculator, _) = Create();

        var remaining = calculator.Remaining(Now);

        Assert.Equal(TimeSpan.Zero, remaining);
    }

    [Fact]
    public void Remaining_AdvancingTime_ShrinksRemaining()
    {
        var (calculator, time) = Create();
        var target = Now.AddMinutes(10);

        time.Advance(TimeSpan.FromMinutes(4));

        Assert.Equal(TimeSpan.FromMinutes(6), calculator.Remaining(target));
    }
}
