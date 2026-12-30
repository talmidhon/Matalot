namespace Matalot;

/// <summary>
/// שינויים מבחוץ: תוכנה או סקריפט מניחים קובץ json בתיקייה inbox שבתיקיית הנתונים, במבנה של קובץ גיבוי,
/// והתוכנה קולטת אותו, גם כשהיא פתוחה. כך רק התוכנה כותבת לקובץ הנתונים.
/// פרויקט חדש נוסף. בפרויקט קיים (לפי Id) מתעדכנים רק אייקון, תמונה וקבוצה שנשלחו, ומתווספים קישורים שאין.
/// מטלה חדשה נוספת. במטלה קיימת (לפי Id) מתעדכן הסימון, ושם, הערה, תגית, תאריך ופרויקט כשנשלחו.
/// פרויקט שבארכיון מתעדכן ונשאר בארכיון. שום דבר לא נמחק, ופרויקט נעול והמטלות שלו לא משתנים.
/// </summary>
internal sealed class Inbox : IDisposable
{
    private readonly FileSystemWatcher _watcher;

    public static string Folder => Path.Combine(Settings.DataDir, "inbox");

    public Inbox(Action arrived)
    {
        Directory.CreateDirectory(Folder);
        // כותבים קובץ בשם זמני ומשנים ל-json בסוף, ולכן חצי קובץ לא נקרא
        _watcher = new(Folder, "*.json");
        _watcher.Created += (_, _) => arrived();
        _watcher.Renamed += (_, _) => arrived();
        _watcher.EnableRaisingEvents = true;
    }

    public static string[] Waiting() => Directory.Exists(Folder) ? [.. Directory.GetFiles(Folder, "*.json").Order()] : [];

    /// <summary>מוסיף ל-board את מה שבקובץ, ומחזיר את הפרויקטים החדשים, את אלה שהשתנו ואת המטלות שנוספו או השתנו.</summary>
    public static (List<Project> Added, List<Project> Changed, List<TaskItem> Tasks) Merge(Board board, Board incoming)
    {
        List<Project> added = [], changed = [];
        foreach (var from in incoming.Projects)
        {
            var project = board.Projects.FirstOrDefault(p => p.Id == from.Id);
            if (project is null)
            {
                // בלי שם זה עדכון לפרויקט שנמחק בינתיים, והוא לא חוזר
                if (from.Name.Trim().Length == 0) continue;
                from.Lock = null;
                board.Projects.Add(from);
                added.Add(from);
                continue;
            }
            if (project.Lock is not null) continue;
            var touched = false;
            if (from.Icon is not null && from.Icon != project.Icon) (project.Icon, touched) = (from.Icon, true);
            if (from.Picture is not null && from.Picture != project.Picture) (project.Picture, touched) = (from.Picture, true);
            if (from.Group is not null && from.Group != project.Group) (project.Group, touched) = (from.Group, true);
            foreach (var link in from.Links.Where(l => !project.Links.Contains(l, StringComparer.OrdinalIgnoreCase)).ToList())
            {
                project.Links.Add(link);
                if (from.LinkNotes.TryGetValue(link, out var note)) project.LinkNotes[link] = note;
                touched = true;
            }
            if (touched) changed.Add(project);
        }
        List<TaskItem> tasks = [];
        foreach (var from in incoming.Tasks)
        {
            // מטלה של פרויקט נעול לא נכתבת: היא הייתה אובדת בשמירה, כי התוכן שלו מוצפן
            var home = board.Projects.FirstOrDefault(p => p.Id == from.ProjectId);
            if (home?.Lock is not null) continue;
            var task = board.Tasks.FirstOrDefault(t => t.Id == from.Id);
            if (task is null)
            {
                if (from.Title.Trim().Length == 0) continue;
                from.ProjectId = home?.Id;
                from.DoneAt = from.Done ? from.DoneAt ?? DateTimeOffset.Now : null;
                board.Tasks.Add(from);
                tasks.Add(from);
                continue;
            }
            if (board.Projects.Any(p => p.Id == task.ProjectId && p.Lock is not null)) continue;
            var touched = false;
            if (from.Done != task.Done) (task.Done, task.DoneAt, touched) = (from.Done, from.Done ? DateTimeOffset.Now : null, true);
            if (from.Title.Trim().Length > 0 && from.Title != task.Title) (task.Title, touched) = (from.Title, true);
            if (from.Note.Length > 0 && from.Note != task.Note) (task.Note, touched) = (from.Note, true);
            if (from.Tag.Length > 0 && from.Tag != task.Tag) (task.Tag, touched) = (from.Tag, true);
            if (from.Due is not null && from.Due != task.Due) (task.Due, touched) = (from.Due, true);
            if (home is not null && home.Id != task.ProjectId) (task.ProjectId, touched) = (home.Id, true);
            if (touched) tasks.Add(task);
        }
        return (added, changed, tasks);
    }

    public void Dispose() => _watcher.Dispose();
}
