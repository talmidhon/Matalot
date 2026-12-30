using System.Globalization;

namespace Matalot;

/// <summary>תאריכים לתצוגה, בלוח שנבחר בהגדרות. בקבצים נשמר תמיד תאריך לועזי.</summary>
internal static class Dates
{
    private static readonly CultureInfo Hebrew = Create(new HebrewCalendar()), General = Create(new GregorianCalendar());

    private static CultureInfo Create(Calendar calendar)
    {
        var culture = new CultureInfo("he-IL");
        culture.DateTimeFormat.Calendar = calendar;
        return culture;
    }

    public static bool Gregorian { get; set; }
    public static DateOnly Today => DateOnly.FromDateTime(DateTime.Now);

    public static string Text(DateOnly day) => Format(day, "d MMMM yyyy");
    public static string WithWeekday(DateOnly day) => Format(day, "dddd, d MMMM yyyy");

    /// <summary>ליד מטלה: "מחר" או "יום שלישי" כשזה קרוב, ואחרת התאריך. השנה רק כשהיא לא הנוכחית.</summary>
    public static string Near(DateOnly day) => (day.DayNumber - Today.DayNumber) switch
    {
        0 => Say("date.today"),
        1 => Say("date.tomorrow"),
        -1 => Say("date.yesterday"),
        // באותו יום בשבוע הבא השם כבר לא חד-משמעי
        > 1 and < 7 => Format(day, "dddd"),
        _ => Format(day, Say(Year(day) == Year(Today) ? "date.format" : "date.format.year")),
    };

    private static CultureInfo Culture => Gregorian ? General : Hebrew;
    private static string Format(DateOnly day, string format) => day.ToDateTime(TimeOnly.MinValue).ToString(format, Culture);
    private static int Year(DateOnly day) => Culture.DateTimeFormat.Calendar.GetYear(day.ToDateTime(TimeOnly.MinValue));
}
