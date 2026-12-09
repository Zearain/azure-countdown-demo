using System.Globalization;

namespace CountdownWidget.Services;

/// <summary>Text, date and quick-pick conversions for the target input. Stored values are UTC; users see local time.</summary>
public class TargetInput(TimeProvider timeProvider)
{
    private static readonly TimeSpan DefaultTime = TimeSpan.FromHours(9);

    // Sane range for a countdown target; also keeps the UTC conversion away from the DateTime limits.
    private const int MinYear = 1900;
    private const int MaxYear = 9000;

    public string Format(DateTimeOffset utc, CultureInfo culture) =>
        TimeZoneInfo.ConvertTime(utc, TimeZoneInfo.Local).ToString("g", culture);

    public bool TryParse(string? text, CultureInfo culture, out DateTimeOffset utc)
    {
        if (DateTime.TryParse(text, culture, DateTimeStyles.None, out var local))
        {
            return TryToUtc(local, out utc);
        }

        utc = default;
        return false;
    }

    /// <summary>Combines a local date and time of day into a UTC instant. False when out of the sane range.</summary>
    public bool TryCombine(DateOnly date, TimeOnly time, out DateTimeOffset utc) =>
        TryToUtc(date.ToDateTime(time), out utc);

    /// <summary>Local time of day (seconds dropped) of the current target, or 09:00 when there is none.</summary>
    public TimeOnly DefaultTimeFor(DateTimeOffset? current) =>
        current is { } c
            ? new TimeOnly(TimeZoneInfo.ConvertTime(c, TimeZoneInfo.Local).Hour, TimeZoneInfo.ConvertTime(c, TimeZoneInfo.Local).Minute)
            : TimeOnly.FromTimeSpan(DefaultTime);

    /// <summary>Six weeks (42 days) starting on the <paramref name="firstDay"/> on or before the 1st of the month.</summary>
    public static IReadOnlyList<DateOnly> MonthGrid(int year, int month, DayOfWeek firstDay)
    {
        var first = new DateOnly(year, month, 1);
        var offset = ((int)first.DayOfWeek - (int)firstDay + 7) % 7;
        var start = first.AddDays(-offset);
        return Enumerable.Range(0, 42).Select(start.AddDays).ToList();
    }

    public (DateTimeOffset Tomorrow, DateTimeOffset NextMonday, DateTimeOffset NewYear) QuickTargets()
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), TimeZoneInfo.Local).DateTime);
        var daysToMonday = ((int)DayOfWeek.Monday - (int)today.DayOfWeek + 7) % 7;
        if (daysToMonday == 0)
        {
            daysToMonday = 7;
        }

        return (
            ToUtc(today.AddDays(1).ToDateTime(TimeOnly.FromTimeSpan(DefaultTime))),
            ToUtc(today.AddDays(daysToMonday).ToDateTime(TimeOnly.FromTimeSpan(DefaultTime))),
            ToUtc(new DateTime(today.Year + 1, 1, 1)));
    }

    /// <summary>False when the year is outside the sane range or the local time cannot be represented as UTC.</summary>
    private static bool TryToUtc(DateTime local, out DateTimeOffset utc)
    {
        if (local.Year is < MinYear or > MaxYear)
        {
            utc = default;
            return false;
        }

        try
        {
            utc = ToUtc(local);
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            utc = default;
            return false;
        }
    }

    private static DateTimeOffset ToUtc(DateTime local) =>
        new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local)).ToUniversalTime();
}
