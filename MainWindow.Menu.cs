using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Matalot;

/// <summary>
/// השורות של הפרויקטים והקבוצות בתפריט הצד. התפריט שטוח: קבוצה היא שורת כותרת, והפרויקטים שלה הם השורות שאחריה.
/// קבוצה קיימת כל עוד יש בה פרויקט, והמקום שלה הוא המקום של הראשון שבה.
/// </summary>
public sealed partial class MainWindow
{
    private sealed record Group(string Name);

    // השורה הנגררת: פרויקט, או קבוצה שזזה עם כל מה שבה
    private object? _dragged;
    private bool _toggling;

    /// <summary>מה שמופיע בתפריט, לפי הסדר: Project או Group.</summary>
    private List<object> Layout()
    {
        List<object> rows = [];
        HashSet<string> seen = [];
        var shown = _library.Board.Projects.Where(p => !p.Archived).ToList();
        foreach (var project in shown)
        {
            if (project.Group is not { } group) rows.Add(project);
            else if (seen.Add(group))
            {
                rows.Add(new Group(group));
                rows.AddRange(shown.Where(p => p.Group == group));
            }
        }
        return rows;
    }

    // ---- פרויקט חדש מהכותרת "פרויקטים", בלי לגלול לסוף תפריט ארוך

    private bool _overHeader;

    private readonly Button _addProject = new()
    {
        Style = (Style)Application.Current.Resources["QuietIconButtonStyle"], Content = new FontIcon { Glyph = "\uE710", FontSize = 12 },
        Width = 32, Height = 28, MinWidth = 0, MinHeight = 0, Padding = default, Margin = new(0, 0, 8, 0),
        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Opacity = 0,
    };

    /// <summary>התבנית של הכותרת מציגה רק טקסט, ולכן הכפתור נכנס אליה אחרי שנטענה. הוא מופיע בריחוף ובמעבר במקלדת, וכל עוד אין פרויקטים הוא מוצג תמיד.</summary>
    private void ProjectsHeader_Loaded(object sender, RoutedEventArgs args)
    {
        if (_addProject.Parent is not null || Named(ProjectsHeader, "InnerHeaderGrid") is not Grid row) return;
        AutomationProperties.SetName(_addProject, Say("project.new"));
        ToolTipService.SetToolTip(_addProject, Say("project.new"));
        ShowAdd();
        // לכל רוחב התפריט, אחרת הכפתור יושב על הכותרת
        row.HorizontalAlignment = HorizontalAlignment.Stretch;
        row.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
        row.PointerEntered += (_, _) => { _overHeader = true; ShowAdd(); };
        row.PointerExited += (_, _) => { _overHeader = false; ShowAdd(); };
        _addProject.GotFocus += (_, _) => ShowAdd();
        _addProject.LostFocus += (_, _) => ShowAdd();
        _addProject.Click += (_, _) => _ = NewProjectAsync();
        // בתפריט מצומצם הכותרת לא מוצגת
        void Fit() => _addProject.Visibility = Nav.IsPaneOpen ? Visibility.Visible : Visibility.Collapsed;
        Nav.RegisterPropertyChangedCallback(NavigationView.IsPaneOpenProperty, (_, _) => Fit());
        Fit();
        Grid.SetColumnSpan(_addProject, Math.Max(1, row.ColumnDefinitions.Count));
        row.Children.Add(_addProject);
    }

    /// <summary>שקיפות ולא הסתרה, כדי שהמקלדת וקורא מסך יגיעו לכפתור.</summary>
    private void ShowAdd() => _addProject.Opacity = _overHeader || _addProject.FocusState == FocusState.Keyboard || !MenuRows().Any() ? 1 : 0;

    private bool IsClosed(string group) => _settings.ClosedGroups.Contains(group);

    private IEnumerable<NavigationViewItem> MenuRows() => Nav.MenuItems.OfType<NavigationViewItem>().Where(i => i.Tag is Project or Group);

    /// <summary>null: הפרויקט בארכיון.</summary>
    private NavigationViewItem? ItemOf(Project project) => MenuRows().FirstOrDefault(i => ReferenceEquals(i.Tag, project));

    // שורה מחליפה תוכן כשהסדר משתנה, ולכן זוכרים את הפרויקט ולא את השורה
    private static object? Target(object? item) => item is NavigationViewItem { Tag: Project project } ? project : item;
    private object? Row(object? target) => target is Project project ? ItemOf(project) : target;

    /// <summary>
    /// מתאים את התפריט לפרויקטים ולקבוצות. השורות נשארות במקומן ורק מה שכתוב בהן מתחלף:
    /// הוצאה והכנסה של שורה מקפיצה את כל התפריט.
    /// </summary>
    private void SyncMenu()
    {
        var layout = Layout();
        // הפרויקט הפתוח נמחק או עבר לארכיון
        if (!_moving && Target(Nav.SelectedItem) is Project open && !layout.Contains(open)) Nav.SelectedItem = TasksItem;
        var (before, chosen, dragging) = (Nav.SelectedItem, Target(Nav.SelectedItem), _moving);
        _moving = true;
        StandStill();
        var rows = MenuRows().ToList();
        foreach (var extra in rows.Skip(layout.Count)) Nav.MenuItems.Remove(extra);
        for (var i = 0; i < layout.Count; i++)
        {
            if (i >= rows.Count)
            {
                rows.Add(NewRow());
                Fill(rows[i], layout[i]);
                Nav.MenuItems.Add(rows[i]);
            }
            else if (!Equals(rows[i].Tag, layout[i])) Fill(rows[i], layout[i]);
        }
        ShowAdd();
        if (!dragging)
        {
            // אחרי גרירה הבחירה חוזרת רק כשהשורות שוב ניתנות לבחירה
            if (chosen is Project) Nav.SelectedItem = Row(chosen);
            if (!ReferenceEquals(before, Nav.SelectedItem)) StopMark(before, Nav.SelectedItem);
        }
        _moving = dragging;
        ShowGroups(chosen as Project);
        if (dragging) return;
        // פרויקט שהוחזר בזמן שהוא פתוח מתוך הארכיון ממשיך במקום הרגיל שלו
        if (_fromArchive is { Archived: false } returned && ItemOf(returned) is { } back) Nav.SelectedItem = back;
        _search?.Show(SearchBox.Text);
    }

    /// <summary>
    /// התפריט של Windows מחליק כל שורה שהמקום שלה השתנה. כאן השורה רק החליפה תוכן, וההזחה של פרויקט שבקבוצה
    /// הייתה נראית כשורה שזזה הצידה וחוזרת. בפתיחה ובסגירה של קבוצה ההחלקה נשארת.
    /// </summary>
    private async void StandStill()
    {
        var held = MenuRows().Select(i => Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(i)).Where(v => v.ImplicitAnimations is not null).Select(v => (Visual: v, Moves: v.ImplicitAnimations)).ToList();
        if (held.Count == 0) return;
        foreach (var (visual, _) in held) visual.ImplicitAnimations = null;
        // המקום החדש נקבע רק כשהמסך מצויר
        await Task.Delay(100);
        foreach (var (visual, moves) in held) visual.ImplicitAnimations = moves;
    }

    private NavigationViewItem NewRow()
    {
        var item = new NavigationViewItem();
        item.ContextRequested += (_, args) =>
        {
            args.Handled = true;
            if (item.Tag is Project project) ProjectMenu(project).ShowAt(item);
            else if (item.Tag is Group group) GroupMenu(group.Name).ShowAt(item);
        };
        return item;
    }

    private void Fill(NavigationViewItem item, object row)
    {
        item.Tag = row;
        if (row is Project project)
        {
            (item.Content, item.Icon) = (project.Name, IconOf(project));
            // בזמן גרירה אף שורה לא נבחרת, ובסופה כולן חוזרות להיבחר
            if (!item.SelectsOnInvoked && _dragged is null) item.SelectsOnInvoked = true;
        }
        else
        {
            item.Content = ((Group)row).Name;
            item.SelectsOnInvoked = false;
        }
    }

    /// <summary>פתיחה וסגירה של קבוצות. בקבוצה סגורה נשאר גלוי רק הפרויקט הפתוח.</summary>
    private void ShowGroups(Project? open)
    {
        foreach (var item in MenuRows())
        {
            if (item.Tag is Group group)
            {
                var closed = IsClosed(group.Name);
                // בעברית החץ של קבוצה סגורה מצביע שמאלה, אל תחילת השם
                var glyph = closed ? "\uE76B" : "\uE70D";
                if (item.Icon is not FontIcon { FontSize: 12 } arrow) item.Icon = new FontIcon { Glyph = glyph, FontSize = 12 };
                else if (arrow.Glyph != glyph) arrow.Glyph = glyph;
                (item.Visibility, item.Margin) = (Visibility.Visible, default);
            }
            else if (item.Tag is Project project)
            {
                item.Visibility = project.Group is not { } home || project == open || !IsClosed(home) ? Visibility.Visible : Visibility.Collapsed;
                // בתפריט מצומצם רואים רק אייקונים, ואין מקום להזחה
                item.Margin = project.Group is not null && Nav.IsPaneOpen ? new(16, 0, 0, 0) : default;
            }
        }
        ShowCounts();
    }

    // ---- מספר המטלות הפתוחות

    /// <summary>ליד כל רשימה שיש בה מטלות, ובקבוצה סגורה הסכום שלה. בפרויקט נעול לא, כי התוכן שלו חסוי.</summary>
    private void ShowCounts()
    {
        var open = _library.Board.Tasks.Where(t => !t.Done).ToLookup(t => t.ProjectId ?? "");
        int Of(Project project) => project.Lock is null ? open[project.Id].Count() : 0;
        ShowCount(TasksItem, open[""].Count());
        foreach (var item in MenuRows())
        {
            if (item.Tag is Project project) ShowCount(item, Of(project));
            else if (item.Tag is Group group) ShowCount(item, IsClosed(group.Name) ? _library.Board.Projects.Where(p => !p.Archived && p.Group == group.Name).Sum(Of) : 0);
        }
    }

    private void ShowCount(NavigationViewItem item, int count)
    {
        // בתפריט מצומצם רואים רק אייקונים
        if (_settings.HideCounts || !Nav.IsPaneOpen) count = 0;
        if (count == 0) item.InfoBadge = null;
        else if (item.InfoBadge is { } badge) badge.Value = count;
        else item.InfoBadge = new InfoBadge { Style = (Style)Application.Current.Resources["CountStyle"], Value = count };
        var status = item.Tag is Group group ? Say(IsClosed(group.Name) ? "group.closed" : "group.open") : "";
        AutomationProperties.SetItemStatus(item, string.Join(", ", new[] { status, count > 0 ? Say("count.open", ("count", count)) : "" }.Where(p => p.Length > 0)));
    }

    private void SetClosed(string group, bool closed)
    {
        if (closed == IsClosed(group)) return;
        if (closed) _settings.ClosedGroups.Add(group); else _settings.ClosedGroups.Remove(group);
        Settings.Save(_settings);
    }

    private void ToggleGroup(string group)
    {
        // קורא מסך "בוחר" את השורה, והתפריט מדווח אז פעמיים על אותה לחיצה
        if (_toggling) return;
        _toggling = true;
        DispatcherQueue.TryEnqueue(() =>
        {
            _toggling = false;
            SetClosed(group, !IsClosed(group));
            ShowGroups(Target(Nav.SelectedItem) as Project);
        });
    }

    // ---- שינוי הסדר והקבוצות

    /// <summary>
    /// מסדר את מה שבתפריט לפי next, וזוכר איך לבטל. פרויקטים שבארכיון נשארים במקומם ברשימה;
    /// archived: הקבוצה החדשה שלהם, כשקבוצה משנה שם או מתבטלת.
    /// </summary>
    private void Arrange(IEnumerable<(Project Project, string? Group)> next, Func<string?, string?>? archived = null)
    {
        var projects = _library.Board.Projects;
        var before = projects.Select(p => (Project: p, p.Group)).ToList();
        var queue = new Queue<(Project Project, string? Group)>(next);
        for (var i = 0; i < before.Count; i++)
        {
            var project = before[i].Project;
            if (project.Archived) { if (archived is not null) project.Group = archived(project.Group); }
            else
            {
                var (place, group) = queue.Dequeue();
                projects[i] = place;
                place.Group = group;
            }
        }
        // הכתיבה לדיסק רגע אחרי השחרור, כדי שלא תעצור את התנועה
        _library.SaveSoon();
        SyncMenu();
        _library.Remember(() =>
        {
            // פרויקט שנוסף אחרי השינוי נשאר בסוף, ופרויקט שנמחק לא חוזר
            var now = projects.ToList();
            projects.Clear();
            projects.AddRange(before.Select(b => b.Project).Where(now.Contains).Concat(now.Except(before.Select(b => b.Project))));
            foreach (var (project, group) in before) project.Group = group;
            SyncMenu();
        });
    }

    private List<(Project Project, string? Group)> InOrder() => [.. Layout().OfType<Project>().Select(p => (p, p.Group))];

    /// <summary>לסוף הקבוצה. group ריק: אל מחוץ לקבוצה, מיד אחריה. open: הקבוצה נפתחת, כדי שיראו לאן הפרויקט עבר.</summary>
    private void SetGroup(Project project, string? group, bool open = true)
    {
        if (project.Group == group) return;
        var next = InOrder();
        var at = next.FindIndex(n => n.Project == project);
        next.RemoveAt(at);
        var last = next.FindLastIndex(n => n.Group == (group ?? project.Group));
        next.Insert(last < 0 ? at : last + 1, (project, group));
        if (group is not null && open) SetClosed(group, false);
        Arrange(next);
    }

    private async Task NewGroupAsync(Project project)
    {
        if (await AskNameAsync(Say("group.new")) is { } name) SetGroup(project, name);
    }

    private void RenameGroup(string group)
    {
        // בתפריט מצומצם השם לא מוצג
        Nav.IsPaneOpen = true;
        // אחרי שהתפריט הקופץ נסגר, אחרת הוא לוקח את הסמן חזרה
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (MenuRows().FirstOrDefault(i => i.Tag is Group g && g.Name == group) is not { } row || Named(row, "ContentPresenter") is not FrameworkElement at) return;
            InPlace.Edit(Shell, at, row, group, 14, name => RenameGroup(group, name));
        });
    }

    private void RenameGroup(string group, string name)
    {
        string? Renamed(string? old) => old == group ? name : old;
        SetClosed(name, IsClosed(group));
        SetClosed(group, false);
        Arrange(InOrder().Select(n => (n.Project, Renamed(n.Group))), Renamed);
    }

    /// <summary>הפרויקטים שבה נשארים, באותו מקום.</summary>
    private void RemoveGroup(string group)
    {
        string? Removed(string? old) => old == group ? null : old;
        SetClosed(group, false);
        Arrange(InOrder().Select(n => (n.Project, Removed(n.Group))), Removed);
    }

    private MenuFlyout GroupMenu(string group)
    {
        var menu = Menus.New();
        menu.Add("project.rename", !_library.ReadOnly, () => RenameGroup(group));
        menu.Add("group.remove", !_library.ReadOnly, () => RemoveGroup(group));
        return menu;
    }

    /// <summary>בלי קבוצות זו שורה אחת, ואחרת תפריט עם הקבוצות שיש.</summary>
    private void AddGroupChoice(MenuFlyout menu, Project project)
    {
        var groups = Layout().OfType<Group>().Select(g => g.Name).ToList();
        if (groups.Count == 0) { menu.Add("group.new", !_library.ReadOnly, () => _ = NewGroupAsync(project)); return; }
        var choice = new MenuFlyoutSubItem { Text = Say("group"), IsEnabled = !_library.ReadOnly };
        foreach (var group in groups)
        {
            var item = new ToggleMenuFlyoutItem { Text = group, IsChecked = project.Group == group };
            // לחיצה על הקבוצה המסומנת מוציאה ממנה
            item.Click += (_, _) => SetGroup(project, project.Group == group ? null : group);
            choice.Items.Add(item);
        }
        choice.Items.Add(new MenuFlyoutSeparator());
        if (project.Group is not null)
        {
            var leave = new MenuFlyoutItem { Text = Say("group.leave") };
            leave.Click += (_, _) => SetGroup(project, null);
            choice.Items.Add(leave);
        }
        var create = new MenuFlyoutItem { Text = Say("group.new") };
        create.Click += (_, _) => _ = NewGroupAsync(project);
        choice.Items.Add(create);
        menu.Items.Add(choice);
    }

    // ---- גרירה

    private List<NavigationViewItem> VisibleRows() => [.. MenuRows().Where(i => i.Visibility == Visibility.Visible)];

    // קבוצה זזה בין השורות הראשיות, ופרויקט בין כל השורות
    private List<NavigationViewItem> DragRows(object dragged) =>
        dragged is Group ? [.. VisibleRows().Where(i => i.Tag is Group or Project { Group: null })] : VisibleRows();

    private (IReadOnlyList<FrameworkElement>, int)? PressedRow(FrameworkElement element)
    {
        if (element is not NavigationViewItem { Tag: Project or Group } item) return null;
        var rows = DragRows(item.Tag);
        return (rows, rows.IndexOf(item));
    }

    /// <summary>כשגוררים קבוצה, הפרויקטים שלה זזים איתה.</summary>
    private IReadOnlyList<FrameworkElement> RowsUnder(FrameworkElement row, FrameworkElement pressed) =>
        pressed is NavigationViewItem { Tag: Group } && row is NavigationViewItem { Tag: Group group } ? [.. VisibleRows().Where(i => i.Tag is Project p && p.Group == group.Name)] : [];

    private void MoveRow(int from, int to)
    {
        if (_dragged is not { } dragged) return;
        var rows = DragRows(dragged).Select(i => i.Tag).ToList();
        rows.RemoveAt(from);
        rows.Insert(to, dragged);
        var now = InOrder();
        if (dragged is Group)
        {
            Arrange(rows.SelectMany(row => row is Group g ? now.Where(n => n.Group == g.Name) : [((Project)row, null)]));
            return;
        }
        var project = (Project)dragged;
        var home = HomeAt(rows, to, project);
        List<(Project, string?)> next = [];
        foreach (var row in rows)
        {
            if (ReferenceEquals(row, project)) next.Add((project, home));
            // מה שבקבוצה סגורה אינו על המסך, ונכנס יחד עם הכותרת שלה
            else if (row is Group g) { if (IsClosed(g.Name)) next.AddRange(now.Where(n => n.Group == g.Name && n.Project != project)); }
            else if (row is Project other && (other.Group is null || !IsClosed(other.Group))) next.Add((other, other.Group));
        }
        Arrange(next);
    }

    /// <summary>הקבוצה לפי המקום: בין שורות של קבוצה פתוחה, בתוכה. אחרי האחרונה שלה נשאר בפנים רק מי שכבר היה בה.</summary>
    private string? HomeAt(List<object> rows, int at, Project project)
    {
        var above = at == 0 ? null : rows[at - 1] is Group header ? header.Name : ((Project)rows[at - 1]).Group;
        if (above is null || above == project.Group) return above;
        return !IsClosed(above) && at + 1 < rows.Count && rows[at + 1] is Project below && below.Group == above ? above : null;
    }
}
