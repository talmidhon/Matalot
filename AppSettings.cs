using Microsoft.UI.Xaml;

namespace Matalot;

/// <summary>מה שנשמר בין הפעלות.</summary>
public sealed class AppSettings
{
    public ElementTheme Theme { get; set; }
    /// <summary>תאריכים לועזיים. אחרת עבריים.</summary>
    public bool Gregorian { get; set; }
    public bool PaneClosed { get; set; }
    /// <summary>הרשימה שהתוכנה נפתחת עליה: מזהה של פרויקט, או Today. ריק: המטלות הכלליות.</summary>
    public string LastList { get; set; } = "";
    public const string Today = "*today";
    /// <summary>פרטי הפרויקט שליד הרשימה סגורים.</summary>
    public bool DetailsClosed { get; set; }
    /// <summary>בלי מספר המטלות בתפריט הצד.</summary>
    public bool HideCounts { get; set; }
    /// <summary>שמות הקבוצות שסגורות בתפריט הצד.</summary>
    public List<string> ClosedGroups { get; set; } = [];
    /// <summary>המשתמש הקטין את החלון, ולכן הוא לא נפתח מוגדל.</summary>
    public bool Windowed { get; set; }
    public bool AutoUpdate { get; set; }
    public bool Beta { get; set; }
    public string? AutoTried { get; set; }
    public DateTimeOffset? DebugUntil { get; set; }
}
