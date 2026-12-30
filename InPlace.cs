using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.Foundation;
using Windows.System;

namespace Matalot;

/// <summary>שינוי שם במקום שבו הוא מוצג. Enter או לחיצה בחוץ שומרים, ו-Esc מבטל.</summary>
internal static class InPlace
{
    // הטקסט שבשדה מתחיל אחרי המסגרת והריווח שלו, ולכן השדה בולט מעט מהשם
    private const double Side = 11, Widest = 480;

    /// <summary>room: עד לאן השדה יכול להתרחב. done נקרא רק כשהשם השתנה. השדה צף מעל השם, כי בתוך שורה של התפריט המקשים שייכים לתפריט.</summary>
    public static void Edit(Shell shell, FrameworkElement at, FrameworkElement room, string name, double size, Action<string> done)
    {
        if (shell.Asking || at.XamlRoot is null) return;
        static Rect Place(FrameworkElement part) => part.TransformToVisual(null).TransformBounds(new Rect(0, 0, part.ActualWidth, part.ActualHeight));
        var place = Place(at);
        var box = new TextBox
        {
            Text = name, MaxLength = 80, FontSize = size, FontWeight = size > 14 ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
            Padding = new(10, 4, 10, 5), MinHeight = 0, Width = Math.Min(Widest, place.Right + Side - Place(room).Left),
            FlowDirection = FlowDirection.RightToLeft, RequestedTheme = at.ActualTheme,
        };
        AutomationProperties.SetName(box, Say("project.rename"));
        Carets.AtEnd(box);
        // כשהתוכן מימין לשמאל, המקום של החלונית נמדד לצד הימני שלה
        var popup = new Popup { XamlRoot = at.XamlRoot, Child = box, IsLightDismissEnabled = true, HorizontalOffset = place.Right + Side, VerticalOffset = place.Top };
        box.SizeChanged += (_, args) => popup.VerticalOffset = place.Top + (place.Height - args.NewSize.Height) / 2;
        var keep = true;
        box.PreviewKeyDown += (_, args) =>
        {
            if (args.Key is not (VirtualKey.Enter or VirtualKey.Escape)) return;
            args.Handled = true;
            keep = args.Key == VirtualKey.Enter;
            popup.IsOpen = false;
        };
        box.Loaded += (_, _) => box.Focus(FocusState.Programmatic);
        popup.Closed += (_, _) =>
        {
            shell.Asking = false;
            var next = box.Text.Trim();
            if (keep && next.Length > 0 && next != name) done(next);
        };
        // כמו בחלון קופץ: קיצורי מקשים ושינויים מבחוץ מחכים
        shell.Asking = true;
        popup.IsOpen = true;
    }
}
