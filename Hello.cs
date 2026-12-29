using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.Security.Credentials;
using Windows.Security.Cryptography;

namespace Matalot;

/// <summary>Windows Hello: אצבע, פנים או קוד. אותה דרך כמו בתוכנה לניהול שידוכים. נפתח רק בלחיצה של המשתמש.</summary>
internal static class Hello
{
    // עותק בדיקה לא נוגע במפתח האמיתי
    private static string Name => Path.GetFileName(Settings.DataDir) == "Matalot" ? "talmidhon.Matalot" : "talmidhon.Matalot.test";

    /// <summary>כפתור עם סמל של טביעת אצבע.</summary>
    public static Button Button()
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        line.Children.Add(new FontIcon { Glyph = "\uE928", FontSize = 16 });
        line.Children.Add(new TextBlock { Text = "Windows Hello" });
        var button = new Button { Content = line, HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(button, "Windows Hello");
        return button;
    }

    public static async Task<bool> SupportedAsync()
    {
        try { return await KeyCredentialManager.IsSupportedAsync(); }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>נועל את מפתח הפרויקט בחתימה. null כשהמשתמש ביטל.</summary>
    public static async Task<HelloWrap?> WrapAsync(byte[] key)
    {
        // מפתח אחד לכל הפרויקטים. יצירה מחדש הייתה מבטלת את אלה שכבר נעולים
        var found = await KeyCredentialManager.OpenAsync(Name);
        if (found.Status != KeyCredentialStatus.Success)
            found = await WithPromptAsync(() => KeyCredentialManager.RequestCreateAsync(Name, KeyCredentialCreationOption.FailIfExists).AsTask());
        var challenge = RandomNumberGenerator.GetBytes(32);
        if (found.Status != KeyCredentialStatus.Success || await SignAsync(found.Credential, challenge) is not { } signature) return null;
        var (iv, tag, hidden) = Cipher.Encrypt(Cipher.FromSignature(signature, challenge), key);
        return new() { Challenge = Convert.ToBase64String(challenge), Iv = iv, Tag = tag, Key = hidden };
    }

    public static async Task<byte[]?> UnwrapAsync(HelloWrap wrap)
    {
        var found = await KeyCredentialManager.OpenAsync(Name);
        var challenge = Convert.FromBase64String(wrap.Challenge);
        if (found.Status != KeyCredentialStatus.Success || await SignAsync(found.Credential, challenge) is not { } signature) return null;
        return Cipher.Decrypt(Cipher.FromSignature(signature, challenge), wrap.Iv, wrap.Tag, wrap.Key);
    }

    private static async Task<byte[]?> SignAsync(KeyCredential credential, byte[] challenge)
    {
        var signed = await WithPromptAsync(() => credential.RequestSignAsync(CryptographicBuffer.CreateFromByteArray(challenge)).AsTask());
        if (signed.Status != KeyCredentialStatus.Success) return null;
        CryptographicBuffer.CopyToByteArray(signed.Result, out var bytes);
        return bytes;
    }

    /// <summary>החלון של Windows Hello נפתח לפעמים מאחורי התוכנה, ולכן מקדימים אותו.</summary>
    private static async Task<T> WithPromptAsync<T>(Func<Task<T>> ask)
    {
        var asking = ask();
        for (var i = 0; i < 40 && !asking.IsCompleted; i++)
        {
            await Task.WhenAny(asking, Task.Delay(100));
            if (FindWindowW("Credential Dialog Xaml Host", 0) is var window and not 0) { SetForegroundWindow(window); break; }
        }
        return await asking;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowW(string name, nint title);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
}
