using System.Security.Cryptography;

namespace Matalot;

/// <summary>מה שנשמר על פרויקט נעול. התוכן שלו מוצפן ב-AES-256-GCM, במפתח שנגזר מהסיסמה.</summary>
public sealed class LockInfo
{
    public string Salt { get; set; } = "";
    public string Iv { get; set; } = "";
    public string Tag { get; set; } = "";
    public string Data { get; set; } = "";
    /// <summary>אותו מפתח, נעול בחתימה של Windows Hello. null: נפתח רק בסיסמה.</summary>
    public HelloWrap? Hello { get; set; }
}

public sealed class HelloWrap
{
    public string Challenge { get; set; } = "";
    public string Iv { get; set; } = "";
    public string Tag { get; set; } = "";
    public string Key { get; set; } = "";
}

/// <summary>התוכן שמוצפן.</summary>
public sealed class LockedContent
{
    public string Note { get; set; } = "";
    public List<string> Links { get; set; } = [];
    public Dictionary<string, string> LinkNotes { get; set; } = [];
    public List<ProjectNote> Notes { get; set; } = [];
    public string? Picture { get; set; }
    public List<TaskItem> Tasks { get; set; } = [];
}

internal static class Cipher
{
    public const int MinPassword = 4;
    private static readonly byte[] Context = "matalot/lock/v1"u8.ToArray();

    public static string NewSalt() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));

    /// <summary>איטי בכוונה, כדי שניחוש סיסמאות יהיה יקר. להריץ ברקע.</summary>
    public static byte[] Derive(string password, string salt) =>
        Rfc2898DeriveBytes.Pbkdf2(password.Normalize(), Convert.FromBase64String(salt), 600_000, HashAlgorithmName.SHA256, 32);

    public static (string Iv, string Tag, string Data) Encrypt(byte[] key, byte[] plain)
    {
        byte[] iv = RandomNumberGenerator.GetBytes(12), tag = new byte[16], hidden = new byte[plain.Length];
        using var aes = new AesGcm(key, 16);
        aes.Encrypt(iv, plain, hidden, tag, Context);
        return (Convert.ToBase64String(iv), Convert.ToBase64String(tag), Convert.ToBase64String(hidden));
    }

    /// <summary>CryptographicException כשהמפתח שגוי או שהנתונים שונו.</summary>
    public static byte[] Decrypt(byte[] key, string iv, string tag, string data)
    {
        var hidden = Convert.FromBase64String(data);
        var plain = new byte[hidden.Length];
        using var aes = new AesGcm(key, 16);
        aes.Decrypt(Convert.FromBase64String(iv), hidden, Convert.FromBase64String(tag), plain, Context);
        return plain;
    }

    /// <summary>המפתח שעוטף, מתוך החתימה. החתימה עצמה לא נשמרת.</summary>
    public static byte[] FromSignature(byte[] signature, byte[] challenge) => HKDF.DeriveKey(HashAlgorithmName.SHA256, signature, 32, challenge, Context);
}
