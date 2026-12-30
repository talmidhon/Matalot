using System.Globalization;

namespace Matalot;

/// <summary>תאריך עברי לתצוגה. בקבצים נשמר תמיד תאריך לועזי.</summary>
internal static class HebrewDate
{
    private static readonly CultureInfo Hebrew = Create();

    private static CultureInfo Create()
    {
        var culture = new CultureInfo("he-IL");
        culture.DateTimeFormat.Calendar = new HebrewCalendar();
        return culture;
    }

    public static string Text(DateOnly day) => day.ToDateTime(TimeOnly.MinValue).ToString("d MMMM yyyy", Hebrew);
    public static string WithWeekday(DateOnly day) => day.ToDateTime(TimeOnly.MinValue).ToString("dddd, d MMMM yyyy", Hebrew);
}
