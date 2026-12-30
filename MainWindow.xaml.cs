using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;
using WinRT.Interop;
using Windows.System;
using Matalot.Pages;

namespace Matalot;

public sealed partial class MainWindow : Window
{
    private readonly AppSettings _settings = Settings.Load();
    private readonly Library _library;
    private readonly SettingsPage _options;
    private readonly bool _ready;
    private TasksPage? _page;
    private SearchPage? _search;
    // לאן חוזרים כשמנקים את החיפוש
    private (object? Item, Project? FromArchive) _beforeSearch;
    private bool _leaving;
    // חלון שלא בשימוש חמש דקות נועל את מה שפתוח
    private readonly DispatcherTimer _away = new() { Interval = TimeSpan.FromMinutes(5) };
    private bool _updating;
    // "היום" ו"מחר" מתחלפים בחצות גם כשהתוכנה פתוחה
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(30) };
    private DateOnly _today = Dates.Today;
    private Inbox? _inbox;
    // כמה קבצים שמגיעים יחד נקלטים בפעם אחת, ובזמן שחלון פתוח הקליטה מחכה
    private readonly DispatcherTimer _arrived = new() { Interval = TimeSpan.FromMilliseconds(500) };
    // בזמן גרירה בתפריט הבחירה לא מחליפה דף: שחרור העכבר בוחר את השורה שנגררה
    private bool _moving;
    private object? _mark, _chosen;
    // פרויקט שנפתח מתוך הארכיון. בתפריט נשאר מסומן הארכיון
    private Project? _fromArchive;

    public MainWindow()
    {
        InitializeComponent();
        ApplyTheme();
        Shell.Attach(this, this, Say("kit.version", ("version", AppInfo.DisplayVersion)));
        Dates.Gregorian = _settings.Gregorian;
        _library = new(Shell);
        _options = new(_settings, ApplyTheme, () => _ = ShowKeysAsync(), () => _ = BackupAsync(), ShowRestore, ShowCounts);
        _addProject.IsEnabled = !_library.ReadOnly;
        Nav.IsPaneOpen = !_settings.PaneClosed;
        SyncMenu();
        ShowToday();
        _library.Saved = () => { ShowToday(); ShowCounts(); };
        // מיד כשהתפריט מתחיל להצטמצם או להיפתח, ולא רק בסוף התנועה
        Nav.RegisterPropertyChangedCallback(NavigationView.IsPaneOpenProperty, (_, _) => ShowGroups(Target(Nav.SelectedItem) as Project));
        _ready = true;
        var title = (TextBlock)Shell.FindName("TitleText");
        title.Tapped += (_, _) =>
        {
            if (Shown is { } project && !_library.ReadOnly) Rename(project, title);
        };
        Carets.AtEnd(SearchBox);
        AddShortcuts();
        if (!_library.ReadOnly) _ = new DragOrder(Nav, PressedRow, MoveRow)
        {
            Under = RowsUnder,
            Takes = (row, dragged) => row is NavigationViewItem { Tag: Group group } && dragged is NavigationViewItem { Tag: Project project } && IsClosed(group.Name) && project.Group != group.Name,
            Took = (_, row) => { if (_dragged is Project project && row is NavigationViewItem { Tag: Group group }) SetGroup(project, group.Name, false); },
            // הפרויקט הפתוח גלוי גם כשהקבוצה שלו סגורה
            Stays = _ => ReferenceEquals(_dragged, _chosen),
            Started = row =>
            {
                _moving = true;
                _dragged = ((NavigationViewItem)row).Tag;
                (_mark, _chosen) = (Nav.SelectedItem, Target(Nav.SelectedItem));
                // שחרור העכבר לא יבחר את השורה הנגררת, כדי שסימון הבחירה לא יקפוץ אליה ובחזרה
                SetSelectable(false);
            },
            Ended = () =>
            {
                // קודם מחזירים את האפשרות לבחור, אחרת שורה שמושבתת לא נבחרת
                SetSelectable(true);
                Nav.SelectedItem = Row(_chosen);
                _moving = false;
                _dragged = null;
                if (!ReferenceEquals(_mark, Nav.SelectedItem)) StopMark(_mark, Nav.SelectedItem);
                ShowGroups(_chosen as Project);
            },
        };
        Nav.SelectedItem = LastList();
        if (_library.ReadOnly) Shell.ShowProblem(Say("main.load.failed"));
        else if (_library.Damaged is { } damaged) Shell.ShowProblem(damaged);
        Closed += (_, _) =>
        {
            _clock.Stop();
            _inbox?.Dispose();
            _page?.EndEdit();
            _library.Close();
        };
        _clock.Tick += (_, _) => CheckDay();
        _clock.Start();
        _arrived.Tick += (_, _) => TakeIn();
        _away.Tick += (_, _) =>
        {
            _away.Stop();
            if (Shell.Asking || _updating) return;
            _page?.EndEdit();
            _library.LockOpen();
            if (Shown is { } project && _library.IsLocked(project)) ShowTasks(project.Name, project);
        };
        Activated += (_, args) =>
        {
            _away.Stop();
            // אחרי מצב שינה, בלי לחכות לשעון
            CheckDay();
            if (args.WindowActivationState == WindowActivationState.Deactivated) _away.Start();
        };
        Shell.Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs args)
    {
        Shell.Loaded -= OnLoaded;
        DispatcherQueue.TryEnqueue(() => _page?.FocusNew());
        // בתפריט ארוך השורה יכולה להיות מתחת למה שרואים
        if (Shown is not null) (Nav.SelectedItem as NavigationViewItem)?.StartBringIntoView();
        _ = Shell.CheckUpdateAsync();
        WatchInbox();
        OpenLink(AppLink.Given);
        var queue = DispatcherQueue;
        AppLink.Listen(link => queue.TryEnqueue(() => { ComeForward(); OpenLink(link); }));
    }

    // ---- קישור מבחוץ (ראו AppLink)

    private void ComeForward()
    {
#if DEBUG
        if (Environment.GetEnvironmentVariable("KIT_DEMO") == "1") return;
#endif
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } window) window.Restore();
        Activate();
        SetForegroundWindow(Handle);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);

    /// <summary>פותח את הפרויקט שבקישור, גם מהארכיון. אם נמחק, המסך נשאר כמו שהוא.</summary>
    private void OpenLink(string link)
    {
        if (Shell.Asking || _updating || _moving) return;
        if (Links.Project(_library.Board, link) is not { } project || project == Shown) return;
        // כמו בחיפוש: כשהתפריט כבר עומד על הארכיון, בחירה חוזרת בו לא הייתה עושה דבר
        var from = Nav.SelectedItem;
        Nav.SelectedItem = null;
        StopMark(from, null);
        OpenResult(new() { Title = "", Project = project });
    }

    private void CheckDay()
    {
        if (_today == Dates.Today) return;
        _today = Dates.Today;
        foreach (var task in _library.Board.Tasks) if (task.Due is not null) task.Changed();
        _page?.NewDay();
    }

    // ---- שינויים מבחוץ (ראו Inbox)

    private void WatchInbox()
    {
        if (_library.ReadOnly) return;
        // הזיהוי של מטלות מגרסה קודמת נשמר, כדי שאפשר יהיה לפנות אליהן מבחוץ
        if (_library.Board.Tasks.Count > 0) _library.Save();
        // ההודעה על קובץ חדש מגיעה מתהליכון אחר, ושם אסור לגשת לחלון
        var queue = DispatcherQueue;
        try { _inbox = new(() => queue.TryEnqueue(() => _arrived.Start())); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppInfo.Log.Write("תיקיית הקליטה לא נפתחה", ex); }
        _arrived.Start();
    }

    private void TakeIn()
    {
        if (Shell.Asking || _updating || _moving) return;
        _arrived.Stop();
        try
        {
            foreach (var file in Inbox.Waiting())
            {
                // קובץ שלא נקרא נשאר בצד, ולא נקרא שוב
                if (TaskStore.Read(file) is not { } incoming) { File.Move(file, file + ".failed", true); continue; }
                var (added, changed, tasks) = Inbox.Merge(_library.Board, incoming);
                if (added.Count + changed.Count > 0) SyncMenu();
                foreach (var project in changed) ShowIcon(project);
                if (Shown is { } shown && changed.Contains(shown)) _page?.RefreshProject();
                if (tasks.Count + added.Count > 0) _page?.TakeIn(tasks);
                _search?.Show(SearchBox.Text);
                // נמחק רק אחרי שמה שבו נשמר
                if (added.Count + changed.Count + tasks.Count > 0 && !_library.Save()) return;
                File.Delete(file);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppInfo.Log.Write($"קליטת שינויים נכשלה: {ex.GetType().Name}"); }
    }

    // ---- דפים

    /// <summary>מי שלא משתמש בתאריכים לא רואה את הדף. כשהוא פתוח הוא נשאר גם אם התרוקן.</summary>
    private void ShowToday()
    {
        var show = ReferenceEquals(Nav.SelectedItem, TodayItem) || _library.UsesDates ? Visibility.Visible : Visibility.Collapsed;
        if (TodayItem.Visibility != show) TodayItem.Visibility = show;
    }

    /// <summary>הרשימה שהייתה פתוחה בפעם הקודמת, או המטלות הכלליות אם היא כבר לא בתפריט.</summary>
    private NavigationViewItem LastList()
    {
        if (_settings.LastList == AppSettings.Today && _library.UsesDates) return TodayItem;
        return MenuRows().FirstOrDefault(i => i.Tag is Project p && p.Id == _settings.LastList) ?? TasksItem;
    }

    // הארכיון וההגדרות אינם רשימה, ולא נזכרים
    private void RememberList(object item)
    {
        if (_library.ReadOnly || ReferenceEquals(item, SettingsItem) || ReferenceEquals(item, ArchiveItem)) return;
        var list = Target(item) is Project project ? project.Id : ReferenceEquals(item, TodayItem) ? AppSettings.Today : "";
        if (_settings.LastList == list) return;
        _settings.LastList = list;
        Settings.Save(_settings);
    }

    /// <summary>הפרויקט שעל המסך. null: היום, המטלות, הארכיון או ההגדרות.</summary>
    private Project? Shown => _fromArchive ?? (Nav.SelectedItem as NavigationViewItem)?.Tag as Project;

    private void Nav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (_moving) return;
        _page?.EndEdit();
        _library.Flush();
        _page = null;
        (_fromArchive, Shell.HeaderStart) = (null, null);
        // יציאה מפרויקט נעול נועלת אותו
        _library.LockOpen(Target(args.SelectedItem) as Project);
        ShowGroups(Target(args.SelectedItem) as Project);
        ShowToday();
        // בזמן חיפוש אין בחירה בתפריט, והדף שלו מוצג ב-Search_TextChanged
        if (args.SelectedItem is null) return;
        // חזרה לשורה שממנה יצא החיפוש: בעיני התפריט הפס שלה מעולם לא ירד
        if (ReferenceEquals(Target(args.SelectedItem), _beforeSearch.Item)) StopMark(null, args.SelectedItem);
        _beforeSearch = default;
        EndSearch();
        RememberList(args.SelectedItem);
        if (ReferenceEquals(args.SelectedItem, SettingsItem)) Shell.ShowPage(Say("settings"), _options, settings: true);
        else if (ReferenceEquals(args.SelectedItem, ArchiveItem)) ShowArchive();
        else if (args.SelectedItem is NavigationViewItem { Tag: Project project }) ShowTasks(project.Name, project);
        else if (ReferenceEquals(args.SelectedItem, TodayItem)) ShowTasks(Say("date.today"), null, true);
        else ShowTasks(Say("main.general"), null);
    }

    // ---- חיפוש

    private void Search_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (SearchBox.Text.Trim().Length == 0)
        {
            if (_search is not null) LeaveSearch();
            return;
        }
        if (Shell.Asking || _updating) return;
        if (_search is null)
        {
            var from = Nav.SelectedItem;
            _beforeSearch = (Target(from), _fromArchive);
            Nav.SelectedItem = null;
            StopMark(from, null);
            _search = new(_library, OpenResult);
            Shell.ShowPage(Say("search"), _search);
        }
        _search.Show(SearchBox.Text);
    }

    /// <summary>ניקוי השדה מחזיר לדף שממנו התחילו, והסמן נשאר בשדה.</summary>
    private void LeaveSearch()
    {
        _search = null;
        _leaving = true;
        var (item, project) = _beforeSearch;
        // הפרויקט יכול להימחק או לעבור לארכיון בינתיים
        Nav.SelectedItem = Row(item) ?? TasksItem;
        if (project is { Archived: true } && _library.Board.Projects.Contains(project)) OpenArchived(project);
        _leaving = false;
    }

    private void EndSearch()
    {
        if (_search is null) return;
        _search = null;
        SearchBox.Text = "";
    }

    private void Search_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args) => _search?.OpenFirst();

    private void Search_PreviewKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (_search is null || args.Key is not (VirtualKey.Escape or VirtualKey.Down)) return;
        args.Handled = true;
        if (args.Key == VirtualKey.Escape) SearchBox.Text = "";
        else _search.FocusResults();
    }

    /// <summary>פותח את התוצאה במקום שלה: ברשימה, בפרויקט או בארכיון.</summary>
    private void OpenResult(SearchResult result)
    {
        var project = result.Project;
        // מטלה שהושלמה נמצאת בארכיון, חוץ מרשימה חוזרת שבה היא נשארת
        if (result.Task is { Done: true } && project?.KeepsDone != true) Nav.SelectedItem = ArchiveItem;
        else if (project is null) Nav.SelectedItem = TasksItem;
        else if (project.Archived)
        {
            Nav.SelectedItem = ArchiveItem;
            OpenArchived(project);
        }
        else Nav.SelectedItem = ItemOf(project);
        if (result.Task is not null || result.Link is not null || result.Note is not null) _page?.Reveal(result);
    }

    // דף חדש בכל מעבר, כדי שיעלה באנימציה של המסך המשותף
    private void ShowTasks(string title, Project? project, bool today = false)
    {
        if (project is not null && _library.IsLocked(project))
        {
            _page = null;
            Shell.ShowPage(title, new LockPage(Shell, _library, project, () => ShowTasks(project.Name, project), !_leaving));
            return;
        }
        _page = new(Shell, _library, project, false, Handle, today) { OpenLinked = OpenLink, DetailsClosed = _settings.DetailsClosed };
        _page.DetailsClosedChanged = closed => { _settings.DetailsClosed = closed; Settings.Save(_settings); };
        // הסמן מוכן לכתיבה מיד. אחרי הטעינה, כדי שהתפריט לא ייקח אותו חזרה
        var page = _page;
        if (!_leaving) page.Loaded += (_, _) => DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, page.FocusNew);
        Shell.ShowPage(title, _page, project is null ? null : Actions(project, page));
    }

    private nint Handle => WindowNative.GetWindowHandle(this);

    private StackPanel Actions(Project project, TasksPage page)
    {
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        if (project.Archived)
        {
            var back = new Button { Content = Say("archive.return"), IsEnabled = !_library.ReadOnly };
            back.Click += (_, _) => ReturnProject(project);
            actions.Children.Add(back);
        }
        if (project.Recurring)
        {
            var reset = new Button { Content = Say("project.reset"), IsEnabled = !_library.ReadOnly };
            reset.Click += (_, _) => page.Reset();
            actions.Children.Add(reset);
        }
        if (project.Lock is not null)
        {
            var now = new Button { Content = Say("lock.now") };
            now.Click += (_, _) =>
            {
                _library.LockOpen();
                ShowTasks(project.Name, project);
            };
            actions.Children.Add(now);
        }
        if (page.DetailsButton is { } details) actions.Children.Add(details);
        return actions;
    }

    // ---- נעילה

    private async Task SetLockAsync(Project project)
    {
        if (Shell.Asking) return;
        var first = new PasswordBox { PlaceholderText = Say("lock.password"), MinWidth = 320 };
        var again = new PasswordBox { PlaceholderText = Say("lock.again") };
        var hello = new CheckBox { Content = Say("lock.hello"), IsChecked = true, Visibility = await Hello.SupportedAsync() ? Visibility.Visible : Visibility.Collapsed };
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(new TextBlock { Text = Say("lock.warning", ("min", Cipher.MinPassword)), TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(first);
        panel.Children.Add(again);
        panel.Children.Add(hello);
        var dialog = Shell.NewDialog(Say("lock.set"), "", Say("kit.cancel"));
        (dialog.Content, dialog.PrimaryButtonText, dialog.DefaultButton, dialog.IsPrimaryButtonEnabled) = (panel, Say("lock.set"), ContentDialogButton.Primary, false);
        void Check(object sender, RoutedEventArgs args) => dialog.IsPrimaryButtonEnabled = first.Password.Length >= Cipher.MinPassword && first.Password == again.Password;
        first.PasswordChanged += Check;
        again.PasswordChanged += Check;
        if (await Shell.AskAsync(dialog) != ContentDialogResult.Primary) return;

        var (password, salt) = (first.Password, Cipher.NewSalt());
        var key = await Task.Run(() => Cipher.Derive(password, salt));
        HelloWrap? wrap = null;
        if (hello.Visibility == Visibility.Visible && hello.IsChecked == true)
        {
            try { wrap = await Hello.WrapAsync(key); }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException) { AppInfo.Log.Write("Windows Hello לא הופעל", ex); }
            if (wrap is null) Shell.ShowProblem(Say("lock.hello.off"));
        }
        _library.SetLock(project, salt, key, wrap);
        ShowIcon(project);
        if (Shown == project) ShowTasks(project.Name, project);
        else
        {
            _library.LockOpen();
            _page?.Refresh();
        }
    }

    /// <summary>לפני פעולה על פרויקט נעול מבקשים את הסיסמה. false כשהמשתמש ביטל או טעה.</summary>
    private async Task<bool> EnsureUnlockedAsync(Project project)
    {
        if (!_library.IsLocked(project)) return true;
        if (Shell.Asking || project.Lock is not { } info) return false;
        var box = new PasswordBox { PlaceholderText = Say("lock.password"), MinWidth = 320 };
        var dialog = Shell.NewDialog(project.Name, "", Say("kit.cancel"));
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(box);
        var opened = false;
        // אותה אפשרות כמו במסך הנעול: גם באצבע
        if (info.Hello is { } wrap && await Hello.SupportedAsync())
        {
            var finger = Hello.Button();
            finger.Click += async (_, _) =>
            {
                finger.IsEnabled = false;
                try
                {
                    if (await Hello.UnwrapAsync(wrap) is { } key)
                    {
                        _library.Unlock(project, key);
                        opened = true;
                        dialog.Hide();
                    }
                }
                catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or System.Runtime.InteropServices.COMException or FormatException or System.Text.Json.JsonException)
                {
                    AppInfo.Log.Write($"פתיחה עם Windows Hello נכשלה: {ex.GetType().Name}");
                    Shell.ShowProblem(Say("lock.hello.failed"));
                }
                finally { finger.IsEnabled = true; }
            };
            panel.Children.Add(finger);
        }
        (dialog.Content, dialog.PrimaryButtonText, dialog.DefaultButton) = (panel, Say("lock.open"), ContentDialogButton.Primary);
        var answer = await Shell.AskAsync(dialog);
        if (opened) return true;
        if (answer != ContentDialogResult.Primary) return false;
        try
        {
            var password = box.Password;
            _library.Unlock(project, await Task.Run(() => Cipher.Derive(password, info.Salt)));
            return true;
        }
        catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or FormatException or System.Text.Json.JsonException)
        {
            AppInfo.Log.Write($"פתיחת פרויקט נעול נכשלה: {ex.GetType().Name}");
            Shell.ShowProblem(Say("lock.wrong"));
            return false;
        }
    }

    private async Task RemoveLockAsync(Project project)
    {
        if (!await EnsureUnlockedAsync(project)) return;
        if (Shell.Asking || !await Shell.ConfirmAsync(Say("lock.remove"), Say("lock.remove.text", ("name", project.Name)), Say("lock.remove")))
        {
            if (Shown != project) _library.LockOpen();
            return;
        }
        _library.RemoveLock(project);
        ShowIcon(project);
        if (Shown == project) ShowTasks(project.Name, project);
        else _page?.Refresh();
    }

    private static string Glyph(Project project) => project.Lock is not null ? "\uE72E" : project.Recurring ? "\uE8EE" : "\uE8B7";

    private void ShowIcon(Project project)
    {
        if (ItemOf(project) is { } item) item.Icon = IconOf(project);
    }

    internal static IconElement IconOf(Project project) => ProjectIcons.Show(project.Icon, Glyph(project));

    // ---- ארכיון

    private void ArchiveProject(Project project)
    {
        _library.SetArchived(project, true, SyncMenu);
        _page?.Refresh();
        _page?.FillProjects();
    }

    private void ReturnProject(Project project)
    {
        _library.SetArchived(project, false, SyncMenu);
        _page?.Refresh();
    }

    private void OpenArchived(Project project)
    {
        _library.Flush();
        _library.LockOpen(project);
        _fromArchive = project;
        var back = new Button { Style = (Style)Application.Current.Resources["QuietIconButtonStyle"], Content = new FontIcon { Glyph = "\uE72B", FontSize = 16, MirroredWhenRightToLeft = true }, Margin = new(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(back, Say("archive.back"));
        ToolTipService.SetToolTip(back, Say("archive.back"));
        Motion.Nudge(back);
        back.Click += (_, _) => ShowArchive();
        Shell.HeaderStart = back;
        ShowTasks(project.Name, project);
    }

    private void ShowArchive()
    {
        _library.Flush();
        (_fromArchive, Shell.HeaderStart) = (null, null);
        _library.LockOpen();
        var clear = new Button { Content = Say("archive.clear"), IsEnabled = !_library.ReadOnly };
        clear.Click += async (_, _) =>
        {
            var done = _page?.Shown ?? [];
            if (done.Count == 0 || Shell.Asking || !await Shell.ConfirmAsync(Say("archive.clear"), Say("archive.clear.text", ("count", done.Count)), Say("main.delete"))) return;
            _library.Delete(done);
            _page?.Refresh();
        };
        var page = _page = new(Shell, _library, null, true, Handle) { OpenProject = OpenArchived, ReturnProject = ReturnProject, DeleteProject = project => _ = DeleteProjectAsync(project) };
        page.Loaded += (_, _) => DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, page.FocusNew);
        Shell.ShowPage(Say("archive"), page, clear);
    }

    // ---- קיצורי מקשים. הרשימה למשתמש ב-keys.text

    private void AddShortcuts()
    {
        const VirtualKeyModifiers ctrl = VirtualKeyModifiers.Control;
        Key(VirtualKey.N, ctrl, () =>
        {
            if (_page is null || _fromArchive is null && ReferenceEquals(Nav.SelectedItem, ArchiveItem)) Nav.SelectedItem = TasksItem;
            else _page.FocusNew();
        });
        Key(VirtualKey.F, ctrl, () =>
        {
            Nav.IsPaneOpen = true;
            SearchBox.Focus(FocusState.Keyboard);
        });
        Key(VirtualKey.N, ctrl | VirtualKeyModifiers.Shift, () => { if (!_library.ReadOnly) _ = NewProjectAsync(); });
        Key(VirtualKey.T, ctrl, () => Nav.SelectedItem = TodayItem);
        Key(VirtualKey.E, ctrl, () => { if (_fromArchive is not null) ShowArchive(); else Nav.SelectedItem = ArchiveItem; });
        var undo = new KeyboardAccelerator { Key = VirtualKey.Z, Modifiers = ctrl };
        undo.Invoked += (_, args) => args.Handled = Undo();
        Root.KeyboardAccelerators.Add(undo);
        // שדה טקסט בולע את הקיצור גם כשהוא ריק, ולכן שם הוא נקלט לפני השדה
        Root.PreviewKeyDown += (_, args) =>
        {
            if (args.Key == VirtualKey.Z && args.OriginalSource is TextBox && Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down)) args.Handled = Undo();
        };
        // 188 הוא מקש הפסיק
        Key((VirtualKey)188, ctrl, () => Nav.SelectedItem = SettingsItem);
        Key(VirtualKey.F1, VirtualKeyModifiers.None, () => _ = ShowKeysAsync());
        // Ctrl+1 המטלות, ואחריהן הפרויקטים לפי הסדר. ל"היום" קיצור משלו, כי הוא לא תמיד בתפריט והמספרים היו זזים
        for (var i = 0; i < 9; i++)
        {
            var at = i;
            Key(VirtualKey.Number1 + i, ctrl, () =>
            {
                var lists = Nav.MenuItems.OfType<NavigationViewItem>().Where(item => item == TasksItem || item.Tag is Project).ToList();
                if (at < lists.Count) Nav.SelectedItem = lists[at];
            });
        }
        Root.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
    }

    private void Key(VirtualKey key, VirtualKeyModifiers modifiers, Action act)
    {
        var accelerator = new KeyboardAccelerator { Key = key, Modifiers = modifiers };
        accelerator.Invoked += (_, args) =>
        {
            args.Handled = true;
            if (!Shell.Asking && !_updating) act();
        };
        Root.KeyboardAccelerators.Add(accelerator);
    }

    private bool Undo()
    {
        // בשדה שיש בו מה לבטל, הביטול שייך לשדה
        var typing = FocusManager.GetFocusedElement(Root.XamlRoot) is TextBox { Text.Length: > 0 } or TextBox { CanUndo: true } or PasswordBox { Password.Length: > 0 };
        if (typing || Shell.Asking || _updating || !_library.Undo()) return false;
        _page?.Undone();
        _search?.Show(SearchBox.Text);
        return true;
    }

    private async Task ShowKeysAsync()
    {
        if (Shell.Asking) return;
        // שתי עמודות: הפעולה, והצירוף מיושר בצד ונקרא משמאל לימין. כל שורה בקובץ השפה היא "פעולה|צירוף"
        var table = new Grid { MinWidth = 340, ColumnSpacing = 32, RowSpacing = 10 };
        table.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        table.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        foreach (var line in Say("keys.text").Split('\n'))
        {
            var parts = line.Split('|');
            var row = table.RowDefinitions.Count;
            table.RowDefinitions.Add(new() { Height = GridLength.Auto });
            var name = new TextBlock { Text = parts[0] };
            var keys = new TextBlock { Text = parts[^1], FlowDirection = FlowDirection.LeftToRight, Style = (Style)Application.Current.Resources["SecondaryCaptionStyle"], FontSize = 13, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.NoWrap };
            Grid.SetRow(name, row);
            Grid.SetRow(keys, row);
            Grid.SetColumn(keys, 1);
            table.Children.Add(name);
            table.Children.Add(keys);
        }
        var dialog = Shell.NewDialog(Say("keys"), "", Say("kit.close"));
        dialog.Content = table;
        await Shell.AskAsync(dialog);
    }

    // ---- פרויקטים

    private MenuFlyout ProjectMenu(Project project)
    {
        var menu = Menus.New();
        menu.Add("icon", !_library.ReadOnly, () => _ = ChooseIconAsync(project));
        if (project.Lock is null) menu.Add("lock.set", !_library.ReadOnly, () => _ = SetLockAsync(project));
        else menu.Add("lock.remove", !_library.ReadOnly, () => _ = RemoveLockAsync(project));
        AddGroupChoice(menu, project);
        menu.Add("link.copy", true, () => CopyLink(project));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Add("archive.move", !_library.ReadOnly, () => ArchiveProject(project));
        return menu;
    }

    private static void CopyLink(Project project)
    {
        var data = new DataPackage();
        data.SetText(AppLink.For(project));
        try { Clipboard.SetContent(data); Clipboard.Flush(); }
        // הלוח תפוס על ידי תוכנה אחרת
        catch (System.Runtime.InteropServices.COMException ex) { AppInfo.Log.Write($"העתקת הקישור נכשלה: {ex.HResult:X8}"); }
    }

    /// <summary>סמל מהרשימה, קובץ (תמונה, ico או תוכנה), או חזרה לרגיל.</summary>
    private async Task ChooseIconAsync(Project project)
    {
        if (Shell.Asking) return;
        var dialog = Shell.NewDialog(Say("icon"), "", Say("kit.cancel"));
        var symbols = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, MaximumRowsOrColumns = 8, ItemWidth = 44, ItemHeight = 44 };
        string? chosen = null;
        var picked = false;
        foreach (var glyph in ProjectIcons.Symbols)
        {
            var button = new Button { Style = (Style)Application.Current.Resources["QuietIconButtonStyle"], Content = new FontIcon { Glyph = glyph, FontSize = 18 } };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, $"{Say("icon")} {symbols.Children.Count + 1}");
            button.Click += (_, _) =>
            {
                (chosen, picked) = (ProjectIcons.Of(glyph), true);
                dialog.Hide();
            };
            symbols.Children.Add(button);
        }
        dialog.Content = symbols;
        (dialog.PrimaryButtonText, dialog.SecondaryButtonText) = (Say("icon.file"), Say("icon.default"));
        var answer = await Shell.AskAsync(dialog);
        if (answer == ContentDialogResult.Primary)
        {
            var picker = new FileOpenPicker();
            foreach (var type in new[] { ".ico", ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".exe", ".lnk" }) picker.FileTypeFilter.Add(type);
            InitializeWithWindow.Initialize(picker, Handle);
            if (await picker.PickSingleFileAsync() is not { } file) return;
            if (await ProjectIcons.FromFileAsync(file.Path) is not { } icon) { Shell.ShowProblem(Say("icon.failed")); return; }
            chosen = icon;
        }
        else if (answer != ContentDialogResult.Secondary && !picked) return;
        project.Icon = chosen;
        _library.Save();
        ShowIcon(project);
    }

    private void Nav_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        // שחרור אחרי גרירה אינו לחיצה
        if (_moving) return;
        if (args.InvokedItemContainer is NavigationViewItem { Tag: Group group }) { ToggleGroup(group.Name); return; }
        // הארכיון כבר מסומן כשפתוח פרויקט מתוכו, ולכן הבחירה לא משתנה
        if (ReferenceEquals(args.InvokedItemContainer, ArchiveItem) && _fromArchive is not null) ShowArchive();
    }

    private async Task<string?> AskNameAsync(string title, CheckBox? option = null)
    {
        if (Shell.Asking) return null;
        var box = new TextBox { PlaceholderText = Say("name"), MinWidth = 320, MaxLength = 80 };
        Carets.AtEnd(box);
        var dialog = Shell.NewDialog(title, "", Say("kit.cancel"));
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(box);
        if (option is not null) panel.Children.Add(option);
        (dialog.Content, dialog.PrimaryButtonText, dialog.DefaultButton, dialog.IsPrimaryButtonEnabled) = (panel, Say("save"), ContentDialogButton.Primary, false);
        box.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = box.Text.Trim().Length > 0;
        return await Shell.AskAsync(dialog) == ContentDialogResult.Primary ? box.Text.Trim() : null;
    }

    private async Task NewProjectAsync()
    {
        var recurring = new CheckBox { Content = Say("project.recurring") };
        if (await AskNameAsync(Say("project.new"), recurring) is not { } name) return;
        var project = new Project { Name = name, Recurring = recurring.IsChecked == true };
        _library.Board.Projects.Add(project);
        _library.Save();
        SyncMenu();
        Nav.SelectedItem = ItemOf(project);
        DispatcherQueue.TryEnqueue(() => _page?.FocusNew());
    }

    private void Rename(Project project, FrameworkElement at) => InPlace.Edit(Shell, at, (FrameworkElement)at.Parent, project.Name, 24, name =>
    {
        var before = project.Name;
        SetName(project, name);
        _library.Remember(() => SetName(project, before));
        _library.Save();
    });

    private void SetName(Project project, string name)
    {
        project.Name = name;
        if (ItemOf(project) is { } item) item.Content = name;
        if (Shown == project) Shell.Title = name;
        // השם מופיע גם ליד המטלות בארכיון וב"היום"
        else _page?.Refresh();
    }

    private void SetSelectable(bool selectable)
    {
        // בשורה שכבר נבחרה לא נוגעים: שינוי ההגדרה בה מבטל את הבחירה
        foreach (var item in Nav.MenuItems.OfType<NavigationViewItem>().Where(i => i.Tag is Project && (selectable || !ReferenceEquals(i, Nav.SelectedItem)))) item.SelectsOnInvoked = selectable;
    }

    /// <summary>
    /// פס הבחירה עובר מיד. אחרי גרירה התפריט של Windows מחליק אותו מהשורה הקודמת, ונראה כאילו הבחירה זזה שוב,
    /// ובמעבר לחיפוש הוא נשאר ליד הארכיון וההגדרות גם כשהם כבר לא נבחרים.
    /// </summary>
    private static void StopMark(object? from, object? to)
    {
        foreach (var item in new[] { from, to }.OfType<NavigationViewItem>())
        {
            if (Named(item, "SelectionIndicator") is not { } mark) continue;
            var visual = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(mark);
            foreach (var property in new[] { "Offset.Y", "Scale.Y", "CenterPoint.Y", "Opacity" }) visual.StopAnimation(property);
            (visual.Offset, visual.Scale, visual.Opacity) = (default, System.Numerics.Vector3.One, ReferenceEquals(item, to) ? 1 : 0);
        }
    }

    private static UIElement? Named(DependencyObject parent, string name)
    {
        for (var i = 0; i < Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is FrameworkElement element && element.Name == name) return element;
            if (Named(child, name) is { } found) return found;
        }
        return null;
    }

    private async Task DeleteProjectAsync(Project project)
    {
        var (title, text) = project.Recurring ? ("list.delete", "list.delete.text") : ("project.delete", "project.delete.text");
        var locked = project.Lock is not null;
        if (locked) text = "lock.delete.text";
        if (!await EnsureUnlockedAsync(project)) return;
        if (Shell.Asking || !await Shell.ConfirmAsync(Say(title), Say(text, ("name", project.Name)), Say("main.delete")))
        {
            if (Shown != project) _library.LockOpen();
            return;
        }
        // של פרויקט: המטלות עוברות לרשימה הכללית. של רשימה חוזרת: הפריטים שייכים רק לה ונמחקים איתה
        if (project.Recurring || locked) _library.Board.Tasks.RemoveAll(t => t.ProjectId == project.Id);
        else foreach (var task in _library.Board.Tasks.Where(t => t.ProjectId == project.Id)) task.ProjectId = null;
        _library.Board.Projects.Remove(project);
        _library.Save();
        SyncMenu();
        _page?.Refresh();
    }

    // ---- גיבוי

    private async Task BackupAsync()
    {
        var picker = new FileSavePicker { SuggestedFileName = $"{Say("app.name")} {DateTime.Now:yyyy-MM-dd}" };
        picker.FileTypeChoices.Add(Say("backup.type"), [".json"]);
        InitializeWithWindow.Initialize(picker, Handle);
        if (await picker.PickSaveFileAsync() is not { } file) return;
        _library.Flush();
        if (TaskStore.Write(file.Path, _library.Snapshot())) Shell.Problem.IsOpen = false;
        else Shell.ShowProblem(Say("backup.failed"));
    }

    /// <summary>שחזור מעותק יומי שהתוכנה שמרה, או מקובץ גיבוי.</summary>
    private void ShowRestore(FrameworkElement button)
    {
        var copies = TaskStore.DailyCopies();
        if (copies.Count == 0) { _ = RestoreFileAsync(); return; }
        var menu = Menus.New();
        foreach (var (day, path) in copies)
        {
            var item = new MenuFlyoutItem { Text = Dates.WithWeekday(day) };
            item.Click += (_, _) => _ = RestoreAsync(path);
            menu.Items.Add(item);
        }
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Add("restore.file", true, () => _ = RestoreFileAsync());
        menu.ShowAt(button);
    }

    private async Task RestoreFileAsync()
    {
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add(".json");
        InitializeWithWindow.Initialize(picker, Handle);
        if (await picker.PickSingleFileAsync() is { } file) await RestoreAsync(file.Path);
    }

    private async Task RestoreAsync(string path)
    {
        if (TaskStore.Read(path) is not { } board) { Shell.ShowProblem(Say("restore.failed")); return; }
        if (Shell.Asking || !await Shell.ConfirmAsync(Say("restore"), Say("restore.text", ("tasks", board.Tasks.Count), ("projects", board.Projects.Count)), Say("restore"))) return;
        _library.Replace(board);
        SyncMenu();
        _addProject.IsEnabled = true;
    }

    // ---- חלון

    /// <summary>התפריט נפתח בפעם הבאה כמו שנשאר.</summary>
    private void Nav_PaneChanged(NavigationView sender, object args)
    {
        if (!_ready || _settings.PaneClosed == !sender.IsPaneOpen) return;
        _settings.PaneClosed = !sender.IsPaneOpen;
        Settings.Save(_settings);
    }

    /// <summary>גם החלון נפתח כמו שנשאר: מוגדל, או בגודל רגיל.</summary>
    bool IShellHost.Windowed
    {
        get => _settings.Windowed;
        set { _settings.Windowed = value; Settings.Save(_settings); }
    }

    private void ApplyTheme()
    {
        Root.RequestedTheme = _settings.Theme;
        AppWindow.TitleBar.PreferredTheme = _settings.Theme switch
        {
            ElementTheme.Light => TitleBarTheme.Light,
            ElementTheme.Dark => TitleBarTheme.Dark,
            _ => TitleBarTheme.UseDefaultAppMode,
        };
    }

    // עדכון אוטומטי לא קוטע הקלדה
    private bool Typing => _library.Pending || _page?.Typing == true;

    private Task RefreshAsync()
    {
        _page?.Refresh();
        return Shell.CheckUpdateAsync();
    }

    private void OnUpdating(bool started)
    {
        _updating = started;
        if (started) _library.Flush();
        Nav.IsEnabled = !started;
    }
}
