using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Matalot;

/// <summary>המטלות נשמרות בקובץ אחד בתיקיית הנתונים. ביומן לא נכתב תוכן של מטלות.</summary>
public static class TaskStore
{
    private static string FilePath => Path.Combine(Settings.DataDir, "tasks.json");

    private static readonly TasksJson Json = new(new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    /// <summary>null: יש קובץ ואי אפשר לקרוא אותו, ולכן אסור לשמור עליו.</summary>
    public static Board? Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new();
            var text = File.ReadAllText(FilePath);
            if (!text.TrimStart().StartsWith('[')) return Fix(JsonSerializer.Deserialize(text, Json.Board));
            // הקובץ של הגרסה הראשונה: רשימה בלבד. עותק נשמר בצד לפני שהמבנה משתנה
            var board = Fix(new() { Tasks = JsonSerializer.Deserialize(text, Json.ListTaskItem) ?? [] });
            File.Copy(FilePath, FilePath + ".v1", true);
            return board;
        }
        catch (JsonException ex)
        {
            AppInfo.Log.Write("קובץ המטלות פגום", ex);
            // הקובץ הפגום נשמר בצד, כדי שהשמירה הבאה לא תמחק אותו
            try { File.Copy(FilePath, $"{FilePath}.damaged-{DateTime.Now:yyyyMMdd-HHmmss}"); return new(); }
            catch (Exception copy) when (copy is IOException or UnauthorizedAccessException) { return null; }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppInfo.Log.Write("קריאת המטלות נכשלה", ex);
            return null;
        }
    }

    private static Board Fix(Board? board)
    {
        board ??= new();
        board.Projects ??= [];
        board.Tasks ??= [];
        foreach (var project in board.Projects) { project.Links ??= []; project.Note ??= ""; project.LinkNotes ??= []; }
        return board;
    }

    public static bool Save(Board board) => Write(FilePath, board);

    /// <summary>כותב לקובץ זמני ומחליף, כדי שתקלה באמצע לא תפגע בקובץ הקיים.</summary>
    public static bool Write(string path, Board board)
    {
        try
        {
            File.WriteAllText(path + ".new", JsonSerializer.Serialize(board, Json.Board));
            File.Move(path + ".new", path, true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // ביומן לא נכתב הנתיב
            AppInfo.Log.Write($"שמירת המטלות נכשלה: {ex.GetType().Name}");
            return false;
        }
    }

    /// <summary>קובץ גיבוי. null: לא נקרא, או שאינו גיבוי של התוכנה. קובץ אחר לא ימחק את הנתונים.</summary>
    public static Board? Read(string path)
    {
        try
        {
            var text = File.ReadAllText(path);
            using var json = JsonDocument.Parse(text);
            if (json.RootElement.ValueKind != JsonValueKind.Object || !json.RootElement.TryGetProperty("Tasks", out _) || !json.RootElement.TryGetProperty("Projects", out _)) return null;
            return Fix(JsonSerializer.Deserialize(text, Json.Board));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            AppInfo.Log.Write($"קריאת הגיבוי נכשלה: {ex.GetType().Name}");
            return null;
        }
    }

    /// <summary>עותקים ישנים שהתוכנה יצרה. נמחקים כשנועלים, כי התוכן בהם גלוי.</summary>
    public static void DeleteCopies()
    {
        try
        {
            // בהתאמת התבניות של Windows גם הקובץ עצמו מתאים ל-"tasks.json.*", ולכן מדלגים עליו במפורש
            foreach (var copy in Directory.GetFiles(Settings.DataDir, "tasks.json.*"))
                if (!Path.GetFileName(copy).Equals("tasks.json", StringComparison.OrdinalIgnoreCase)) File.Delete(copy);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppInfo.Log.Write("מחיקת עותקים ישנים נכשלה", ex); }
    }

    public static byte[] Pack(LockedContent content) => JsonSerializer.SerializeToUtf8Bytes(content, Json.LockedContent);
    public static LockedContent Unpack(byte[] data) => JsonSerializer.Deserialize(data, Json.LockedContent) ?? new();

    public static void KeepCurrent()
    {
        try { if (File.Exists(FilePath)) File.Copy(FilePath, FilePath + ".before-restore", true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppInfo.Log.Write("העתקת הנתונים לפני שחזור נכשלה", ex); }
    }
}

[JsonSerializable(typeof(Board))]
[JsonSerializable(typeof(LockedContent))]
[JsonSerializable(typeof(List<TaskItem>))]
internal sealed partial class TasksJson : JsonSerializerContext;
