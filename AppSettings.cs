using Microsoft.UI.Xaml;

namespace Matalot;

/// <summary>מה שנשמר בין הפעלות.</summary>
public sealed class AppSettings
{
    public ElementTheme Theme { get; set; }
    public bool PaneClosed { get; set; }
    /// <summary>המשתמש הקטין את החלון, ולכן הוא לא נפתח מוגדל.</summary>
    public bool Windowed { get; set; }
    public bool AutoUpdate { get; set; }
    public bool Beta { get; set; }
    public string? AutoTried { get; set; }
    public DateTimeOffset? DebugUntil { get; set; }
}
