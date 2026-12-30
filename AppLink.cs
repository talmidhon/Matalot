using System.IO.Pipes;
using System.Runtime.InteropServices;

namespace Matalot;

/// <summary>
/// קישור שפותח את התוכנה על פרויקט: matalot://project/מזהה. הסוג נרשם ב-Windows בהתקנה.
/// כשהתוכנה כבר פתוחה, ההפעלה הנוספת מעבירה אליה את הקישור ונסגרת.
/// </summary>
internal static class AppLink
{
    private const string Start = "matalot://project/";

    public static string For(Project project) => Start + Uri.EscapeDataString(project.Id);

    /// <summary>המזהה שבקישור. null: לא קישור לפרויקט.</summary>
    public static string? ProjectId(string link) => link.StartsWith(Start, StringComparison.OrdinalIgnoreCase) ? Uri.UnescapeDataString(link[Start.Length..]).TrimEnd('/') : null;

    /// <summary>הקישור שהתוכנה הופעלה איתו, או ריק.</summary>
    public static string Given => Environment.GetCommandLineArgs().Skip(1).FirstOrDefault(a => ProjectId(a) is not null) ?? "";

    // ---- בין שתי הפעלות של אותו משתמש

    private static string _pipe = "";
    public static void Use(string instance) => _pipe = $"{instance.Replace('\\', '.')}.{System.Diagnostics.Process.GetCurrentProcess().SessionId}";

    /// <summary>שולח לתוכנה שכבר פתוחה. ריק: רק להביא את החלון קדימה.</summary>
    public static void Send(string link)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", _pipe, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(3000);
            // רק מי שהמשתמש הפעיל עכשיו רשאי להעביר לתוכנה אחרת את הזכות לעלות קדימה
            AllowSetForegroundWindow(-1);
            using var writer = new StreamWriter(pipe);
            writer.WriteLine(link);
        }
        // התוכנה נסגרת בדיוק עכשיו
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException) { }
    }

    /// <summary>got נקרא מתהליכון אחר.</summary>
    public static async void Listen(Action<string> got)
    {
        while (true)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(_pipe, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync().ConfigureAwait(false);
                using var reader = new StreamReader(pipe);
                using var limit = new CancellationTokenSource(3000);
                got(await reader.ReadLineAsync(limit.Token).ConfigureAwait(false) ?? "");
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or UnauthorizedAccessException)
            {
                AppInfo.Log.Write($"קבלת קישור נכשלה: {ex.GetType().Name}");
                await Task.Delay(1000).ConfigureAwait(false);
            }
        }
    }

    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int process);
}
