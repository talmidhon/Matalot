using System.ComponentModel;
using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Storage.Pickers;
using WinRT.Interop;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.System;
using Windows.UI.ViewManagement;

namespace Matalot.Pages;

public sealed partial class TasksPage : UserControl
{
    private readonly Shell _shell;
    private readonly Library _library;
    private readonly Project? _project;
    private readonly nint _window;
    private readonly bool _archive, _today;
    private readonly Section _shown = new("");
    // רק ב"היום": מה שמתחת לכותרת "בקרוב"
    private readonly Section _soon = new(Say("today.soon"));
    private static readonly string[] Pictures = [".png", ".jpg", ".jpeg", ".bmp", ".gif"];
    private TaskItem? _open;
    private bool _filling;
    // בארכיון: null הכול, "" המטלות שבלי פרויקט, ואחרת מזהה הפרויקט
    private string? _filter;
    // null: בלי סינון לפי תגית
    private string? _tag;
    // פרטי הפרויקט בחלונית. null: לפי התוכן ורוחב הדף
    private bool? _toggled;
    // היה בפרויקט מה להציג כשהדף נפתח
    private bool _filled;
    private FrameworkElement? _panel;

    public TasksPage(Shell shell, Library library, Project? project, bool archive, nint window, bool today = false)
    {
        (_shell, _library, _project, _archive, _window, _today) = (shell, library, project, archive, window, today);
        InitializeComponent();
        if (today)
        {
            List.GroupStyle.Add((GroupStyle)Resources["Sections"]);
            // אחרת המטלה הראשונה נבחרת לבד
            List.IsSynchronizedWithCurrentItem = false;
            List.ItemsSource = new CollectionViewSource { IsSourceGrouped = true, Source = new List<Section> { _shown, _soon } }.View;
        }
        else List.ItemsSource = _shown;
        // גרירה משנה את הסדר. בארכיון הסדר לפי זמן ההשלמה, וב"היום" לפי התאריך
        if (!archive && !today && !library.ReadOnly)
        {
            TaskItem? selected = null;
            ProjectNote? note = null;
            _ = new DragOrder(List, Row, MoveRow)
            {
                Started = _ => (selected, note) = (_open, _note),
                // שחרור העכבר בוחר את השורה שנגררה. הבחירה חוזרת למה שהייתה
                Ended = () =>
                {
                    List.SelectedItem = selected;
                    if (note is not null && _note is null) OpenNote(note, false);
                },
            };
        }
        List.ContextRequested += Menu_Requested;
        List.AddHandler(DoubleTappedEvent, new DoubleTappedEventHandler(List_DoubleTapped), true);
        Carets.Attach(NewBox, TitleBox, NoteBox, ProjectNoteBox, NoteText);
        Carets.AtEnd(NewBox, TitleBox, NoteBox, ProjectNoteBox, TagBox, NoteName, NoteText);
        DatePart.Visibility = archive ? Visibility.Collapsed : Visibility.Visible;
        AddRow.Visibility = archive ? Visibility.Collapsed : Visibility.Visible;
        if (library.ReadOnly) Page.IsHitTestVisible = false;
        if (archive) FillFilter();
        Refresh();
        if (project is not null)
        {
            _filling = true;
            ProjectNoteBox.Text = project.Note;
            _filling = false;
            ShowLinks();
            ShowPicture();
            _filled = HasDetails;
            DetailsButton = NewDetailsButton();
            if (!library.ReadOnly)
            {
                // קובץ אפשר לשחרר בכל מקום בדף
                (Page.AllowDrop, Page.Background) = (true, new SolidColorBrush(Microsoft.UI.Colors.Transparent));
                Page.DragOver += Links_DragOver;
                Page.Drop += Links_Drop;
            }
            Unloaded += (_, _) => CloseNote();
        }
        AddKey(VirtualKey.F2, VirtualKeyModifiers.None, EditSoon);
        AddKey(VirtualKey.Enter, VirtualKeyModifiers.Control, task => _ = SetDoneAsync(task, !task.Done));
    }

    // פעולות על פרויקט שבארכיון. התפריט והדפים שייכים לחלון
    public Action<Project>? OpenProject { get; set; }
    public Action<Project>? ReturnProject { get; set; }
    public Action<Project>? DeleteProject { get; set; }

    /// <summary>הכפתור שליד הכותרת. null: אין פרויקט.</summary>
    public ToggleButton? DetailsButton { get; }
    /// <summary>המשתמש סגר את פרטי הפרויקט, והבחירה נשמרת לכל הפרויקטים.</summary>
    public bool DetailsClosed { get; set; }
    public Action<bool>? DetailsClosedChanged { get; set; }

    /// <summary>קישור לפרויקט אחר בתוכנה.</summary>
    public Action<string>? OpenLinked { get; set; }

    private bool Keeps => _project?.KeepsDone == true;

    public bool Typing => NewBox.Text.Length > 0 || _endEdit is not null;

    public void FocusNew()
    {
        if (_target is not null) Reveal();
        else if (!_archive) NewBox.Focus(FocusState.Programmatic);
    }

    // תוצאת חיפוש שנפתחה כאן: המטלה, ההערה או הקישור שמסמנים אחרי שהדף נטען
    private SearchResult? _target;

    public void Reveal(SearchResult target)
    {
        _target = target;
        if (IsLoaded) Reveal();
    }

    private void Reveal()
    {
        var target = _target!;
        _target = null;
        if (target.Task is { } task && Rows.Contains(task))
        {
            List.SelectedItem = task;
            List.ScrollIntoView(task);
            List.UpdateLayout();
            (List.ContainerFromItem(task) as Control)?.Focus(FocusState.Programmatic);
        }
        else if (target.Note is { } note && _project?.Notes.Contains(note) == true) OpenNote(note);
        else if (target.Link is { } link && LinkRows.Children.Select(ButtonOf).FirstOrDefault(b => b?.Tag as string == link) is { } chip)
        {
            ShowProject();
            UpdateLayout();
            chip.StartBringIntoView();
            // המסגרת של המקלדת מסמנת איזה מהקישורים נמצא
            chip.Focus(FocusState.Keyboard);
        }
        else FocusNew();
    }

    // המטלה הפתוחה נשארת גם כשהתגית שלה הוחלפה, כדי שלא תיסגר באמצע עריכה
    private IEnumerable<TaskItem> Wanted() => _tag is null ? All() : All().Where(t => t.Tag == _tag || t == _open);

    private IEnumerable<TaskItem> All() => _today ? _library.Dated() : _archive
        ? Archived(_library.Board).Where(t => _filter is null || (t.ProjectId ?? "") == _filter).OrderByDescending(t => t.DoneAt)
        : _library.Board.Tasks.Where(t => t.ProjectId == _project?.Id && (Keeps || !t.Done));

    /// <summary>מה שהושלם, חוץ ממה שברשימה חוזרת.</summary>
    private static IEnumerable<TaskItem> Archived(Board board) =>
        board.Tasks.Where(t => t.Done && !board.Projects.Any(p => p.KeepsDone && p.Id == t.ProjectId));

    private IEnumerable<TaskItem> Rows => _shown.Concat(_soon);

    /// <summary>מה שמוצג בארכיון, לריקון.</summary>
    public IReadOnlyList<TaskItem> Shown => [.. _shown];

    private void FillFilter()
    {
        var choices = new List<Project> { new() { Id = "*", Name = Say("archive.all") }, new() { Id = "", Name = Say("main.general") } };
        choices.AddRange(_library.Board.Projects.Where(p => !p.KeepsDone));
        _choices = [.. choices.Select(p => p.Name)];
        var chosen = _filter ?? "*";
        FilterBox.ItemsSource = choices;
        FilterBox.SelectedItem = choices.FirstOrDefault(p => p.Id == chosen) ?? choices[0];
        FilterBox.Visibility = Visibility.Visible;
    }

    private void Filter_SelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (FilterBox.SelectedItem is not Project chosen) return;
        _filter = chosen.Id == "*" ? null : chosen.Id;
        Refresh();
    }

    // השמות שבסינון, כדי לבנות אותו מחדש רק כשהם השתנו
    private List<string> _choices = [];

    /// <summary>השורות של הפרויקטים שבארכיון: לחיצה פותחת, ובקצה החזרה ומחיקה.</summary>
    private void ShowArchived()
    {
        var projects = _library.Board.Projects.Where(p => p.Archived).ToList();
        if (!projects.SequenceEqual(ArchivedRows.Children.OfType<Grid>().Select(r => (Project)r.Tag)))
        {
            ArchivedRows.Children.Clear();
            foreach (var project in projects) ArchivedRows.Children.Add(ArchivedRow(project));
        }
        // הסינון הוא של המטלות, ולכן הפרויקטים מוצגים רק בלעדיו
        ArchivedCard.Visibility = projects.Count > 0 && _filter is null ? Visibility.Visible : Visibility.Collapsed;
    }

    private Grid ArchivedRow(Project project)
    {
        var name = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        name.Children.Add(new Viewbox { Width = 16, Height = 16, Child = MainWindow.IconOf(project) });
        name.Children.Add(new TextBlock { Text = project.Name, TextTrimming = TextTrimming.CharacterEllipsis });
        var open = new Button
        {
            Content = name, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, MinHeight = 40,
            BorderThickness = default, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
        };
        AutomationProperties.SetName(open, project.Name);
        open.Click += (_, _) => OpenProject?.Invoke(project);

        Button Side(string glyph, string key, Action<Project>? act)
        {
            var button = new Button { Style = (Style)Application.Current.Resources["QuietIconButtonStyle"], Content = new FontIcon { Glyph = glyph, FontSize = 14 }, IsEnabled = !_library.ReadOnly, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(button, $"{Say(key)}: {project.Name}");
            ToolTipService.SetToolTip(button, Say(key));
            button.Click += (_, _) => act?.Invoke(project);
            return button;
        }
        var row = new Grid { Tag = project, ColumnSpacing = 4 };
        foreach (var width in new[] { new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto }) row.ColumnDefinitions.Add(new() { Width = width });
        var (back, delete) = (Side("\uE7A7", "archive.return", p => ReturnProject?.Invoke(p)), Side("\uE74D", project.Recurring ? "list.delete" : "project.delete", p => DeleteProject?.Invoke(p)));
        Grid.SetColumn(back, 1);
        Grid.SetColumn(delete, 2);
        foreach (var part in new[] { open, back, delete }) row.Children.Add(part);
        return row;
    }

    /// <summary>איפוס רשימה חוזרת: כל הסימונים יורדים.</summary>
    public void Reset()
    {
        var done = All().Where(t => t.Done).ToList();
        if (done.Count == 0) return;
        // התאריך היה של הפעם הקודמת, ובלי זה הפריט היה חוזר כמטלה שעבר זמנה
        var dates = done.Select(t => t.Due).ToList();
        foreach (var task in done) (task.Done, task.Due) = (false, null);
        _library.Remember(() => { for (var i = 0; i < done.Count; i++) (done[i].Done, done[i].Due) = (true, dates[i]); });
        _library.Save();
        Refresh();
        ShowDate();
    }

    /// <summary>מעדכן רק את מה שהשתנה, ולכן הגלילה והבחירה נשארות והאנימציה נוגעת רק בשורה שזזה.</summary>
    public void Refresh()
    {
        if (_archive)
        {
            ShowArchived();
            // פרויקט שנוסף או נמחק
            if (!_library.Board.Projects.Where(p => !p.KeepsDone).Select(p => p.Name).SequenceEqual(_choices.Skip(2))) { FillFilter(); return; }
        }
        ShowTags();
        var places = Places();
        var wanted = Wanted().ToList();
        foreach (var task in wanted)
        {
            var where = _archive || _today ? _library.Board.Projects.FirstOrDefault(p => p.Id == task.ProjectId)?.Name ?? "" : "";
            if ((task.Where, task.InToday) != (where, _today)) { (task.Where, task.InToday) = (where, _today); task.Changed(); }
        }
        var selected = _open;
        _filling = true;
        var day = Dates.Today;
        var soon = _today ? wanted.Where(t => t.Due > day).ToList() : [];
        if (_today) wanted = wanted.Where(t => t.Due <= day).ToList();
        // קודם יוצא מה שעבר בין החלקים, כדי שאף מטלה לא תופיע פעמיים
        Trim(_shown, wanted);
        Trim(_soon, soon);
        Match(_shown, wanted);
        Match(_soon, soon);
        List.SelectedItem = selected is not null && Rows.Contains(selected) ? selected : null;
        _filling = false;
        if (List.SelectedItem is null) Open(null);
        Empty.Text = Say(_archive ? "archive.empty" : _today ? "today.empty" : "main.empty");
        Empty.Visibility = !Rows.Any() ? Visibility.Visible : Visibility.Collapsed;
        // כשבארכיון יש רק פרויקטים, אין מתחתיהם סינון ומסגרת ריקה
        ListCard.Visibility = _shown.Count == 0 && ArchivedCard.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        if (_archive) FilterBox.Visibility = ListCard.Visibility;
        Glide(places);
    }

    private static void Trim(Section shown, List<TaskItem> wanted)
    {
        for (var i = shown.Count - 1; i >= 0; i--) if (!wanted.Contains(shown[i])) shown.RemoveAt(i);
    }

    private static void Match(Section shown, List<TaskItem> wanted)
    {
        for (var i = 0; i < wanted.Count; i++)
        {
            if (i < shown.Count && shown[i] == wanted[i]) continue;
            var at = shown.IndexOf(wanted[i]);
            if (at >= 0) shown.RemoveAt(at);
            shown.Insert(i, wanted[i]);
        }
    }

    /// <summary>המקום של כל שורה על המסך לפני שינוי. ריק: אין מה להנפיש.</summary>
    private Dictionary<TaskItem, double> Places()
    {
        var places = new Dictionary<TaskItem, double>();
        if (!List.IsLoaded || !new UISettings().AnimationsEnabled) return places;
        foreach (var task in Rows)
            if (List.ContainerFromItem(task) is ListViewItem row) places[task] = Top(row);
        return places;
    }

    private double Top(ListViewItem row) => row.TransformToVisual(List).TransformPoint(default).Y;

    /// <summary>שורות שזזו מחליקות למקומן החדש, ושורה חדשה מופיעה בהדרגה. השאר לא משתנות.</summary>
    private void Glide(Dictionary<TaskItem, double> places)
    {
        if (places.Count == 0) return;
        List.UpdateLayout();
        var story = new Storyboard();
        List<ListViewItem> moved = [];
        void Animate(DependencyObject target, string property, double from, double to)
        {
            var move = new DoubleAnimation { From = from, To = to, Duration = TimeSpan.FromMilliseconds(180), EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
            Storyboard.SetTarget(move, target);
            Storyboard.SetTargetProperty(move, property);
            story.Children.Add(move);
        }
        foreach (var task in Rows)
        {
            if (List.ContainerFromItem(task) is not ListViewItem row) continue;
            if (!places.TryGetValue(task, out var before)) { Animate(row, "Opacity", 0, 1); continue; }
            var by = before - Top(row);
            if (Math.Abs(by) < 1) continue;
            var shift = new TranslateTransform { Y = by };
            row.RenderTransform = shift;
            moved.Add(row);
            Animate(shift, "Y", by, 0);
        }
        if (story.Children.Count == 0) return;
        story.Completed += (_, _) =>
        {
            story.Stop();
            foreach (var row in moved) row.RenderTransform = null;
        };
        story.Begin();
    }

    // ---- תגיות

    private static List<string> Tags(IEnumerable<TaskItem> tasks) => [.. tasks.Select(t => t.Tag).Where(t => t.Length > 0).Distinct().Order(StringComparer.CurrentCulture)];

    private void ShowTags()
    {
        var tags = Tags(All());
        if (_tag is not null && !tags.Contains(_tag)) _tag = null;
        TagRow.Visibility = tags.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        // נבנה מחדש רק כשהתגיות עצמן השתנו
        if (!tags.SequenceEqual(TagRow.Children.OfType<ToggleButton>().Skip(1).Select(b => (string)b.Tag)))
            TagRow.Fill(tags.Count == 0 ? [] : tags.Prepend(null).Select(TagButton));
        foreach (var button in TagRow.Children.OfType<ToggleButton>()) button.IsChecked = (string?)button.Tag == _tag;
    }

    private ToggleButton TagButton(string? tag)
    {
        var button = new ToggleButton
        {
            Content = new TextBlock { Text = tag ?? Say("tag.all"), MaxWidth = 160, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 12 },
            Tag = tag, Padding = new(10, 3, 10, 4), MinWidth = 0, MinHeight = 0,
        };
        AutomationProperties.SetName(button, tag ?? Say("tag.all"));
        // לחיצה על התגית שנבחרה מחזירה את הכול
        button.Click += (_, _) => Filter(_tag == tag ? null : tag);
        return button;
    }

    private void Filter(string? tag)
    {
        // התיבה מודיעה על הקלדה באיחור קל, ולכן מה שנכתב בה נשמר לפני שהחלונית נסגרת
        SetTag();
        _tag = tag;
        // רק תגית שהוחלפה תוך כדי עריכה משאירה את המטלה ברשימה. בסינון חדש היא יוצאת אם אינה מתאימה
        if (tag is not null && _open is not null && _open.Tag != tag) Open(null);
        Refresh();
    }

    /// <summary>התגיות שכבר בשימוש. של פרויקט נעול מוצעות רק בתוכו.</summary>
    private List<string> KnownTags(string start)
    {
        var locked = _library.Board.Projects.Where(p => p.Lock is not null && p.Id != _open?.ProjectId).Select(p => p.Id).ToHashSet();
        return Tags(_library.Board.Tasks.Where(t => t != _open && (t.ProjectId is null || !locked.Contains(t.ProjectId))))
            .Where(t => t != start && t.Contains(start, StringComparison.CurrentCultureIgnoreCase)).ToList();
    }

    private void Tag_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (_filling || _open is null) return;
        if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput) TagBox.ItemsSource = KnownTags(TagBox.Text.Trim());
        SetTag();
    }

    private void SetTag()
    {
        var tag = TagBox.Text.Trim();
        if (tag.Length > 40) tag = tag[..40].Trim();
        if (_open is null || tag == _open.Tag) return;
        _open.Tag = tag;
        _library.SaveSoon();
    }

    private void Tag_GotFocus(object sender, RoutedEventArgs args)
    {
        // גם כשכבר יש תגית מוצגות כולן, כדי שיהיה קל להחליף
        TagBox.ItemsSource = KnownTags("").Where(t => t != _open?.Tag).ToList();
        TagBox.IsSuggestionListOpen = TagBox.Items.Count > 0;
    }

    private void Tag_LostFocus(object sender, RoutedEventArgs args) => ShowTags();

    private void Tag_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        if (args.ChosenSuggestion is string chosen) TagBox.Text = chosen;
        SetTag();
        ShowTags();
    }

    // ---- הוספה

    private void Add_Click(object sender, RoutedEventArgs args) => Add();

    private void NewBox_KeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key != VirtualKey.Enter) return;
        args.Handled = true;
        Add();
    }

    private void Add()
    {
        var title = NewBox.Text.Trim();
        if (title.Length == 0 || _library.ReadOnly) return;
        var task = new TaskItem { Title = title, ProjectId = _project?.Id, Tag = _tag ?? "", Due = _today ? Dates.Today : null };
        _library.Board.Tasks.Add(task);
        _library.Remember(() => _library.Board.Tasks.Remove(task));
        NewBox.Text = "";
        _library.Save();
        Refresh();
        List.ScrollIntoView(task);
        // מי שעובד עם החלונית רואה בה את המטלה החדשה. כשהיא סגורה היא לא נפתחת, והסמן תמיד נשאר בשדה
        if (_open is not null) List.SelectedItem = task;
        NewBox.Focus(FocusState.Programmatic);
    }

    // ---- סימון ומחיקה

    private async void Done_Click(object sender, RoutedEventArgs args)
    {
        var box = (CheckBox)sender;
        if (box.Tag is TaskItem task && box.IsChecked is bool done) await SetDoneAsync(task, done);
    }

    private async Task SetDoneAsync(TaskItem task, bool done)
    {
        if (task.Done == done || _library.ReadOnly) return;
        _library.SetDone(task, done);
        // ברשימה חוזרת ובפרויקט נעול השורה נשארת במקומה
        if (Keeps) return;
        // רגע לראות את הסימון, ואז השורה נמוגה ויוצאת, והשאר עולות למקומה
        await Task.Delay(350);
        if (task.Done != done) return;
        var row = List.ContainerFromItem(task) as UIElement;
        if (row is not null && new UISettings().AnimationsEnabled)
        {
            var fade = new DoubleAnimation { To = 0, Duration = TimeSpan.FromMilliseconds(180) };
            Storyboard.SetTarget(fade, row);
            Storyboard.SetTargetProperty(fade, "Opacity");
            var story = new Storyboard { Children = { fade } };
            var over = new TaskCompletionSource();
            story.Completed += (_, _) => over.TrySetResult();
            story.Begin();
            await over.Task;
            Refresh();
            // השורה ממוחזרת למטלה אחרת, ולכן חוזרת להיות גלויה
            story.Stop();
        }
        else Refresh();
    }

    /// <summary>אחרי ביטול פעולה: מציג את מה שחזר.</summary>
    public void Undone()
    {
        Refresh();
        if (_open is not null) Fill(_open);
        if (_project is not null) { ShowLinks(); ShowPicture(); }
    }

    // ---- סדר

    /// <summary>רק המקומות של הרשימה הזאת מתמלאים מחדש, והשאר לא זזים.</summary>
    private void Reorder(IReadOnlyList<TaskItem> order)
    {
        var tasks = _library.Board.Tasks;
        var before = tasks.ToList();
        var next = 0;
        for (var i = 0; i < tasks.Count && next < order.Count; i++)
            if (order.Contains(before[i])) tasks[i] = order[next++];
        _library.Remember(() => { tasks.Clear(); tasks.AddRange(before); });
        _library.Save();
    }

    private (IReadOnlyList<FrameworkElement>, int)? Row(FrameworkElement element)
    {
        if (element is not ListViewItem row) return null;
        var at = List.IndexFromContainer(row);
        if (at < 0) return null;
        // ברשימה ארוכה קיימות רק השורות שסביב מה שרואים, והשורה שנבחרה גם כשהיא רחוקה. לוקחים את הרצף שסביב הלחיצה
        List<FrameworkElement> rows = [row];
        for (_first = at; _first > 0 && List.ContainerFromIndex(_first - 1) is FrameworkElement above; _first--) rows.Insert(0, above);
        for (var i = at + 1; i < _shown.Count && List.ContainerFromIndex(i) is FrameworkElement below; i++) rows.Add(below);
        return (rows, at - _first);
    }

    // המקום ברשימה של השורה הראשונה שאפשר לגרור ביניהן. נקבע בלחיצה, כי בגלילה שורות מתחלפות
    private int _first;

    private void MoveRow(int from, int to)
    {
        var first = _first;
        _filling = true;
        // החלפת התוכן ולא Move: בהזזה השורה נעלמת לרגע בזמן שהרשימה מסדרת את עצמה, ורואים קפיצה
        var order = _shown.ToList();
        var moved = order[first + from];
        order.RemoveAt(first + from);
        order.Insert(first + to, moved);
        for (var i = 0; i < order.Count; i++) if (_shown[i] != order[i]) _shown[i] = order[i];
        List.UpdateLayout();
        _filling = false;
        Reorder(_shown.ToList());
    }

    private void AddKey(VirtualKey key, VirtualKeyModifiers modifiers, Action<TaskItem> act)
    {
        var accelerator = new KeyboardAccelerator { Key = key, Modifiers = modifiers, ScopeOwner = List };
        accelerator.Invoked += (_, args) =>
        {
            if (List.SelectedItem is not TaskItem task) return;
            args.Handled = true;
            act(task);
            Refresh();
        };
        List.KeyboardAccelerators.Add(accelerator);
        List.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
    }

    private void Menu_Requested(UIElement sender, ContextRequestedEventArgs args)
    {
        var source = args.OriginalSource as FrameworkElement;
        var task = (source as ListViewItem)?.Content as TaskItem ?? source?.DataContext as TaskItem;
        if (task is null || source is null) return;
        var menu = Menus.New();
        menu.Add("project.rename", !_library.ReadOnly, () => EditSoon(task));
        // החלונית נפתחת אחרי שהתפריט נסגר, אחרת היא נסגרת יחד איתו
        if (!_archive) menu.Add("date", !_library.ReadOnly, () => DispatcherQueue.TryEnqueue(() => ChooseDate(List.ContainerFromItem(task) as FrameworkElement ?? List, task)));
        menu.Add("main.delete", !_library.ReadOnly, () => { _library.Delete([task]); Refresh(); });
        args.Handled = true;
        if (args.TryGetPosition(source, out var point)) menu.ShowAt(source, point);
        else menu.ShowAt(source);
    }

    // ---- תאריך

    private void Date_Click(object sender, RoutedEventArgs args)
    {
        if (_open is { } task) ChooseDate(DateButton, task);
    }

    private void ChooseDate(FrameworkElement at, TaskItem task) => DatePick.Show(at, task.Due, day =>
    {
        _library.SetDue(task, day);
        Refresh();
        ShowDate();
    });

    private void ShowDate()
    {
        if (_open is null) return;
        var text = _open.Due is { } day ? Dates.Near(day) : Say("date.none");
        DateButton.Content = text;
        AutomationProperties.SetName(DateButton, $"{Say("date")}: {text}");
    }

    /// <summary>התחלף היום.</summary>
    public void NewDay()
    {
        Refresh();
        ShowDate();
    }

    // ---- הערות

    private void List_SelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        // בזמן גרירה הרשימה מורידה ומחזירה את השורה, ולכן החלונית לא נסגרת מזה
        if (!_filling && List.SelectedItem is TaskItem task) Open(task);
    }

    private void Open(TaskItem? task)
    {
        if (ReferenceEquals(task, _open)) return;
        CloseNote();
        _library.Flush();
        _open = task;
        if (task is not null) Fill(task);
        ShowDetails();
        // מטלה שהתגית שלה הוחלפה יוצאת מהסינון רק אחרי שעזבו אותה
        if (_tag is not null) DispatcherQueue.TryEnqueue(Refresh);
    }

    private void Fill(TaskItem task)
    {
        _filling = true;
        (TitleBox.Text, NoteBox.Text, TagBox.Text) = (task.Title, task.Note, task.Tag);
        FillProjects();
        ShowDate();
        _filling = false;
    }

    /// <summary>הפרויקטים שמוצעים למטלה הפתוחה.</summary>
    public void FillProjects()
    {
        if (_open is not { } task) return;
        _filling = true;
        var choices = new List<Project> { new() { Id = "", Name = Say("project.none") } };
        // פרויקט נעול לא מקבל מטלות, כי אין לתוכנה המפתח שלו
        // פרויקט שבארכיון מוצע רק למטלה שכבר שייכת לו
        choices.AddRange(_library.Board.Projects.Where(p => !_library.IsLocked(p) && (!p.Archived || p.Id == task.ProjectId)));
        ProjectBox.ItemsSource = choices;
        ProjectBox.SelectedItem = choices.FirstOrDefault(p => p.Id == (task.ProjectId ?? "")) ?? choices[0];
        _filling = false;
    }

    private void Title_TextChanged(object sender, TextChangedEventArgs args)
    {
        var title = TitleBox.Text.Trim();
        if (_filling || _open is null || title.Length == 0 || title == _open.Title) return;
        _open.Title = title;
        _library.SaveSoon();
    }

    private void Title_LostFocus(object sender, RoutedEventArgs args)
    {
        if (_open is not null && TitleBox.Text.Trim().Length == 0) TitleBox.Text = _open.Title;
    }

    private void Note_TextChanged(object sender, TextChangedEventArgs args)
    {
        if (_filling || _open is null || NoteBox.Text == _open.Note) return;
        _open.Note = NoteBox.Text;
        _library.SaveSoon();
    }

    private void Project_SelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (_filling || _open is null || ProjectBox.SelectedItem is not Project chosen) return;
        var (task, before, id) = (_open, _open.ProjectId, chosen.Id.Length == 0 ? null : chosen.Id);
        if (before == id) return;
        task.ProjectId = id;
        _library.Remember(() => task.ProjectId = before);
        // בעותקים הקודמים המטלה גלויה
        if (chosen.Lock is not null) _library.SaveHidden(); else _library.Save();
        Refresh();
    }

    private void Close_Click(object sender, RoutedEventArgs args) => CloseDetails();

    private void Escape_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (_open is null && _note is null) return;
        args.Handled = true;
        CloseDetails();
    }

    private void CloseDetails()
    {
        List.SelectedItem = null;
        Open(null);
        CloseNote();
        FocusNew();
    }

    // ---- החלונית שליד הרשימה: המטלה או ההערה שפתוחה, ובלעדיהן פרטי הפרויקט

    private bool HasDetails => _project is { } p && (p.Note.Length > 0 || p.Notes.Count + p.Links.Count > 0 || p.Picture is not null);

    // בדף צר החלונית הייתה משאירה לרשימה חצי מהמקום
    private bool Wide => Page.ActualWidth >= 720;

    private bool WithProject => _project is not null && (_toggled ?? (_filled && Wide && !DetailsClosed));

    private ToggleButton NewDetailsButton()
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        content.Children.Add(new FontIcon { Glyph = "\uE946", FontSize = 14 });
        content.Children.Add(new TextBlock { Text = Say("details") });
        var button = new ToggleButton { Style = (Style)Application.Current.Resources["QuietToggleStyle"], Content = content, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(button, Say("details"));
        button.Click += (_, _) => Toggle();
        return button;
    }

    /// <summary>כשפתוחה מטלה או הערה, הכפתור חוזר לפרטי הפרויקט.</summary>
    private void Toggle()
    {
        var show = _open is not null || _note is not null || !WithProject;
        // בפרויקט ריק ובדף צר הפתיחה והסגירה הן רק לעכשיו
        if (HasDetails && Wide && DetailsClosed == show) DetailsClosedChanged?.Invoke(DetailsClosed = !show);
        if (show) ShowProject(); else { _toggled = false; ShowDetails(); }
        if (!show || HasDetails) return;
        // השדה נבנה רק כשהחלונית מוצגת, ולפני כן הוא לא מקבל את הסמן
        UpdateLayout();
        ProjectNoteBox.Focus(FocusState.Programmatic);
    }

    private void ShowProject()
    {
        _toggled = true;
        List.SelectedItem = null;
        Open(null);
        CloseNote();
        ShowDetails();
    }

    private void ShowDetails(bool slide = true)
    {
        FrameworkElement? panel = _open is not null ? TaskPanel : _note is not null ? NotePanel : WithProject ? ProjectPanel : null;
        // בסגירה התוכן נשאר עד שהחלונית יוצאת, אחרת מחליק כרטיס ריק
        Details.IsHitTestVisible = panel is not null;
        if (panel is not null)
        {
            foreach (var part in new FrameworkElement[] { TaskPanel, NotePanel, ProjectPanel }) part.Visibility = part == panel ? Visibility.Visible : Visibility.Collapsed;
            CloseButton.Visibility = panel == ProjectPanel ? Visibility.Collapsed : Visibility.Visible;
            Details.Visibility = Visibility.Visible;
            // רוחב אחד לכל מה שמוצג בה, ולכן הרשימה לא זזה כשהתוכן מתחלף
            Details.Width = _project is null ? 300 : Math.Clamp(Math.Round(Page.ActualWidth * .36), 280, 400);
            if (slide && _panel is not null && _panel != panel) Appear(panel);
        }
        _panel = panel;
        if (DetailsButton is not null) DetailsButton.IsChecked = panel == ProjectPanel;
        SlideTo(panel is null ? 0 : Details.Width, slide);
    }

    private static void Appear(FrameworkElement panel)
    {
        if (!new UISettings().AnimationsEnabled) return;
        var fade = new DoubleAnimation { From = 0, To = 1, Duration = TimeSpan.FromMilliseconds(150) };
        Storyboard.SetTarget(fade, panel);
        Storyboard.SetTargetProperty(fade, "Opacity");
        new Storyboard { Children = { fade } }.Begin();
    }

    private Storyboard? _slide;
    private double _sideWidth;

    /// <summary>הרשימה מתרחבת ומצטמצמת בהדרגה יחד עם החלונית, במקום לקפוץ.</summary>
    private void SlideTo(double width, bool slide)
    {
        if (slide && width == _sideWidth) return;
        var from = Side.ActualWidth;
        _sideWidth = width;
        _slide?.Stop();
        _slide = null;
        Side.Width = width;
        void End() { if (width == 0) Details.Visibility = Visibility.Collapsed; }
        if (!slide || from == width || !Side.IsLoaded || !new UISettings().AnimationsEnabled) { End(); return; }
        var move = new DoubleAnimation { From = from, To = width, Duration = TimeSpan.FromMilliseconds(180), EnableDependentAnimation = true, EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
        Storyboard.SetTarget(move, Side);
        Storyboard.SetTargetProperty(move, "Width");
        var story = _slide = new Storyboard { Children = { move } };
        story.Completed += (_, _) =>
        {
            if (_slide != story) return;
            story.Stop();
            _slide = null;
            End();
        };
        story.Begin();
    }

    private void Page_SizeChanged(object sender, SizeChangedEventArgs args) => ShowDetails(false);

    // ---- הפרויקט: הערה כללית וקישורים. ההערות עם השם ב-TasksPage.Notes.cs

    private void ProjectNote_TextChanged(object sender, TextChangedEventArgs args)
    {
        if (_filling || _project is null || ProjectNoteBox.Text == _project.Note) return;
        _project.Note = ProjectNoteBox.Text;
        _library.SaveSoon();
    }

    private void ShowLinks()
    {
        List<UIElement> chips = [];
        LinkRows.Reordered = _library.ReadOnly ? null : MoveChip;
        LinkRows.SameKind = (a, b) => NoteOf(a) is null == NoteOf(b) is null;
        ShowLinkRow();
        chips.AddRange(_project!.Notes.Select(NoteChip));
        foreach (var path in _project!.Links)
        {
            var site = Links.Site(path);
            // שם שנכתב לקישור. אם יש בו כמה שורות, הראשונה מוצגת והכול בריחוף
            var note = _project.LinkNotes.GetValueOrDefault(path);
            var name = Links.Name(_library.Board, path, note);
            var target = Links.Project(_library.Board, path);
            // האייקון ש-Windows נותן לקובץ, כמו בסייר. עד שהוא נטען מוצג סמל כללי
            var icon = new Grid { Width = 16, Height = 16 };
            if (target is not null) icon.Children.Add(new Viewbox { Child = MainWindow.IconOf(target) });
            else icon.Children.Add(new FontIcon { Glyph = site is not null ? "\uE774" : Directory.Exists(path) ? "\uE8B7" : "\uE8A5", FontSize = 14 });
            // כשאין אייקון נשאר הגלובוס. בפרויקט נעול לא פונים לאתר ולא שומרים את האייקון שלו
            if (target is not null) { }
            else if (site is null) _ = ShowIconAsync(icon, path);
            else if (site.Scheme == Uri.UriSchemeHttp || site.Scheme == Uri.UriSchemeHttps)
            {
                if (_project.Lock is null) _ = ShowSiteIconAsync(icon, site);
            }
            else if (Icons.ProgramFor(site.Scheme, ActualTheme == ElementTheme.Dark) is { } program) _ = ShowIconAsync(icon, program);

            var open = RowButton(icon, name, path);
            // בקישור לתוכנה העברית מקודדת, ובריחוף היא מוצגת קריאה
            var full = target?.Name ?? (site is null || site.Scheme.StartsWith("http") ? path : Links.Readable(path));
            ToolTipService.SetToolTip(open, note is null ? full : $"{note}\n{full}");
            open.ContextRequested += (sender, args) =>
            {
                var menu = Menus.New();
                menu.Add("link.copy", true, () => Links.Copy(path));
                menu.Add("link.rename", !_library.ReadOnly, () => _ = RenameLinkAsync(path));
                if (_project!.Links.IndexOf(path) > 0) menu.Add("link.first", !_library.ReadOnly, () => { MoveLink(_project!.Links.IndexOf(path), 0); ShowLinks(); });
                menu.Add("link.remove", !_library.ReadOnly, () => RemoveLink(path));
                args.Handled = true;
                menu.ShowAt(open);
            };
            open.Click += (_, _) => _ = ViewAsync(path);

            var remove = new Button { Style = (Style)Application.Current.Resources["QuietIconButtonStyle"], Width = 28, Height = 28, MinWidth = 0, MinHeight = 0, Padding = default, IsEnabled = !_library.ReadOnly, VerticalAlignment = VerticalAlignment.Center };
            remove.Content = new FontIcon { Glyph = "\uE711", FontSize = 10 };
            AutomationProperties.SetName(remove, $"{Say("link.remove")}: {name}");
            ToolTipService.SetToolTip(remove, Say("link.remove"));
            remove.Click += (_, _) => RemoveLink(path);

            // האיקס מופיע בריחוף ובמעבר במקלדת
            open.Padding = new(8, 7, 40, 7);
            (remove.HorizontalAlignment, remove.Margin) = (HorizontalAlignment.Right, new(0, 0, 4, 0));
            void Offer(bool on) => (remove.Opacity, remove.IsHitTestVisible) = (on ? 1 : 0, on);
            Offer(false);
            var line = new Grid();
            line.Children.Add(open);
            line.Children.Add(remove);
            line.PointerEntered += (_, _) => Offer(true);
            line.PointerExited += (_, _) => Offer(false);
            remove.GotFocus += (_, _) => Offer(true);
            remove.LostFocus += (_, _) => Offer(false);
            chips.Add(Chip(line));
        }
        LinkRows.Fill(chips);
    }

    private static Button RowButton(FrameworkElement icon, string name, object tag)
    {
        var content = new Grid { ColumnSpacing = 12 };
        content.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        content.ColumnDefinitions.Add(new());
        var text = new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap };
        Grid.SetColumn(text, 1);
        content.Children.Add(icon);
        content.Children.Add(text);
        var button = new Button { Style = (Style)Application.Current.Resources["QuietRowStyle"], Content = content, Tag = tag };
        AutomationProperties.SetName(button, name);
        return button;
    }

    private static Border Chip(Grid line) => new() { CornerRadius = new(4), Child = line };

    private void ShowLinkRow() => LinkRows.Visibility = _project!.Links.Count + _project.Notes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

    // בשורה קודם ההערות ואחריהן הקישורים, והגרירה רק בין פריטים מאותו סוג
    private void MoveChip(int from, int to)
    {
        var notes = _project!.Notes.Count;
        if (from < notes) MoveNote(from, to); else MoveLink(from - notes, to - notes);
    }

    // הקישורים כבר מוצגים בסדר החדש
    private void MoveLink(int from, int to)
    {
        var links = _project!.Links;
        var before = links.ToList();
        var path = links[from];
        links.RemoveAt(from);
        links.Insert(to, path);
        _library.Remember(() => { links.Clear(); links.AddRange(before); });
        _library.Save();
    }

    /// <summary>מה שמוקלד בלי סוג קישור מקבל https. null: אין מה להוסיף.</summary>
    private static string? Typed(string text)
    {
        text = text.Trim();
        if (text.Length == 0 || text.Any(char.IsWhiteSpace)) return null;
        if (Uri.TryCreate(text, UriKind.Absolute, out var file) && file.IsFile) return file.LocalPath;
        // לפני הנקודתיים אין נקודה בסוג קישור, ויש בשם אתר שאחריו מספר שער
        if (text.Contains("://") || Regex.IsMatch(text, "^(?!localhost:)[a-z][a-z0-9+-]+:", RegexOptions.IgnoreCase)) return Links.Site(text) is null ? null : text;
        var full = "https://" + text;
        return Links.Site(full) is { } uri && (uri.Host.Contains('.') || uri.Host == "localhost") ? full : null;
    }

    private static async Task ShowIconAsync(Grid place, string path)
    {
        // כשמבקשים כמה אייקונים יחד Windows לא תמיד מחזיר בפעם הראשונה, ולכן מנסים שוב
        for (var attempt = 0; attempt < 3; attempt++)
        {
            if (attempt > 0) await Task.Delay(500 * attempt);
            try
            {
                using var picture = Directory.Exists(path)
                    ? await (await StorageFolder.GetFolderFromPathAsync(path)).GetThumbnailAsync(ThumbnailMode.ListView, 16, ThumbnailOptions.UseCurrentScale)
                    : await (await StorageFile.GetFileFromPathAsync(path)).GetThumbnailAsync(ThumbnailMode.ListView, 16, ThumbnailOptions.UseCurrentScale);
                if (picture is null) continue;
                var source = new BitmapImage();
                await source.SetSourceAsync(picture);
                place.Children.Clear();
                place.Children.Add(new Image { Width = 16, Height = 16, Stretch = Stretch.Uniform, Source = source });
                return;
            }
            // קובץ שלא נמצא או שאין אליו גישה נשאר עם הסמל הכללי
            catch (Exception ex) when (ex is FileNotFoundException or UnauthorizedAccessException or ArgumentException) { return; }
            catch (Exception ex) when (ex is IOException or System.Runtime.InteropServices.COMException)
            {
                AppInfo.Log.Write($"אייקון לא נטען: {ex.GetType().Name} {ex.HResult:X8}");
            }
        }
    }

    private static async Task ShowSiteIconAsync(Grid place, Uri site)
    {
        if (await Icons.ForSiteAsync(site) is not { } data) return;
        try
        {
            var source = new BitmapImage { DecodePixelType = DecodePixelType.Logical, DecodePixelWidth = 16 };
            using var stream = new MemoryStream(data);
            await source.SetSourceAsync(stream.AsRandomAccessStream());
            place.Children.Clear();
            place.Children.Add(new Image { Width = 16, Height = 16, Stretch = Stretch.Uniform, Source = source });
        }
        // תמונה פגומה: נשאר הגלובוס
        catch (Exception ex) when (ex is ArgumentException or System.Runtime.InteropServices.COMException) { }
    }

    private void OpenLink(string path)
    {
        if (AppLink.ProjectId(path) is not null)
        {
            if (Links.Project(_library.Board, path) is null) _shell.ShowProblem(Say("link.deleted")); else OpenLinked?.Invoke(path);
            return;
        }
        if (Links.Site(path) is null && !File.Exists(path) && !Directory.Exists(path)) { _shell.ShowProblem(Say("link.missing")); return; }
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) when (ex is Win32Exception or IOException)
        {
            // ביומן לא נכתב הנתיב
            AppInfo.Log.Write($"פתיחת קישור נכשלה: {ex.GetType().Name}");
            _shell.ShowProblem(Say("link.failed"));
        }
    }

    private void AddLinks(IEnumerable<string> paths)
    {
        var added = paths.Where(p => p.Length > 0 && !_project!.Links.Contains(p, StringComparer.OrdinalIgnoreCase)).Distinct().ToList();
        if (added.Count == 0 || _library.ReadOnly) return;
        var links = _project!.Links;
        links.AddRange(added);
        _library.Remember(() => links.RemoveAll(added.Contains));
        _library.Save();
        ShowLinks();
    }

    private void RemoveLink(string path)
    {
        var links = _project!.Links;
        var at = links.IndexOf(path);
        if (at < 0) return;
        links.RemoveAt(at);
        var notes = _project.LinkNotes;
        notes.Remove(path, out var note);
        _library.Remember(() =>
        {
            links.Insert(Math.Min(at, links.Count), path);
            if (note is not null) notes[path] = note;
        });
        _library.Save();
        ShowLinks();
    }

    private void Attach_Click(object sender, RoutedEventArgs args)
    {
        var menu = Menus.New();
        menu.Add("note", !_library.ReadOnly, () => OpenNote(new()));
        menu.Add("link.file", !_library.ReadOnly, () => _ = AddFileAsync());
        menu.Add("link.folder", !_library.ReadOnly, () => _ = AddFolderAsync());
        menu.Add("link.site", !_library.ReadOnly, () => _ = AddSiteAsync());
        menu.Add("picture", !_library.ReadOnly, () => _ = ChoosePictureAsync());
        menu.ShowAt(AttachButton);
    }

    private async Task AddFileAsync()
    {
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, _window);
        AddLinks((await picker.PickMultipleFilesAsync()).Select(f => f.Path));
    }

    /// <summary>מטלות שנוספו או השתנו מבחוץ. שדות המטלה הפתוחה מתמלאים מחדש רק אם היא עצמה השתנתה.</summary>
    public void TakeIn(IReadOnlyList<TaskItem> tasks)
    {
        Refresh();
        if (_open is not null && tasks.Contains(_open)) Fill(_open);
    }

    // ---- תמונה

    /// <summary>שינוי מבחוץ בקישורים או בתמונה של הפרויקט שמוצג.</summary>
    public void RefreshProject()
    {
        ShowLinks();
        ShowPicture();
        _filled |= HasDetails;
        ShowDetails();
    }

    private void ShowPicture()
    {
        var path = _project!.Picture;
        // תמונה שנמחקה או הועברה לא מוצגת, והמיקום נשאר שמור
        var there = path is not null && File.Exists(path);
        PictureButton.Visibility = there ? Visibility.Visible : Visibility.Collapsed;
        PictureImage.Source = there ? new BitmapImage(new Uri(path!)) { DecodePixelType = DecodePixelType.Logical, DecodePixelWidth = 400 } : null;
        if (there) ToolTipService.SetToolTip(PictureButton, path);
    }

    private async Task ChoosePictureAsync()
    {
        var picker = new FileOpenPicker();
        foreach (var type in Pictures) picker.FileTypeFilter.Add(type);
        InitializeWithWindow.Initialize(picker, _window);
        if (await picker.PickSingleFileAsync() is { } file) SetPicture(file.Path);
    }

    private void SetPicture(string? path)
    {
        var (project, before) = (_project!, _project!.Picture);
        if (_library.ReadOnly || path == before) return;
        project.Picture = path;
        _library.Remember(() => project.Picture = before);
        _library.Save();
        ShowPicture();
    }

    /// <summary>תמונה נפתחת בחלונית בתוך התוכנה. כל דבר אחר, ותמונה שלא נטענת, נפתחים כמו בסייר.</summary>
    private async Task ViewAsync(string path)
    {
        if (_shell.Asking) return;
        if (!Pictures.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase) || !File.Exists(path)) { OpenLink(path); return; }
        var source = new BitmapImage();
        try
        {
            using var stream = new MemoryStream(await File.ReadAllBytesAsync(path));
            await source.SetSourceAsync(stream.AsRandomAccessStream());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Runtime.InteropServices.COMException) { OpenLink(path); return; }
        if (_shell.Asking || XamlRoot is null) return;
        // התמונה ממלאת את החלון, ולא גדלה מעבר לגודל שלה
        var (room, scale) = (XamlRoot.Size, XamlRoot.RasterizationScale);
        var picture = new Image { Source = source, Stretch = Stretch.Uniform, MaxWidth = Math.Min(room.Width - 120, source.PixelWidth / scale), MaxHeight = Math.Min(room.Height - 200, source.PixelHeight / scale) };
        AutomationProperties.SetName(picture, Say("picture"));
        var dialog = _shell.NewDialog("", "", Say("kit.close"));
        (dialog.Title, dialog.Content, dialog.PrimaryButtonText) = (null, picture, Say("picture.open"));
        (dialog.Resources["ContentDialogMaxWidth"], dialog.Resources["ContentDialogMaxHeight"]) = (room.Width - 48, room.Height - 48);
        CloseOutside(dialog, picture);
        if (await _shell.AskAsync(dialog) == ContentDialogResult.Primary) OpenLink(path);
    }

    /// <summary>לחיצה מחוץ לתמונה סוגרת אותה, חוץ מלחיצה על הכפתורים. הרקע הכהה עצמו לא מקבל לחיצות, ולכן השטח השקוף של החלון קולט אותן.</summary>
    private static void CloseOutside(ContentDialog dialog, Image picture)
    {
        // ב-Opened השטח הזה עוד לא נבנה. לא LayoutRoot שבתוכו, כי את הרקע שלו החלון מאפס
        picture.Loaded += (_, _) =>
        {
            for (DependencyObject? at = picture; at is not null; at = VisualTreeHelper.GetParent(at))
                if (at is Border { Name: "Container" } all) all.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        };
        dialog.Tapped += (_, args) =>
        {
            for (var at = args.OriginalSource as DependencyObject; at is not null && at != dialog; at = VisualTreeHelper.GetParent(at))
                if (at == picture || at is ButtonBase) return;
            dialog.Hide();
        };
    }

    private void Picture_Click(object sender, RoutedEventArgs args)
    {
        if (_project?.Picture is { } path) _ = ViewAsync(path);
    }

    private void Picture_Menu(UIElement sender, ContextRequestedEventArgs args)
    {
        var menu = Menus.New();
        menu.Add("picture.remove", !_library.ReadOnly, () => SetPicture(null));
        args.Handled = true;
        menu.ShowAt(PictureButton);
    }

    private async Task AddFolderAsync()
    {
        var picker = new FolderPicker();
        picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, _window);
        if (await picker.PickSingleFolderAsync() is { } folder) AddLinks([folder.Path]);
    }

    /// <summary>השם נשמר ב-LinkNotes. ריק, או השם הרגיל של הקישור: בלי שם משלו.</summary>
    private void SetLinkName(string path, string text)
    {
        var (notes, note) = (_project!.LinkNotes, text.Trim());
        if (note == Links.Name(_library.Board, path, null)) note = "";
        var before = notes.GetValueOrDefault(path);
        if (note == (before ?? "")) return;
        if (note.Length > 0) notes[path] = note; else notes.Remove(path);
        _library.Remember(() => { if (before is null) notes.Remove(path); else notes[path] = before; });
        _library.Save();
        ShowLinks();
    }

    private async Task RenameLinkAsync(string path)
    {
        if (_shell.Asking) return;
        var (usual, name) = (Links.Name(_library.Board, path, null), _project!.LinkNotes.GetValueOrDefault(path));
        // שדה של שורה אחת חותך את השאר, ולכן מה שנכתב בגרסה קודמת בכמה שורות נפתח בכמה שורות
        var lines = name?.AsSpan().IndexOfAny('\r', '\n') >= 0;
        var box = new TextBox { AcceptsReturn = lines, TextWrapping = lines ? TextWrapping.Wrap : TextWrapping.NoWrap, MinWidth = 320, MaxHeight = 120, MaxLength = 500, PlaceholderText = usual, Text = name ?? usual };
        AutomationProperties.SetName(box, Say("name"));
        Carets.AtEnd(box);
        var dialog = _shell.NewDialog(Say("link.rename"), "", Say("kit.cancel"));
        (dialog.Content, dialog.PrimaryButtonText, dialog.DefaultButton) = (box, Say("save"), ContentDialogButton.Primary);
        if (await _shell.AskAsync(dialog) == ContentDialogResult.Primary) SetLinkName(path, box.Text);
    }

    private async Task AddSiteAsync()
    {
        if (_shell.Asking) return;
        var box = new TextBox { PlaceholderText = Say("link.site"), MinWidth = 320 };
        var dialog = _shell.NewDialog(Say("link.site"), "", Say("kit.cancel"));
        var name = new TextBox { PlaceholderText = Say("name"), MaxLength = 500 };
        Carets.AtEnd(box, name);
        AutomationProperties.SetName(name, Say("name"));
        var fields = new StackPanel { Spacing = 8 };
        fields.Children.Add(box);
        fields.Children.Add(name);
        (dialog.Content, dialog.PrimaryButtonText, dialog.DefaultButton, dialog.IsPrimaryButtonEnabled) = (fields, Say("main.add"), ContentDialogButton.Primary, false);
        AutomationProperties.SetName(box, Say("link.site"));
        box.TextChanged += (_, _) =>
        {
            // כתובת נקראת משמאל לימין, ושדה ריק מיושר כמו שאר החלון
            box.FlowDirection = box.Text.Length > 0 ? FlowDirection.LeftToRight : FlowDirection.RightToLeft;
            dialog.IsPrimaryButtonEnabled = Typed(box.Text) is not null;
        };
        // כתובת שהועתקה כבר ממתינה בשדה, ומסומנת כדי שאפשר יהיה להקליד במקומה
        dialog.Opened += async (_, _) =>
        {
            box.Focus(FocusState.Programmatic);
            try
            {
                var clipboard = Clipboard.GetContent();
                if (!clipboard.Contains(StandardDataFormats.Text)) return;
                var copied = (await clipboard.GetTextAsync()).Trim();
                // רק מה שנראה בבירור כקישור, ולא כל טקסט עם נקודתיים
                if (box.Text.Length > 0 || Typed(copied) is null || !(copied.Contains("://") || copied.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))) return;
                box.Text = copied;
                box.SelectAll();
            }
            // לוח שתפוס על ידי תוכנה אחרת: השדה נשאר ריק
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException) { }
        };
        if (await _shell.AskAsync(dialog) == ContentDialogResult.Primary && Typed(box.Text) is { } address)
        {
            AddLinks([address]);
            if (name.Text.Trim().Length > 0) SetLinkName(address, name.Text);
        }
    }

    private void Links_DragOver(object sender, DragEventArgs args)
    {
        if (args.DataView.Contains(StandardDataFormats.StorageItems) || args.DataView.Contains(StandardDataFormats.WebLink)) args.AcceptedOperation = DataPackageOperation.Link;
    }

    private async void Links_Drop(object sender, DragEventArgs args)
    {
        List<string> dropped = [];
        if (args.DataView.Contains(StandardDataFormats.StorageItems)) dropped.AddRange((await args.DataView.GetStorageItemsAsync()).Select(i => i.Path));
        // קישור שנגרר מהדפדפן
        else if (args.DataView.Contains(StandardDataFormats.WebLink)) dropped.Add((await args.DataView.GetWebLinkAsync()).AbsoluteUri);
        if (dropped.Count == 0) return;
        AddLinks(dropped);
        // רואים שהקובץ נוסף, גם כשהפרטים היו סגורים
        ShowProject();
    }
}
