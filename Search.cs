using Microsoft.UI.Xaml;

namespace Matalot;

/// <summary>תוצאה אחת. Task, Link ו-Note ריקים: הפרויקט עצמו.</summary>
public sealed class SearchResult
{
    public required string Title { get; init; }
    /// <summary>איפה זה נמצא, ומה בהערה התאים.</summary>
    public string Detail { get; init; } = "";
    public string Glyph { get; init; } = "";
    public string Tag { get; init; } = "";
    public Project? Project { get; init; }
    public TaskItem? Task { get; init; }
    public string? Link { get; init; }
    public ProjectNote? Note { get; init; }

    public Visibility DetailPart => Detail.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility TagPart => Tag.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public bool Same(SearchResult other) => (Title, Detail, Tag, Project, Task, Link, Note) == (other.Title, other.Detail, other.Tag, other.Project, other.Task, other.Link, other.Note);
}

/// <summary>חיפוש במטלות, בהערות, בתגיות, בפרויקטים ובקישורים, גם בארכיון.</summary>
internal static class Search
{
    /// <summary>מפרויקט נעול מופיע רק השם, שגלוי גם בתפריט, גם כשהוא פתוח כרגע.</summary>
    public static List<SearchResult> Find(Board board, string text)
    {
        var words = Plain(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return [];
        bool Match(params string[] fields) => words.All(w => fields.Any(f => Plain(f).Contains(w, StringComparison.OrdinalIgnoreCase)));
        // השורה בהערה שבה נמצאה אחת המילים, כשהיא לא בשם
        string Line(string title, string note) => words.All(w => Plain(title).Contains(w, StringComparison.OrdinalIgnoreCase)) ? ""
            : note.Split('\r', '\n').FirstOrDefault(l => words.Any(w => Plain(l).Contains(w, StringComparison.OrdinalIgnoreCase)))?.Trim() ?? "";
        static string Join(params string[] parts) => string.Join(" \u2022 ", parts.Where(p => p.Length > 0));

        List<SearchResult> projects = [], open = [], notes = [], links = [], done = [];
        foreach (var project in board.Projects)
        {
            var locked = project.Lock is not null;
            var archived = project.Archived ? Say("archive") : "";
            if (Match(project.Name, locked ? "" : project.Note))
                projects.Add(new() { Title = project.Name, Detail = Join(archived, locked ? "" : Line(project.Name, project.Note)), Glyph = locked ? "\uE72E" : project.Recurring ? "\uE8EE" : "\uE8B7", Project = project });
            if (locked) continue;
            foreach (var note in project.Notes)
                if (Match(note.Name, note.Text)) notes.Add(new() { Title = note.Title, Detail = Join(archived, project.Name, Line(note.Title, note.Text)), Glyph = "\uE70B", Project = project, Note = note });
            foreach (var link in project.Links)
            {
                var note = project.LinkNotes.GetValueOrDefault(link) ?? "";
                if (Match(note, Links.Readable(link), Links.Project(board, link)?.Name ?? "")) links.Add(new() { Title = Links.Name(board, link, note), Detail = Join(archived, project.Name), Glyph = "\uE71B", Project = project, Link = link });
            }
        }
        var homes = board.Projects.DistinctBy(p => p.Id).ToDictionary(p => p.Id);
        foreach (var task in board.Tasks)
        {
            var project = task.ProjectId is { } id ? homes.GetValueOrDefault(id) : null;
            if (project?.Lock is not null || !Match(task.Title, task.Note, task.Tag)) continue;
            var archived = task.Done && project?.KeepsDone != true || project?.Archived == true;
            (task.Done ? done : open).Add(new()
            {
                Title = task.Title, Detail = Join(archived ? Say("archive") : "", project?.Name ?? "", Line(task.Title, task.Note)),
                Glyph = task.Done ? "\uE73A" : "\uE739", Tag = task.Tag, Project = project, Task = task,
            });
        }
        return [.. projects, .. open, .. notes, .. links, .. done];
    }

    /// <summary>גרש וגרשיים עבריים נמצאים גם כשמקלידים את אלה שבמקלדת.</summary>
    private static string Plain(string text) => text.Replace('\u05F3', '\'').Replace('\u2019', '\'').Replace('\u05F4', '"').Replace('\u201D', '"');
}
