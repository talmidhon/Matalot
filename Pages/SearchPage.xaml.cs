using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Matalot.Pages;

public sealed partial class SearchPage : UserControl
{
    private readonly Library _library;
    private readonly Action<SearchResult> _open;
    private List<SearchResult> _results = [];

    public SearchPage(Library library, Action<SearchResult> open)
    {
        (_library, _open) = (library, open);
        InitializeComponent();
        Empty.Text = Say("search.empty");
    }

    public void Show(string text)
    {
        var results = Search.Find(_library.Board, text);
        Empty.Visibility = results.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        // אותן תוצאות: הרשימה לא נבנית מחדש, והגלילה נשארת
        if (results.Count == _results.Count && results.Zip(_results).All(r => r.First.Same(r.Second))) return;
        List.ItemsSource = _results = results;
    }

    public void OpenFirst() { if (_results.Count > 0) _open(_results[0]); }

    /// <summary>חץ למטה מהשדה עובר לתוצאות.</summary>
    public void FocusResults() => (List.ContainerFromIndex(0) as Control)?.Focus(FocusState.Keyboard);

    private void List_ItemClick(object sender, ItemClickEventArgs args) => _open((SearchResult)args.ClickedItem);
}
