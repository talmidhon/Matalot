using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Matalot;

/// <summary>
/// אייקונים לקישורים. של אתר: נלקח מהאתר עצמו, בלי שירות באמצע, ונשמר בתיקיית הנתונים.
/// שם הקובץ לא מגלה את שם האתר. ביומן לא נכתבות כתובות.
/// </summary>
internal static class Icons
{
    private const int MaxBytes = 512 * 1024;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    // אתר שלא ענה לא נשאל שוב עד ההפעלה הבאה
    private static readonly Dictionary<string, Task<byte[]?>> Asked = [];

    private static string FileOf(Uri site) => Path.Combine(Settings.DataDir, "icons",
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(site.Authority.ToLowerInvariant()))));

    public static Task<byte[]?> ForSiteAsync(Uri site)
    {
        var file = FileOf(site);
        if (!Asked.TryGetValue(file, out var icon)) Asked[file] = icon = LoadAsync(site, file);
        return icon;
    }

    /// <summary>פרויקט שננעל: האייקונים של האתרים שבו נמחקים.</summary>
    public static void Forget(IEnumerable<string> links)
    {
        foreach (var link in links)
        {
            if (!Uri.TryCreate(link, UriKind.Absolute, out var site) || site.IsFile) continue;
            var file = FileOf(site);
            Asked.Remove(file);
            try { File.Delete(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static async Task<byte[]?> LoadAsync(Uri site, string file)
    {
        try
        {
            if (File.Exists(file)) return await File.ReadAllBytesAsync(file);
            var icon = Picture(await GetAsync(new Uri(site, "/favicon.ico"))) ?? await FromPageAsync(site);
            // נשכח בזמן ההורדה: לא נשמר
            if (icon is null || !Asked.ContainsKey(file)) return null;
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await File.WriteAllBytesAsync(file, icon);
            return icon;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>אתר בלי favicon.ico מציין את האייקון בתוך הדף.</summary>
    private static async Task<byte[]?> FromPageAsync(Uri site)
    {
        if (await GetAsync(site) is not { } page) return null;
        foreach (Match tag in Regex.Matches(Encoding.UTF8.GetString(page), "<link\\b[^>]*>", RegexOptions.IgnoreCase))
        {
            if (!Regex.IsMatch(tag.Value, "\\brel\\s*=\\s*[\"']?[^\"'>]*icon", RegexOptions.IgnoreCase)) continue;
            var href = Regex.Match(tag.Value, "\\bhref\\s*=\\s*[\"']?([^\"'\\s>]+)", RegexOptions.IgnoreCase);
            if (href.Success && Uri.TryCreate(site, System.Net.WebUtility.HtmlDecode(href.Groups[1].Value), out var address)
                && Picture(await GetAsync(address)) is { } icon) return icon;
        }
        return null;
    }

    /// <summary>null: אין תשובה תקינה. מדף ארוך נקראת רק ההתחלה.</summary>
    private static async Task<byte[]?> GetAsync(Uri address)
    {
        if (address.Scheme != Uri.UriSchemeHttp && address.Scheme != Uri.UriSchemeHttps) return null;
        try
        {
            using var limit = new CancellationTokenSource(Http.Timeout);
            using var response = await Http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            if (!response.IsSuccessStatusCode) return null;
            await using var body = await response.Content.ReadAsStreamAsync(limit.Token);
            var buffer = new byte[MaxBytes];
            var length = await body.ReadAtLeastAsync(buffer, MaxBytes, false, limit.Token);
            return buffer[..length];
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException) { return null; }
    }

    /// <summary>רק תמונה ממש (ico, png, gif, jpg), ולא דף שגיאה שחזר במקומה.</summary>
    private static byte[]? Picture(byte[]? data) => data is { Length: > 8 and < MaxBytes } &&
        (data is [0, 0, 1, 0, ..] or [0x89, 0x50, 0x4E, 0x47, ..] or [0x47, 0x49, 0x46, ..] or [0xFF, 0xD8, 0xFF, ..]) ? data : null;

    /// <summary>האייקון של התוכנה שפותחת קישור כמו mailto: קובץ ההפעלה, ובתוכנה מהחנות תמונה. null: לא ידוע.</summary>
    public static string? ProgramFor(string scheme, bool dark)
    {
        // "איך לפתוח" אינו התוכנה של הקישור
        if (Ask(2, scheme) is { } program && File.Exists(program) && !Path.GetFileName(program).Equals("OpenWith.exe", StringComparison.OrdinalIgnoreCase))
            return program;
        // לתוכנה מהחנות אין נתיב להפעלה, אלא הפניה לתמונה
        if (Ask(23, scheme) is not { } reference || !reference.StartsWith('@')) return null;
        var file = new char[1024];
        if (SHLoadIndirectString(reference, file, file.Length, 0) != 0) return null;
        var picture = new string(file, 0, Array.IndexOf(file, '\0'));
        // לתוכנה מהחנות יש גרסה לרקע בהיר ולרקע כהה. בלעדיה אייקון לבן נעלם על רקע בהיר
        var fitted = $"{Path.ChangeExtension(picture, null)}.targetsize-32_altform-{(dark ? "" : "light")}unplated.png";
        return File.Exists(fitted) ? fitted : File.Exists(picture) ? picture : null;
    }

    public static string? NameFor(string scheme) => Ask(4, scheme);

    /// <summary>מה ש-Windows יודע על סוג קישור: 2 קובץ הפעלה, 4 שם התוכנה, 23 אייקון.</summary>
    private static string? Ask(int what, string scheme)
    {
        const int protocol = 0x1000;
        var answer = new char[1024];
        var length = answer.Length;
        return AssocQueryString(protocol, what, scheme, null, answer, ref length) == 0 && length > 1 ? new string(answer, 0, length - 1) : null;
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, EntryPoint = "AssocQueryStringW")]
    private static extern int AssocQueryString(int flags, int what, string association, string? extra, [Out] char[] result, ref int length);

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int SHLoadIndirectString(string source, [Out] char[] result, int length, nint reserved);
}
