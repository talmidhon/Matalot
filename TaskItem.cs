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

    /// <summary>לזיהוי המטלה בשינוי שמגיע מבחוץ.</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get => _title; set { _title = value ?? ""; Changed(); } }
    public string Note { get => _note; set { _note = value ?? ""; Changed(); } }
    /// <summary>ריק: בלי תגית.</summary>
    public string Tag { get => _tag; set { _tag = value ?? ""; Changed(); } }
    public bool Done { get => _done; set { _done = value; Changed(); } }
    public DateTimeOffset? DoneAt { get; set; }
    /// <summary>null: לא שייכת לפרויקט.</summary>
    public string? ProjectId { get; set; }

    /// <summary>השורה הראשונה של ההערה, מתחת לשם. בארכיון: שם הפרויקט.</summary>
    [JsonIgnore] public string Detail => Where.Length > 0 ? Where : Note.Split('\r', '\n').FirstOrDefault(l => l.Trim().Length > 0) ?? "";
    [JsonIgnore] public string Where { get; set; } = "";
    [JsonIgnore] public Visibility DetailPart => Detail.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    [JsonIgnore] public Visibility TagPart => Tag.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    [JsonIgnore] public TextDecorations Lines => Done ? TextDecorations.Strikethrough : TextDecorations.None;
    [JsonIgnore] public double Fade => Done ? 0.55 : 1;

    public event PropertyChangedEventHandler? PropertyChanged;
    // שם ריק: כל השדות, כולל אלה שנגזרים מהם
    public void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(""));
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

/// <summary>כל מה שנשמר: הפרויקטים והמטלות, לפי הסדר שבו הם מוצגים.</summary>
public sealed class Board
{
    public List<Project> Projects { get; set; } = [];
    public List<TaskItem> Tasks { get; set; } = [];
    /// <summary>false: קובץ מלפני שהרשימות החוזרות עברו לשבת בין הפרויקטים. ראו TaskStore.Fix.</summary>
    public bool OneList { get; set; }
}
