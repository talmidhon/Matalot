using System.Text.Json;
using System.Text.Json.Serialization;

namespace Matalot;

/// <summary>קריאה וכתיבת ההגדרות. כל תוכנה מוסיפה שדות ב-AppSettings.</summary>
public static class Settings
{
    public static string DataDir
    {
        get
        {
#if DEBUG
            // עותק בדיקה לא נוגע בהגדרות האמיתיות. לא קיים בגרסה שמופצת.
            if (Environment.GetEnvironmentVariable("KIT_TEST_DATA") is { Length: > 0 } test) return Directory.CreateDirectory(test).FullName;
#endif
            return Directory.CreateDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Matalot")).FullName;
        }
    }

    private static string FilePath => Path.Combine(DataDir, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath)) return JsonSerializer.Deserialize(File.ReadAllText(FilePath), SettingsJson.Default.AppSettings) ?? new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            AppInfo.Log.Write("קריאת ההגדרות נכשלה", ex);
            // הקובץ הפגום נשמר בצד, כדי שהשמירה הבאה לא תמחק אותו
            try { File.Copy(FilePath, FilePath + ".damaged", true); } catch (Exception copy) when (copy is IOException or UnauthorizedAccessException) { }
        }
        return new();
    }

    /// <summary>כותב לקובץ זמני ומחליף, כדי שתקלה באמצע לא תפגע בקובץ הקיים.</summary>
    public static bool Save(AppSettings settings)
    {
        try
        {
            File.WriteAllText(FilePath + ".new", JsonSerializer.Serialize(settings, SettingsJson.Default.AppSettings));
            File.Move(FilePath + ".new", FilePath, true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppInfo.Log.Write("שמירת ההגדרות נכשלה", ex);
            return false;
        }
    }
}

/// <summary>בלי reflection, כדי שיעבוד גם אם מפעילים את כיווץ התוכנה.</summary>
[JsonSerializable(typeof(AppSettings))]
[JsonSourceGenerationOptions(WriteIndented = true)]
internal sealed partial class SettingsJson : JsonSerializerContext;
