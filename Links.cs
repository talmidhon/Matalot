using System.Text.RegularExpressions;
using Windows.ApplicationModel.DataTransfer;

namespace Matalot;

/// <summary>השמות של קישורים, לתצוגה ולחיפוש.</summary>
internal static class Links
{
    /// <summary>כתובת אתר או קישור לתוכנה, כמו mailto. null: נתיב של קובץ או תיקייה.</summary>
    public static Uri? Site(string text) => Uri.TryCreate(text, UriKind.Absolute, out var uri) && !uri.IsFile ? uri : null;

    /// <summary>באתר: השם והנתיב. בקישור לתוכנה: סוף הנתיב בעברית קריאה, ובלעדיו או במזהה סתום שם התוכנה.</summary>
    public static string SiteName(Uri site)
    {
        if (site.Scheme != Uri.UriSchemeHttp && site.Scheme != Uri.UriSchemeHttps)
        {
            var end = site.OriginalString.Contains("://") ? Readable(site.AbsolutePath.TrimEnd('/').Split('/')[^1]) : "";
            // מזהה של שיחה לא אומר כלום למי שקורא, ולכן מוצג שם התוכנה
            if (end.Length > 0 && !Regex.IsMatch(end, "[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}", RegexOptions.IgnoreCase)) return end;
            return site.OriginalString.Contains("://") && Icons.NameFor(site.Scheme) is { } program ? program : site.OriginalString;
        }
        var host = site.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? site.Host[4..] : site.Host;
        return host + Uri.UnescapeDataString(site.AbsolutePath).TrimEnd('/');
    }

    public static string Readable(string part) => Uri.UnescapeDataString(part.Replace('+', ' '));

    /// <summary>הפרויקט שהקישור פותח. null: קישור אחר, או פרויקט שנמחק.</summary>
    public static Project? Project(Board board, string path) => AppLink.ProjectId(path) is { } id ? board.Projects.FirstOrDefault(p => p.Id == id) : null;

    /// <summary>השם שמוצג: השורה הראשונה של השם שנכתב לו, ובלעדיו הפרויקט, האתר או שם הקובץ.</summary>
    public static string Name(Board board, string path, string? note)
    {
        if (!string.IsNullOrEmpty(note)) return note.Split('\n', '\r')[0];
        if (AppLink.ProjectId(path) is not null) return Project(board, path)?.Name ?? Say("project");
        if (Site(path) is { } site) return SiteName(site);
        return Path.GetFileName(Path.TrimEndingDirectorySeparator(path)) is { Length: > 0 } last ? last : path;
    }

    public static void Copy(string link)
    {
        var data = new DataPackage();
        data.SetText(link);
        try { Clipboard.SetContent(data); Clipboard.Flush(); }
        // הלוח תפוס על ידי תוכנה אחרת
        catch (System.Runtime.InteropServices.COMException ex) { AppInfo.Log.Write($"העתקת הקישור נכשלה: {ex.HResult:X8}"); }
    }
}
