using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace Matalot.Pages;

/// <summary>ההערות עם השם של הפרויקט: הכפתורים שלהן בשורת הקישורים, והחלונית שבה כותבים.</summary>
public sealed partial class TasksPage
{
    // ההערה שבחלונית. חדשה נכנסת לפרויקט רק כשכותבים בה משהו
    private ProjectNote? _note;
    // מה שהיה בה כשנפתחה, כדי שאפשר יהיה להחזיר הערה שרוקנו אותה
    private (string Name, string Text) _opened;

    private void OpenNote(ProjectNote note, bool focus = true)
    {
        if (!ReferenceEquals(note, _note))
        {
            List.SelectedItem = null;
            Open(null);
            CloseNote();
            (_note, _opened) = (note, (note.Name, note.Text));
            _filling = true;
            (NoteName.Text, NoteText.Text) = _opened;
            _filling = false;
            ShowDetails();
        }
        if (!focus) return;
        // הערה חדשה מתחילה בשם, והערה קיימת ממשיכים לכתוב. אחרי שהתפריט נסגר, אחרת הוא מחזיר את הסמן לכפתור
        var field = note.IsEmpty ? NoteName : NoteText;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => field.Focus(FocusState.Programmatic));
    }

    private void CloseNote()
    {
        if (_note is not { } note) return;
        _note = null;
        ShowDetails();
        var notes = _project!.Notes;
        var at = notes.IndexOf(note);
        if (at >= 0 && note.IsEmpty)
        {
            TakeOut(note);
            var (name, text) = _opened;
            if (!string.IsNullOrWhiteSpace(name + text)) _library.Remember(() =>
            {
                (note.Name, note.Text) = (name, text);
                notes.Insert(Math.Min(at, notes.Count), note);
            });
            _library.SaveSoon();
        }
        _library.Flush();
    }

    private void NotePanel_TextChanged(object sender, TextChangedEventArgs args)
    {
        if (_filling || _note is not { } note || (NoteName.Text, NoteText.Text) == (note.Name, note.Text)) return;
        (note.Name, note.Text) = (NoteName.Text, NoteText.Text);
        var notes = _project!.Notes;
        if (notes.Contains(note)) Label(note);
        else if (note.IsEmpty) return;
        else
        {
            // היצירה לא נכנסת לביטול: Ctrl+Z היה מוחק את כל מה שנכתב מאז
            notes.Add(note);
            LinkRows.Insert(notes.Count - 1, NoteChip(note));
            ShowLinkRow();
        }
        _library.SaveSoon();
    }

    private void NoteName_KeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key != VirtualKey.Enter) return;
        args.Handled = true;
        NoteText.Focus(FocusState.Programmatic);
    }

    // ---- הכפתורים

    private static Button? ButtonOf(UIElement chip) => ((chip as Border)?.Child as StackPanel)?.Children[0] as Button;
    private static ProjectNote? NoteOf(UIElement chip) => ButtonOf(chip)?.Tag as ProjectNote;

    private Border NoteChip(ProjectNote note)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        content.Children.Add(new FontIcon { Glyph = "\uE70B", FontSize = 14, Width = 16, Height = 16 });
        content.Children.Add(new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 180 });
        var open = new Button { Content = content, Padding = new(8, 4, 6, 4), BorderThickness = default, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), Tag = note };
        Label(open, note);
        open.Click += (_, _) => OpenNote(note);
        open.ContextRequested += (_, args) =>
        {
            var menu = Menus.New();
            if (_project!.Notes.IndexOf(note) > 0) menu.Add("link.first", !_library.ReadOnly, () => { MoveNote(_project!.Notes.IndexOf(note), 0); ShowLinks(); });
            menu.Add("main.delete", !_library.ReadOnly, () => DeleteNote(note));
            args.Handled = true;
            menu.ShowAt(open);
        };
        // הגובה כמו של קישור, שיש בו גם כפתור הסרה
        var line = new StackPanel { Orientation = Orientation.Horizontal, MinHeight = 28 };
        line.Children.Add(open);
        return Chip(line);
    }

    /// <summary>השם מתחלף במקום תוך כדי הקלדה, בלי לבנות את השורה מחדש.</summary>
    private void Label(ProjectNote note)
    {
        if (LinkRows.Children.FirstOrDefault(c => NoteOf(c) == note) is { } chip) Label(ButtonOf(chip)!, note);
    }

    private static void Label(Button open, ProjectNote note)
    {
        var text = (TextBlock)((StackPanel)open.Content).Children[1];
        if (text.Text == note.Title) return;
        text.Text = note.Title;
        AutomationProperties.SetName(open, note.Title);
    }

    private void TakeOut(ProjectNote note)
    {
        _project!.Notes.Remove(note);
        if (LinkRows.Children.FirstOrDefault(c => NoteOf(c) == note) is { } chip) LinkRows.Remove(chip);
        ShowLinkRow();
    }

    private void DeleteNote(ProjectNote note)
    {
        if (_note == note) CloseNote();
        var notes = _project!.Notes;
        var at = notes.IndexOf(note);
        if (at < 0) return;
        TakeOut(note);
        _library.Remember(() => notes.Insert(Math.Min(at, notes.Count), note));
        _library.Save();
    }

    private void MoveNote(int from, int to)
    {
        var notes = _project!.Notes;
        var before = notes.ToList();
        var note = notes[from];
        notes.RemoveAt(from);
        notes.Insert(to, note);
        // הערה שנוספה אחרי ההזזה נשארת, כי היצירה שלה לא מתבטלת
        _library.Remember(() =>
        {
            var now = notes.ToList();
            notes.Clear();
            notes.AddRange(before.Where(now.Contains).Concat(now.Except(before)));
        });
        _library.Save();
    }
}
