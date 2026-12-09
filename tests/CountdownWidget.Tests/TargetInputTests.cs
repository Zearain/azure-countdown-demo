using System.Globalization;
using CountdownWidget.Services;
using Microsoft.Extensions.Time.Testing;

namespace CountdownWidget.Tests;

public class TargetInputTests
{
    // 2026-12-24 is a Thursday. Fixed local noon, expressed as a UTC instant for whatever zone the host uses.
    private static readonly DateTime LocalNow = new(2026, 12, 24, 12, 0, 0);

    private static DateTimeOffset ToUtc(DateTime local) =>
        new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local)).ToUniversalTime();

    private static TargetInput At(DateTime local) => new(new FakeTimeProvider(ToUtc(local)));

    public static TheoryData<string> Cultures => ["en-GB", "nb-NO", "sv-SE", "pl-PL"];

    [Theory]
    [MemberData(nameof(Cultures))]
    public void FormatThenTryParse_RoundTrips(string name)
    {
        var culture = CultureInfo.GetCultureInfo(name);
        var sut = At(LocalNow);
        var utc = ToUtc(new DateTime(2026, 12, 24, 18, 30, 0));

        var text = sut.Format(utc, culture);

        Assert.True(sut.TryParse(text, culture, out var parsed));
        Assert.Equal(utc, parsed);
    }

    [Theory]
    [InlineData("en-GB", "24/12/2026 18:00")]
    [InlineData("nb-NO", "24.12.2026 18:00")]
    [InlineData("sv-SE", "2026-12-24 18:00")]
    [InlineData("pl-PL", "24.12.2026 18:00")]
    public void Format_UsesCultureShortDateTime(string name, string expected)
    {
        var culture = CultureInfo.GetCultureInfo(name);
        var sut = At(LocalNow);

        var text = sut.Format(ToUtc(new DateTime(2026, 12, 24, 18, 0, 0)), culture);

        Assert.Equal(expected, text);
    }

    [Theory]
    [InlineData("en-GB", "24/12/2026 18:00")]
    [InlineData("nb-NO", "24.12.2026 18:00")]
    [InlineData("sv-SE", "2026-12-24 18:00")]
    [InlineData("pl-PL", "24.12.2026 18:00")]
    public void TryParse_AcceptsTypicalCultureInput(string name, string text)
    {
        var sut = At(LocalNow);

        Assert.True(sut.TryParse(text, CultureInfo.GetCultureInfo(name), out var utc));
        Assert.Equal(ToUtc(new DateTime(2026, 12, 24, 18, 0, 0)), utc);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not a date")]
    [InlineData("32/13/2026 25:61")]
    [InlineData("01/01/0001 00:00")]
    [InlineData("31/12/9999 23:59")]
    public void TryParse_RejectsEmptyAndGarbage(string? text)
    {
        var sut = At(LocalNow);

        Assert.False(sut.TryParse(text, CultureInfo.GetCultureInfo("en-GB"), out _));
    }

    [Theory]
    [InlineData("en-GB", "24/12/2026")]
    [InlineData("nb-NO", "24.12.2026")]
    [InlineData("sv-SE", "2026-12-24")]
    [InlineData("pl-PL", "24.12.2026")]
    public void TryParse_DateOnly_MeansMidnightLocal(string name, string text)
    {
        Assert.True(At(LocalNow).TryParse(text, CultureInfo.GetCultureInfo(name), out var utc));
        Assert.Equal(ToUtc(new DateTime(2026, 12, 24, 0, 0, 0)), utc);
    }

    [Fact]
    public void TryParse_TimeOnly_MeansThatTimeOnTheCurrentDate()
    {
        // DateTime.TryParse takes "today" from the system clock, not the injected TimeProvider.
        Assert.True(At(LocalNow).TryParse("18:00", CultureInfo.GetCultureInfo("en-GB"), out var utc));
        var local = TimeZoneInfo.ConvertTime(utc, TimeZoneInfo.Local);
        Assert.Equal(new TimeSpan(18, 0, 0), local.TimeOfDay);
    }

    [Theory]
    [InlineData("en-GB")]
    [InlineData("nb-NO")]
    public void TryParse_AmbiguousDate_IsReadDayFirst(string name)
    {
        Assert.True(At(LocalNow).TryParse("1/2/2026", CultureInfo.GetCultureInfo(name), out var utc));
        Assert.Equal(ToUtc(new DateTime(2026, 2, 1, 0, 0, 0)), utc);
    }

    [Fact]
    public void TryParse_TwoDigitYear_IsAccepted()
    {
        Assert.True(At(LocalNow).TryParse("24/12/26 18:00", CultureInfo.GetCultureInfo("en-GB"), out var utc));
        Assert.Equal(ToUtc(new DateTime(2026, 12, 24, 18, 0, 0)), utc);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("5")]
    [InlineData("12")]
    [InlineData("2026")]
    [InlineData("Dec")]
    public void TryParse_BareSingleToken_IsRejected(string text)
    {
        Assert.False(At(LocalNow).TryParse(text, CultureInfo.GetCultureInfo("en-GB"), out _));
    }

    [Fact]
    public void QuickTargets_Tomorrow_RollsOverYearEnd()
    {
        var q = At(new DateTime(2026, 12, 31, 15, 0, 0)).QuickTargets();

        Assert.Equal(ToUtc(new DateTime(2027, 1, 1, 9, 0, 0)), q.Tomorrow);
        Assert.Equal(ToUtc(new DateTime(2027, 1, 1, 0, 0, 0)), q.NewYear);
    }

    [Fact]
    public void QuickTargets_Tomorrow_RollsOverMonthEnd()
    {
        var q = At(new DateTime(2027, 1, 31, 15, 0, 0)).QuickTargets();

        Assert.Equal(ToUtc(new DateTime(2027, 2, 1, 9, 0, 0)), q.Tomorrow);
    }

    [Fact]
    public void QuickTargets_FromThursday()
    {
        var q = At(LocalNow).QuickTargets();

        Assert.Equal(ToUtc(new DateTime(2026, 12, 25, 9, 0, 0)), q.Tomorrow);
        Assert.Equal(ToUtc(new DateTime(2026, 12, 28, 9, 0, 0)), q.NextMonday);
        Assert.Equal(ToUtc(new DateTime(2027, 1, 1, 0, 0, 0)), q.NewYear);
    }

    [Fact]
    public void QuickTargets_OnMonday_NextMondayIsTheFollowingWeek()
    {
        var q = At(new DateTime(2026, 12, 21, 8, 0, 0)).QuickTargets();

        Assert.Equal(ToUtc(new DateTime(2026, 12, 28, 9, 0, 0)), q.NextMonday);
    }

    [Fact]
    public void QuickTargets_OnNewYearsDay_NewYearIsNextYear()
    {
        var q = At(new DateTime(2027, 1, 1, 0, 0, 0)).QuickTargets();

        Assert.Equal(ToUtc(new DateTime(2028, 1, 1, 0, 0, 0)), q.NewYear);
    }

    [Fact]
    public void TryCombine_CombinesLocalDateAndTimeToUtc()
    {
        Assert.True(At(LocalNow).TryCombine(new DateOnly(2027, 3, 5), new TimeOnly(18, 45), out var utc));
        Assert.Equal(ToUtc(new DateTime(2027, 3, 5, 18, 45, 0)), utc);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1899)]
    [InlineData(9001)]
    [InlineData(9999)]
    public void TryCombine_RejectsYearOutOfRange(int year)
    {
        Assert.False(At(LocalNow).TryCombine(new DateOnly(year, 6, 1), new TimeOnly(12, 0), out _));
    }

    [Fact]
    public void DefaultTimeFor_UsesLocalTimeOfDayWithoutSeconds()
    {
        var current = ToUtc(new DateTime(2026, 12, 24, 18, 45, 30));

        Assert.Equal(new TimeOnly(18, 45), At(LocalNow).DefaultTimeFor(current));
    }

    [Fact]
    public void DefaultTimeFor_WithoutTarget_Is0900()
    {
        Assert.Equal(new TimeOnly(9, 0), At(LocalNow).DefaultTimeFor(null));
    }

    [Theory]
    [InlineData(DayOfWeek.Monday)]
    [InlineData(DayOfWeek.Sunday)]
    public void MonthGrid_Has42ConsecutiveDatesStartingOnFirstDay(DayOfWeek firstDay)
    {
        var grid = TargetInput.MonthGrid(2026, 12, firstDay);

        Assert.Equal(42, grid.Count);
        Assert.Equal(firstDay, grid[0].DayOfWeek);
        for (var i = 1; i < grid.Count; i++)
        {
            Assert.Equal(grid[i - 1].AddDays(1), grid[i]);
        }

        Assert.Contains(new DateOnly(2026, 12, 1), grid);
        Assert.Contains(new DateOnly(2026, 12, 31), grid);
    }

    [Theory]
    [InlineData(2026, 12, DayOfWeek.Monday, 2026, 11, 30)]
    [InlineData(2026, 12, DayOfWeek.Sunday, 2026, 11, 29)]
    public void MonthGrid_StartsOnFirstDayOnOrBeforeThe1st(int y, int m, DayOfWeek firstDay, int ey, int em, int ed)
    {
        Assert.Equal(new DateOnly(ey, em, ed), TargetInput.MonthGrid(y, m, firstDay)[0]);
    }

    [Fact]
    public void MonthGrid_WhenThe1stIsFirstDay_StartsOnThe1st()
    {
        // 2026-06-01 is a Monday.
        Assert.Equal(new DateOnly(2026, 6, 1), TargetInput.MonthGrid(2026, 6, DayOfWeek.Monday)[0]);
    }
}
