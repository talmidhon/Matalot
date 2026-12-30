using Microsoft.UI.Xaml;

namespace Matalot;

/// <summary>המטלות שבזיכרון: שמירה, וביטול של הפעולה האחרונה.</summary>
public sealed class Library
{
    private readonly Shell _shell;
    private readonly DispatcherTimer _later = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly Stack<Action> _undo = new();
    // מפתחות של פרויקטים שפתוחים כרגע. רק בזיכרון
    private readonly Dictionary<string, byte[]> _keys = [];

    public Library(Shell shell)
    {
        _shell = shell;
        var saved = TaskStore.Load(out var damaged);
        Damaged = damaged;
        Board = saved ?? new();
        ReadOnly = saved is null;
        _later.Tick += (_, _) => Save();
    }

    public Board Board { get; }
    /// <summary>קובץ שלא נקרא לא נדרס: אין שינויים עד להפעלה מחדש.</summary>
    public bool ReadOnly { get; private set; }
    /// <summary>הודעה על קובץ שהיה פגום. נשארת על המסך עד שסוגרים אותה.</summary>
    public string? Damaged { get; }
    /// <summary>נקרא אחרי כל שמירה.</summary>
    public Action? Saved { get; set; }
    public bool Pending => _later.IsEnabled;

    // ---- נעילה

    public bool IsLocked(Project project) => project.Lock is not null && !_keys.ContainsKey(project.Id);

    /// <summary>מה שנכתב לדיסק ולגיבוי: התוכן של פרויקט נעול מוצפן, ולא מופיע בשום מקום אחר.</summary>
    public Board Snapshot()
    {
        var sealedIds = Board.Projects.Where(p => p.Lock is not null).Select(p => p.Id).ToHashSet();
        var projects = Board.Projects.Select(p =>
        {
            if (p.Lock is not { } info) return p;
            if (_keys.TryGetValue(p.Id, out var key))
            {
                var content = new LockedContent { Note = p.Note, Links = p.Links, LinkNotes = p.LinkNotes, Notes = p.Notes, Picture = p.Picture, Tasks = Board.Tasks.Where(t => t.ProjectId == p.Id).ToList() };
                (info.Iv, info.Tag, info.Data) = Cipher.Encrypt(key, TaskStore.Pack(content));
            }
            return new Project { Id = p.Id, Name = p.Name, Recurring = p.Recurring, Icon = p.Icon, Archived = p.Archived, Group = p.Group, Lock = info };
        }).ToList();
        return new() { OneList = true, Projects = projects, Tasks = Board.Tasks.Where(t => t.ProjectId is null || !sealedIds.Contains(t.ProjectId)).ToList() };
    }

    public void SetLock(Project project, string salt, byte[] key, HelloWrap? hello)
    {
        Icons.Forget(project.Links);
        project.Lock = new() { Salt = salt, Hello = hello };
        _keys[project.Id] = key;
        _undo.Clear();
        SaveHidden();
    }

    /// <summary>שמירה אחרי שתוכן גלוי עבר לפרויקט נעול. העותקים הקודמים נמחקים, ובמקומם נשמר עותק מוצפן.</summary>
    public void SaveHidden()
    {
        var saved = Save();
        TaskStore.DeleteCopies();
        if (saved) TaskStore.KeepDaily();
    }

    public void Unlock(Project project, byte[] key)
    {
        if (project.Lock is not { } info || _keys.ContainsKey(project.Id)) return;
        var content = TaskStore.Unpack(Cipher.Decrypt(key, info.Iv, info.Tag, info.Data));
        (project.Note, project.Links, project.LinkNotes) = (content.Note, content.Links, content.LinkNotes ?? []);
        (project.Picture, project.Notes) = (content.Picture, ProjectNote.Clean(content.Notes));
        foreach (var task in content.Tasks) task.ProjectId = project.Id;
        Board.Tasks.AddRange(content.Tasks);
        _keys[project.Id] = key;
    }

    /// <summary>נועל את מה שפתוח, חוץ ממה שמוצג. כשהשמירה נכשלת נשאר פתוח, כדי ששינוי לא יאבד.</summary>
    public void LockOpen(Project? except = null)
    {
        var open = Board.Projects.Where(p => p != except && p.Lock is not null && _keys.ContainsKey(p.Id)).ToList();
        if (open.Count == 0) return;
        _later.Stop();
        if (!TaskStore.Save(Snapshot())) { _shell.ShowProblem(Say("main.save.failed")); return; }
        foreach (var project in open)
        {
            Board.Tasks.RemoveAll(t => t.ProjectId == project.Id);
            (project.Note, project.Links, project.LinkNotes) = ("", [], []);
            (project.Picture, project.Notes) = (null, []);
            _keys.Remove(project.Id);
        }
        // ביטול פעולה היה מחזיר תוכן נעול בגלוי
        _undo.Clear();
    }

    public void RemoveLock(Project project)
    {
        if (IsLocked(project)) return;
        project.Lock = null;
        _keys.Remove(project.Id);
        _undo.Clear();
        Save();
    }

    /// <summary>false: לא נשמר.</summary>
    public bool Save()
    {
        _later.Stop();
        if (ReadOnly) return false;
        // ביטול פעולה יכול להחזיר מטלה לפרויקט שכבר נמחק, ואז היא לא תופיע בשום מקום
        foreach (var task in Board.Tasks)
            if (task.ProjectId is { } id && Board.Projects.All(p => p.Id != id)) task.ProjectId = null;
        var saved = TaskStore.Save(Snapshot());
        if (saved) { if (Damaged is null || _shell.Problem.Title != Damaged) _shell.Problem.IsOpen = false; }
        else _shell.ShowProblem(Say("main.save.failed"));
        Saved?.Invoke();
        return saved;
    }

    /// <summary>בזמן הקלדה שומרים רק כשעוצרים לרגע.</summary>
    public void SaveSoon() { _later.Stop(); _later.Start(); }

    /// <summary>שחזור מגיבוי. הקובץ הקודם נשמר בצד.</summary>
    public void Replace(Board restored)
    {
        _later.Stop();
        TaskStore.KeepCurrent();
        Board.Projects.Clear();
        Board.Projects.AddRange(restored.Projects);
        Board.Tasks.Clear();
        Board.Tasks.AddRange(restored.Tasks);
        _undo.Clear();
        _keys.Clear();
        ReadOnly = false;
        Save();
    }

    public void Flush() { if (Pending) Save(); }

    /// <summary>בסגירת התוכנה: העותק של היום כולל גם את מה שנוסף מאז הבוקר.</summary>
    public void Close()
    {
        Flush();
        // שמירה שנכשלה משאירה את הקובץ הקודם, והוא תקין
        if (!ReadOnly) TaskStore.KeepDaily(true);
    }

    public void Remember(Action undo) => _undo.Push(undo);

    public bool Undo()
    {
        if (!_undo.TryPop(out var undo)) return false;
        undo();
        Save();
        return true;
    }

    public void Delete(IReadOnlyList<TaskItem> tasks)
    {
        var removed = tasks.Select(t => (At: Board.Tasks.IndexOf(t), Task: t)).Where(r => r.At >= 0).OrderBy(r => r.At).ToList();
        if (removed.Count == 0) return;
        foreach (var r in removed) Board.Tasks.Remove(r.Task);
        Remember(() => { foreach (var r in removed) Board.Tasks.Insert(Math.Min(r.At, Board.Tasks.Count), r.Task); });
        Save();
    }

    /// <summary>לארכיון או חזרה ממנו. show: מעדכן את המסך, גם אחרי ביטול הפעולה.</summary>
    public void SetArchived(Project project, bool archived, Action show)
    {
        project.Archived = archived;
        Save();
        show();
        // אחרי עדכון המסך: יציאה מפרויקט נעול מוחקת את הפעולות שאפשר לבטל
        Remember(() => { project.Archived = !archived; show(); });
    }

    /// <summary>המטלות שיש להן תאריך, לפי הסדר. בלי מה שהושלם, ובלי פרויקטים נעולים ופרויקטים שבארכיון.</summary>
    public IEnumerable<TaskItem> Dated()
    {
        var hidden = Board.Projects.Where(p => p.Lock is not null || p.Archived).Select(p => p.Id).ToHashSet();
        return Board.Tasks.Where(t => t.Due is not null && !t.Done && (t.ProjectId is null || !hidden.Contains(t.ProjectId))).OrderBy(t => t.Due);
    }

    /// <summary>גם מטלה שהושלמה נספרת, כדי שהדף "היום" לא ייעלם מהתפריט ברגע שסיימו הכול.</summary>
    public bool UsesDates => Board.Tasks.Any(t => t.Due is not null && !Board.Projects.Any(p => p.Id == t.ProjectId && p.Lock is not null));

    public void SetDue(TaskItem task, DateOnly? due)
    {
        var before = task.Due;
        if (ReadOnly || due == before) return;
        task.Due = due;
        Remember(() => task.Due = before);
        Save();
    }

    public void SetDone(TaskItem task, bool done)
    {
        var (before, at) = (task.DoneAt, Board.Tasks.IndexOf(task));
        (task.Done, task.DoneAt) = (done, done ? DateTimeOffset.Now : null);
        Remember(() => (task.Done, task.DoneAt) = (!done, before));
        Save();
    }
}
