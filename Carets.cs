using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;

namespace Matalot;

/// <summary>מקום הסמן בשדות הטקסט. חץ למעלה בשורה הראשונה מגיע לתחילת הטקסט, וחץ למטה בשורה האחרונה לסופו. בין השורות השדה זז לבד.</summary>
internal static class Carets
{
    public static void Attach(params TextBox[] boxes)
    {
        foreach (var box in boxes) box.PreviewKeyDown += Pressed;
    }

    /// <summary>
    /// בכניסה לשדה הסמן בסוף הטקסט, כדי שאפשר יהיה להמשיך לכתוב. בלי זה הוא בהתחלה.
    /// לחיצה של העכבר נשארת במקום שלחצו, וחזרה מחלון אחר לא מזיזה את הסמן.
    /// </summary>
    public static void AtEnd(params UIElement[] fields)
    {
        foreach (var field in fields)
        {
            var entering = false;
            field.GettingFocus += (_, args) => entering = args.FocusState != FocusState.Pointer;
            field.GotFocus += (_, args) =>
            {
                if (entering && args.OriginalSource is TextBox { SelectionStart: 0, SelectionLength: 0 } box) box.Select(box.Text.Length, 0);
                entering = false;
            };
        }
    }

    private static void Pressed(object sender, KeyRoutedEventArgs args)
    {
        var box = (TextBox)sender;
        if (args.Key is not (VirtualKey.Up or VirtualKey.Down) || box.Text.Length == 0) return;
        // עם Shift או Ctrl המקש שייך לשדה
        if (Down(VirtualKey.Shift) || Down(VirtualKey.Control) || Down(VirtualKey.Menu)) return;
        args.Handled = ToEdge(box, args.Key == VirtualKey.Up);
    }

    /// <summary>false: יש עוד שורה בכיוון הזה, והשדה זז אליה לבד.</summary>
    internal static bool ToEdge(TextBox box, bool up)
    {
        var (caret, edge) = (up ? box.SelectionStart : box.SelectionStart + box.SelectionLength, up ? 0 : box.Text.Length);
        if (Math.Abs(Top(box, caret) - Top(box, edge)) > 2) return false;
        box.Select(edge, 0);
        return true;
    }

    private static double Top(TextBox box, int at) =>
        at < box.Text.Length ? box.GetRectFromCharacterIndex(at, false).Y : box.GetRectFromCharacterIndex(box.Text.Length - 1, true).Y;

    private static bool Down(VirtualKey key) => Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);
}
