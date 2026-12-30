using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace Matalot.Pages;

/// <summary>שינוי שם של מטלה בתוך השורה שלה: לחיצה כפולה, F2 או לחיצה ימנית. Enter או לחיצה בחוץ שומרים, ו-Esc מבטל.</summary>
public sealed partial class TasksPage
{
    // מסיים את העריכה שפתוחה ושומר. null: אין עריכה
    private Action? _endEdit;

    /// <summary>לפני שהדף מתחלף או שהתוכנה נסגרת.</summary>
    public void EndEdit() => _endEdit?.Invoke();

    private void List_DoubleTapped(object sender, DoubleTappedRoutedEventArgs args)
    {
        for (var at = args.OriginalSource as DependencyObject; at is not null && at != List; at = VisualTreeHelper.GetParent(at))
        {
            if (at is ButtonBase or TextBox) return;
            if (at is ListViewItem { Content: TaskItem task }) { EditSoon(task); return; }
        }
    }

    // אחרי שהלחיצה או התפריט הסתיימו, אחרת הם לוקחים את הסמן חזרה
    private void EditSoon(TaskItem task) => DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => EditTitle(task));

    private void EditTitle(TaskItem task)
    {
        if (_library.ReadOnly || _shell.Asking) return;
        EndEdit();
        if (List.ContainerFromItem(task) is not ListViewItem { ContentTemplateRoot: Grid row } holder) return;
        var place = row.Children.OfType<StackPanel>().First();
        var title = (TextBlock)place.Children[0];
        // השדה הוא חלק מהשורה, ולכן הוא זז איתה כשהחלונית נפתחת. הטקסט נשאר במקום שבו היה
        var box = new TextBox { Text = task.Title, MaxLength = 500, TextWrapping = TextWrapping.Wrap, MinHeight = 0, Padding = new(7, 4, 7, 5), Margin = new(-8, -2, 0, -2) };
        AutomationProperties.SetName(box, Say("main.title"));
        Carets.Attach(box);
        Carets.AtEnd(box);
        var since = Stopwatch.StartNew();
        var over = false;
        void End(bool keep, bool back)
        {
            if (over) return;
            over = true;
            _endEdit = null;
            var next = box.Text.Trim();
            place.Children.Remove(box);
            title.Visibility = Visibility.Visible;
            if (keep && next.Length > 0 && next != task.Title)
            {
                var before = task.Title;
                SetTitle(task, next);
                _library.Remember(() => SetTitle(task, before));
                _library.Save();
            }
            if (back) holder.Focus(FocusState.Programmatic);
        }
        box.PreviewKeyDown += (_, args) =>
        {
            if (args.Key is not (VirtualKey.Enter or VirtualKey.Escape)) return;
            args.Handled = true;
            End(args.Key == VirtualKey.Enter, true);
        };
        // בקצה הטקסט המקשים האלה היו עוברים לרשימה ומחליפים מטלה
        box.KeyDown += (_, args) => args.Handled |= args.Key is VirtualKey.Up or VirtualKey.Down or VirtualKey.Home or VirtualKey.End or VirtualKey.PageUp or VirtualKey.PageDown;
        box.LostFocus += (_, _) =>
        {
            // התפריט של השדה עצמו, להעתקה ולהדבקה
            if (over || box.ContextFlyout?.IsOpen == true || box.SelectionFlyout?.IsOpen == true) return;
            // שחרור העכבר אחרי הלחיצה הכפולה מחזיר את הסמן לשורה
            if (since.ElapsedMilliseconds < 500 && XamlRoot is not null && ReferenceEquals(FocusManager.GetFocusedElement(XamlRoot), holder)) { box.Focus(FocusState.Programmatic); return; }
            End(true, false);
        };
        title.Visibility = Visibility.Collapsed;
        place.Children.Insert(0, box);
        _endEdit = () => End(true, false);
        box.UpdateLayout();
        box.Focus(FocusState.Programmatic);
    }

    private void SetTitle(TaskItem task, string title)
    {
        task.Title = title;
        if (task == _open) Fill(task);
    }
}
