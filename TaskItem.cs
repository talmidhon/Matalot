using System.ComponentModel;
using System.Text.Json.Serialization;
using Microsoft.UI.Xaml;
using Windows.UI.Text;

namespace Matalot;

/// <summary>מטלה אחת. מה שלא נשמר בקובץ משמש רק את המסך.</summary>
public sealed partial class TaskItem : INotifyPropertyChanged
{
    private string _title = "", _note = "", _tag = "";
    private bool _done;
    private DateOnly? _due;

    /// <summary>לזיהוי המטלה בשינוי שמגיע מבחוץ.</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get => _title; set { _title = value ?? ""; Changed(); } }
    public string Note { get => _note; set { _note = value ?? ""; Changed(); } }
    /// <summary>ריק: בלי תגית.</summary>
    public string Tag { get => _tag; set { _tag = value ?? ""; Changed(); } }
    public bool Done { get => _done; set { _done = value; Changed(); } }
    public DateTimeOffset? DoneAt { get; set; }
    /// <summary>null: בלי תאריך. נשמר תמיד לועזי, למשל 2027-01-05.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateOnly? Due { get => _due; set { _due = value; Changed(); } }
    /// <summary>null: לא שייכת לפרויקט.</summary>
    public string? ProjectId { get; set; }

    /// <summary>השורה הראשונה של ההערה, מתחת לשם. בארכיון וב"היום": שם הפרויקט.</summary>
    [JsonIgnore] public string Detail => Where.Length > 0 || InToday ? Where : Note.Split('\r', '\n').FirstOrDefault(l => l.Trim().Length > 0) ?? "";
    [JsonIgnore] public string Where { get; set; } = "";
    /// <summary>מוצגת בדף "היום".</summary>
    [JsonIgnore] public bool InToday { get; set; }
    [JsonIgnore] public Visibility DetailPart => Detail.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    [JsonIgnore] public Visibility TagPart => Tag.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    // כשהמטלה הושלמה התאריך כבר לא אומר דבר, ובדף "היום" המילה "היום" כבר בכותרת
    [JsonIgnore] public string DueText => Due is { } day && !Done && !(InToday && day == Dates.Today) ? Dates.Near(day) : "";
    [JsonIgnore] public Visibility DuePart => DueText.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    [JsonIgnore] public TextDecorations Lines => Done ? TextDecorations.Strikethrough : TextDecorations.None;
    [JsonIgnore] public double Fade => Done ? 0.55 : 1;

    public event PropertyChangedEventHandler? PropertyChanged;
    // שם ריק: כל השדות, כולל אלה שנגזרים מהם
    public void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(""));
}

/// <summary>חלק של הרשימה, עם כותרת. בדף "היום" יש שניים.</summary>
public sealed partial class Section(string name) : System.Collections.ObjectModel.ObservableCollection<TaskItem>
{
    public string Name { get; } = name;
    public Visibility HeaderPart => Name.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
}

public sealed class Project
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    /// <summary>רשימה חוזרת: מה שסומן נשאר בה עד איפוס, ולא עובר לארכיון.</summary>
    public bool Recurring { get; set; }
    public string Note { get; set; } = "";
    /// <summary>קבצים, תיקיות וכתובות אתר. נשמר רק המיקום.</summary>
    public List<string> Links { get; set; } = [];
    /// <summary>ההערה של כל קישור שיש לו, לפי הקישור.</summary>
    public Dictionary<string, string> LinkNotes { get; set; } = [];
    /// <summary>הערות עם שם, לפי הסדר שבו הן מוצגות.</summary>
    public List<ProjectNote> Notes { get; set; } = [];
    /// <summary>null: האייקון הרגיל. ראו ProjectIcons.</summary>
    public string? Icon { get; set; }
    /// <summary>תמונה שמוצגת ליד ההערה. נשמר רק המיקום.</summary>
    public string? Picture { get; set; }
    public LockInfo? Lock { get; set; }
    /// <summary>בארכיון: לא בתפריט הצד, וכל מה שבו נשמר.</summary>
    public bool Archived { get; set; }
    /// <summary>שם הקבוצה בתפריט הצד. null: בלי קבוצה.</summary>
    public string? Group { get; set; }

    /// <summary>מה שהושלם נשאר ברשימה. בנעול: כדי שלא יעבור לארכיון שפתוח לכל.</summary>
    [JsonIgnore] public bool KeepsDone => Recurring || Lock is not null;
}

/// <summary>הערה עם שם בפרויקט.</summary>
public sealed class ProjectNote
{
    private string _name = "", _text = "";
    public string Name { get => _name; set => _name = value ?? ""; }
    public string Text { get => _text; set => _text = value ?? ""; }

    /// <summary>בלי שם מוצגת השורה הראשונה שלה.</summary>
    [JsonIgnore] public string Title => new[] { Name }.Concat(Text.Split('\r', '\n')).Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? Say("note");
    [JsonIgnore] public bool IsEmpty => string.IsNullOrWhiteSpace(Name) && string.IsNullOrWhiteSpace(Text);

    /// <summary>הערה ריקה לא נשמרת. היא יכולה להישאר בקובץ אם התוכנה נסגרה בזמן שרוקנו אותה.</summary>
    public static List<ProjectNote> Clean(List<ProjectNote>? notes) => notes is null ? [] : [.. notes.Where(n => n is { IsEmpty: false })];
}

/// <summary>כל מה שנשמר: הפרויקטים והמטלות, לפי הסדר שבו הם מוצגים.</summary>
public sealed class Board
{
    public List<Project> Projects { get; set; } = [];
    public List<TaskItem> Tasks { get; set; } = [];
    /// <summary>false: קובץ מלפני שהרשימות החוזרות עברו לשבת בין הפרויקטים. ראו TaskStore.Fix.</summary>
    public bool OneList { get; set; }
}
