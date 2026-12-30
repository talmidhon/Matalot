using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Matalot;

/// <summary>המטלות נשמרות בקובץ אחד בתיקיית הנתונים. ביומן לא נכתב תוכן של מטלות.</summary>
public static class TaskStore
{
    private static string FilePath => Path.Combine(Settings.DataDir, "tasks.json");

    private static readonly TasksJson Json = new(new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    /// <summary>
    /// null: יש קובץ ואי אפשר לקרוא אותו, ולכן אסור לשמור עליו.
    /// problem: הקובץ היה פגום, ומה נפתח במקומו. null כשהכול תקין.
    /// </summary>
    public static Board? Load(out string? problem)
    {
        problem = null;
        try
        {
            if (!File.Exists(FilePath)) return new();
            var text = File.ReadAllText(FilePath);
            if (!text.TrimStart().StartsWith('['))
            {
                var current = Fix(JsonSerializer.Deserialize(text, Json.Board) ?? throw new JsonException());
                KeepDaily();
                return current;
            }
            // הקובץ של הגרסה הראשונה: רשימה בלבד. עותק נשמר בצד לפני שהמבנה משתנה
            var board = Fix(new() { Tasks = JsonSerializer.Deserialize(text, Json.ListTaskItem) ?? [] });
            File.Copy(FilePath, FilePath + ".v1", true);
            return board;
        }
        catch (JsonException ex)
        {
            AppInfo.Log.Write("קובץ המטלות פגום", ex);
            // הקובץ הפגום נשמר בצד, כדי שהשמירה הבאה לא תמחק אותו
            try { File.Copy(FilePath, $"{FilePath}.damaged-{DateTime.Now:yyyyMMdd-HHmmss}"); }
            catch (Exception copy) when (copy is IOException or UnauthorizedAccessException) { return null; }
            foreach (var (day, path) in DailyCopies())
            {
                if (Read(path) is not { } board) continue;
                problem = Say("main.recovered", ("date", Dates.Text(day)));
                return board;
            }
            problem = Say("main.damaged");
            return new();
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
        foreach (var project in board.Projects) { project.Links ??= []; project.Note ??= ""; project.LinkNotes ??= []; project.Notes = ProjectNote.Clean(project.Notes); if (string.IsNullOrWhiteSpace(project.Group)) project.Group = null; }
        // עד עכשיו הרשימות החוזרות הוצגו אחרי כל הפרויקטים. פעם אחת הן עוברות לשם גם בקובץ, כדי שהסדר שעל המסך לא ישתנה
        if (!board.OneList) (board.Projects, board.OneList) = ([.. board.Projects.OrderBy(p => p.Recurring)], true);
        return board;
    }

    public static bool Save(Board board)
    {
        if (!Write(FilePath, board)) return false;
        KeepDaily();
        return true;
    }

    // ---- עותק יומי. עם סיומת json, כדי שאפשר יהיה לבחור אותו גם בשחזור מקובץ

    private const string DailyName = "tasks-", DailyDate = "yyyy-MM-dd";
    private const int DailyCount = 7;

    /// <summary>העותקים היומיים, מהחדש לישן.</summary>
    public static List<(DateOnly Day, string Path)> DailyCopies()
    {
        List<(DateOnly Day, string Path)> copies = [];
        foreach (var path in Directory.GetFiles(Settings.DataDir, DailyName + "*.json"))
            if (DateOnly.TryParseExact(Path.GetFileNameWithoutExtension(path)[DailyName.Length..], DailyDate, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) copies.Add((day, path));
        return [.. copies.OrderByDescending(c => c.Day)];
    }

    /// <summary>
    /// עותק של הקובץ השמור, אחד לכל יום שבו השתמשו בתוכנה. נקרא רק כשהקובץ תקין.
    /// again: גם כשכבר יש עותק מהיום, כדי שבסגירה יישמר מה שנוסף מאז.
    /// </summary>
    public static void KeepDaily(bool again = false)
    {
        try
        {
            var path = Path.Combine(Settings.DataDir, DailyName + DateTime.Now.ToString(DailyDate, CultureInfo.InvariantCulture) + ".json");
            if (!File.Exists(FilePath) || !again && File.Exists(path)) return;
            File.Copy(FilePath, path + ".new", true);
            File.Move(path + ".new", path, true);
            foreach (var old in DailyCopies().Skip(DailyCount)) File.Delete(old.Path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppInfo.Log.Write($"העותק היומי לא נשמר: {ex.GetType().Name}"); }
    }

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
        // בהתאמת התבניות של Windows גם הקובץ עצמו מתאים ל-"tasks.json.*", ולכן מדלגים עליו במפורש
        var copies = Directory.GetFiles(Settings.DataDir, "tasks.json.*").Where(c => !Path.GetFileName(c).Equals("tasks.json", StringComparison.OrdinalIgnoreCase));
        foreach (var copy in copies.Concat(Directory.GetFiles(Settings.DataDir, DailyName + "*.json.new")).Concat(DailyCopies().Select(c => c.Path)))
        {
            // עותק אחד שתפוס לא משאיר את השאר
            try { File.Delete(copy); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppInfo.Log.Write($"מחיקת עותק ישן נכשלה: {ex.GetType().Name}"); }
        }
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
