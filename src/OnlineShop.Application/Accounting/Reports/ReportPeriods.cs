using System.Globalization;

namespace OnlineShop.Application.Accounting;

/// <summary>
/// Days and months of reports in the reader's calendar: Persian (Solar Hijri) for fa, Gregorian for the others, so a
/// Persian shop's "Azar" is one row. Labels use Latin digits (spreadsheets sort them).
/// </summary>
public static class ReportPeriods
{
    private static readonly PersianCalendar Persian = new();

    /// <summary>Persian pages group and label periods by Solar Hijri months; every other language by Gregorian ones.</summary>
    public static bool UsesPersianCalendar(string? locale) => string.Equals(locale, "fa", StringComparison.OrdinalIgnoreCase);

    /// <summary>The first day of the month that holds <paramref name="day"/>.</summary>
    public static DateOnly MonthStart(DateOnly day, string? locale)
    {
        if (!UsesPersianCalendar(locale))
            return new DateOnly(day.Year, day.Month, 1);
        var date = day.ToDateTime(TimeOnly.MinValue);
        return DateOnly.FromDateTime(Persian.ToDateTime(Persian.GetYear(date), Persian.GetMonth(date), 1, 0, 0, 0, 0));
    }

    /// <summary>The first and last day of the row that holds <paramref name="day"/>.</summary>
    public static (DateOnly Start, DateOnly End) Bucket(DateOnly day, string? locale, ReportGrouping grouping)
    {
        if (grouping == ReportGrouping.Day)
            return (day, day);
        var start = MonthStart(day, locale);
        var next = UsesPersianCalendar(locale)
            ? DateOnly.FromDateTime(Persian.AddMonths(start.ToDateTime(TimeOnly.MinValue), 1))
            : start.AddMonths(1);
        return (start, next.AddDays(-1));
    }

    /// <summary>A day as the reader writes it: 1405/09/24 (fa) or 2026-12-15.</summary>
    public static string DayLabel(DateOnly day, string? locale)
    {
        if (!UsesPersianCalendar(locale))
            return day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var date = day.ToDateTime(TimeOnly.MinValue);
        return string.Create(CultureInfo.InvariantCulture, $"{Persian.GetYear(date)}/{Persian.GetMonth(date):00}/{Persian.GetDayOfMonth(date):00}");
    }

    /// <summary>A row's label: its day, or its month (1405/09, 2026-12).</summary>
    public static string Label(DateOnly start, string? locale, ReportGrouping grouping)
    {
        if (grouping == ReportGrouping.Day)
            return DayLabel(start, locale);
        if (!UsesPersianCalendar(locale))
            return start.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        var date = start.ToDateTime(TimeOnly.MinValue);
        return string.Create(CultureInfo.InvariantCulture, $"{Persian.GetYear(date)}/{Persian.GetMonth(date):00}");
    }
}
