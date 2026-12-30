using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Storage.Streams;

namespace Matalot;

/// <summary>
/// האייקון של פרויקט: סמל מהרשימה ("glyph:") או תמונה קטנה ("png:") שנשמרת בתוך הנתונים,
/// ולכן נשארת גם כשהקובץ שממנו נלקחה זז, ונכללת בגיבוי.
/// </summary>
internal static class ProjectIcons
{
    private const uint Size = 64;
    private const string Symbol = "glyph:", Picture = "png:";

    public static readonly string[] Symbols =
    [
        "\uE80F", "\uE8B7", "\uE943", "\uE7F8", "\uE8EA", "\uE774", "\uE715", "\uE790",
        "\uE70F", "\uE82D", "\uE8A5", "\uE713", "\uEA18", "\uE787", "\uE716", "\uE821",
        "\uE719", "\uE7BF", "\uE734", "\uEB51", "\uE7C1", "\uE91B", "\uE90F", "\uE8FD",
    ];

    // תמונה שכבר נטענה מוצגת מיד. בלי זה האייקונים נעלמים לרגע כשהשורות בתפריט מחליפות מקום
    private static readonly Dictionary<string, BitmapImage> Loaded = [];

    public static string Of(string glyph) => Symbol + glyph;

    /// <summary>fallback: הסמל כשלא נבחר אייקון, או כשהשמור פגום.</summary>
    public static IconElement Show(string? icon, string fallback)
    {
        if (icon?.StartsWith(Picture, StringComparison.Ordinal) == true)
        {
            if (Loaded.TryGetValue(icon, out var ready)) return new ImageIcon { Source = ready };
            var data = new byte[icon.Length];
            if (Convert.TryFromBase64String(icon[Picture.Length..], data, out var length))
            {
                var source = new BitmapImage { DecodePixelType = DecodePixelType.Logical, DecodePixelWidth = 20 };
                _ = source.SetSourceAsync(new MemoryStream(data, 0, length).AsRandomAccessStream());
                Loaded[icon] = source;
                return new ImageIcon { Source = source };
            }
        }
        return new FontIcon { Glyph = icon?.StartsWith(Symbol, StringComparison.Ordinal) == true ? icon[Symbol.Length..] : fallback };
    }

    /// <summary>מתמונה, מקובץ ico, או האייקון של תוכנה. null: לא נקרא.</summary>
    public static async Task<string?> FromFileAsync(string path)
    {
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path);
            var program = Path.GetExtension(path).ToLowerInvariant() is ".exe" or ".lnk";
            using IRandomAccessStream input = program
                ? await file.GetThumbnailAsync(ThumbnailMode.SingleItem, Size, ThumbnailOptions.ResizeThumbnail)
                : await file.OpenReadAsync();
            var decoder = await BitmapDecoder.CreateAsync(input);
            // בקובץ ico יש כמה גדלים, ונלקח הגדול
            BitmapFrame frame = await decoder.GetFrameAsync(0);
            for (uint i = 1; i < decoder.FrameCount; i++)
                if (await decoder.GetFrameAsync(i) is var next && next.PixelWidth > frame.PixelWidth) frame = next;
            var scale = Math.Min(1.0, (double)Size / Math.Max(frame.PixelWidth, frame.PixelHeight));
            var (width, height) = ((uint)Math.Max(1, frame.PixelWidth * scale), (uint)Math.Max(1, frame.PixelHeight * scale));
            var pixels = await frame.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
                new BitmapTransform { ScaledWidth = width, ScaledHeight = height, InterpolationMode = BitmapInterpolationMode.Fant },
                ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
            using var output = new InMemoryRandomAccessStream();
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output);
            encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, width, height, 96, 96, pixels.DetachPixelData());
            await encoder.FlushAsync();
            var bytes = new byte[output.Size];
            output.Seek(0);
            await output.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
            return Picture + Convert.ToBase64String(bytes);
        }
        // קובץ שאינו תמונה מגיע כחריגה כללית של Windows
        catch (Exception ex)
        {
            AppInfo.Log.Write($"קריאת אייקון נכשלה: {ex.GetType().Name} {ex.HResult:X8}");
            return null;
        }
    }
}
