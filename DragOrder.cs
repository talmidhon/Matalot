using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.UI.ViewManagement;

namespace Matalot;

/// <summary>
/// שינוי סדר בגרירה: השורה הנגררת צמודה לעכבר, והאחרות מפנות לה מקום בתנועה רציפה.
/// הגרירה המובנית של WinUI לא פועלת בתפריט הצד, וברשימה היא קופצנית.
/// </summary>
internal sealed class DragOrder
{
    private const double Threshold = 6;
    private readonly UIElement _host;
    private readonly Func<FrameworkElement> _space;
    private readonly Func<FrameworkElement, (IReadOnlyList<FrameworkElement> Items, int Index)?> _find;
    private readonly Action<int, int> _move;
    private IReadOnlyList<FrameworkElement> _items = [];
    // כל שורה עם השורות שזזות איתה
    private FrameworkElement[][] _blocks = [];
    private TranslateTransform[][] _shifts = [];
    private double[] _tops = [], _heights = [], _targets = [];
    private int _from, _to;
    private double _start;
    private bool _pressed, _dragging, _settling;
    // המהירות של כל שורה, כדי שתאיץ ותאט ולא תזנק. קבוצה עוברת מרחק גדול, ובלי זה רואים קפיצה
    private double[] _speeds = [];
    private readonly System.Diagnostics.Stopwatch _clock = new();
    // נבדק פעם אחת בגרירה, כי הבדיקה עצמה איטית
    private bool _animated;

    /// <summary>space: מה שהמיקומים נמדדים מולו. find: השורה והקבוצה שלה, או null כשהאלמנט אינו שורה.</summary>
    public DragOrder(UIElement host, Func<FrameworkElement> space, Func<FrameworkElement, (IReadOnlyList<FrameworkElement>, int)?> find, Action<int, int> move)
    {
        (_host, _space, _find, _move) = (host, space, find, move);
        host.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(Pressed), true);
        host.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(Moved), true);
        host.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(Released), true);
        host.AddHandler(UIElement.PointerCanceledEvent, new PointerEventHandler((_, _) => Cancel()), true);
    }

    /// <summary>השורות שמתחת לשורה וזזות איתה, לפי השורה שנגררת. בלי זה כל שורה זזה לבד.</summary>
    public Func<FrameworkElement, FrameworkElement, IReadOnlyList<FrameworkElement>>? Under { get; init; }
    /// <summary>נקרא כשמתחילה גרירה, עם השורה הנגררת, וכשהיא נגמרת.</summary>
    public Action<FrameworkElement>? Started { get; init; }
    public Action? Ended { get; init; }

    private void Pressed(object sender, PointerRoutedEventArgs args)
    {
        _pressed = false;
        // במגע הגרירה שייכת לגלילה
        if (_settling || args.Pointer.PointerDeviceType == PointerDeviceType.Touch || !args.GetCurrentPoint(_host).Properties.IsLeftButtonPressed) return;
        for (var element = args.OriginalSource as DependencyObject; element is not null && element != _host; element = VisualTreeHelper.GetParent(element))
        {
            if (element is ButtonBase or TextBox) return;
            if (element is not FrameworkElement row || _find(row) is not var (items, index)) continue;
            Press(items, index, args.GetCurrentPoint(_space()).Position.Y);
            return;
        }
    }

    private void Press(IReadOnlyList<FrameworkElement> items, int index, double y)
    {
        var space = _space();
        (_items, _from, _to, _start, _pressed) = (items, index, index, y, true);
        _blocks = items.Select(i => (FrameworkElement[])[i, .. Under?.Invoke(i, items[index]) ?? []]).ToArray();
        double Top(FrameworkElement row) => row.TransformToVisual(space).TransformPoint(default).Y;
        _tops = items.Select(Top).ToArray();
        _heights = _blocks.Select((b, i) => Top(b[^1]) + b[^1].ActualHeight - _tops[i]).ToArray();
    }

    private void Moved(object sender, PointerRoutedEventArgs args)
    {
        if (!_pressed) return;
        if (!args.GetCurrentPoint(_host).Properties.IsLeftButtonPressed) { Cancel(); return; }
        if (Drag(args.GetCurrentPoint(_space()).Position.Y)) _host.CapturePointer(args.Pointer);
    }

    /// <summary>true: הגרירה התחילה עכשיו.</summary>
    private bool Drag(double y)
    {
        var by = y - _start;
        var row = _items[_from];
        var height = _heights[_from];
        var began = false;
        if (!_dragging)
        {
            if (Math.Abs(by) < Threshold || _items.Count < 2) return false;
            _dragging = began = true;
            _start += Math.Sign(by) * Threshold;
            by = y - _start;
            // RenderTransform ולא Translation: על שורה של ListView ההזזה של Composition נכשלת
            _shifts = _blocks.Select(b => b.Select(i => { var shift = new TranslateTransform(); i.RenderTransform = shift; return shift; }).ToArray()).ToArray();
            _targets = new double[_items.Count];
            _speeds = new double[_items.Count];
            _animated = new UISettings().AnimationsEnabled;
            _clock.Restart();
            foreach (var part in _blocks[_from]) { Canvas.SetZIndex(part, 1); Lift(part, true); }
            CompositionTarget.Rendering += Frame;
            Started?.Invoke(row);
        }
        by = Math.Clamp(by, _tops[0] - _tops[_from], _tops[^1] + _heights[^1] - _tops[_from] - height);
        Shift(_from, _targets[_from] = by);
        // שורה מפנה מקום כשהקצה של הנגררת עובר את אמצעה. לפי האמצע של הנגררת אי אפשר היה להגיע למקום האחרון
        double top = _tops[_from] + by, bottom = top + height;
        double Middle(int i) => _tops[i] + _heights[i] / 2;
        var others = Enumerable.Range(0, _items.Count);
        _to = _from + others.Count(i => i > _from && bottom > Middle(i)) - others.Count(i => i < _from && top < Middle(i));
        for (var i = 0; i < _items.Count; i++)
            if (i != _from)
                _targets[i] = i > _from && i <= _to ? -height : i < _from && i >= _to ? height : 0;
        return began;
    }

    private void Shift(int block, double y) { foreach (var shift in _shifts[block]) shift.Y = y; }

    // רקע אטום לשורה הנגררת, כדי שהטקסט שלה לא יתערבב עם מה שמתחתיה
    private static void Lift(FrameworkElement row, bool up)
    {
        var brush = !up ? null : new SolidColorBrush(row.ActualTheme == ElementTheme.Dark
            ? Windows.UI.Color.FromArgb(255, 58, 58, 58)
            : Windows.UI.Color.FromArgb(255, 238, 238, 238));
        if (row is ListViewItem { ContentTemplateRoot: Panel panel }) panel.Background = brush ?? new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        else if (row is Control control)
        {
            if (up) control.Background = brush;
            else control.ClearValue(Control.BackgroundProperty);
        }
    }

    private void Released(object sender, PointerRoutedEventArgs args)
    {
        _pressed = false;
        if (!_dragging || _settling) return;
        _host.ReleasePointerCapture(args.Pointer);
        Drop();
    }

    // השורה נוחתת במקומה, ורק אז הסדר עצמו משתנה
    private void Drop()
    {
        var rest = _to > _from ? _tops[_to] + _heights[_to] - _heights[_from] : _tops[_to];
        _targets[_from] = rest - _tops[_from];
        _settling = true;
    }

    // בכל פריים כל שורה מתקרבת ליעד שלה
    private void Frame(object? sender, object args)
    {
        // קפיץ בלי תנודות, לפי הזמן שעבר ולא לפי מספר הפריימים. כל מרחק נגמר באותו זמן, כרבע שנייה
        const double pull = 26;
        var time = Math.Min(_clock.Elapsed.TotalSeconds, .05);
        _clock.Restart();
        var decay = Math.Exp(-pull * time);
        var moving = false;
        for (var i = 0; i < _shifts.Length; i++)
        {
            // הנגררת צמודה לעכבר, וזזה לבד רק אחרי השחרור
            if (i == _from && !_settling) continue;
            var off = _shifts[i][0].Y - _targets[i];
            if (!_animated || Math.Abs(off) < .5 && Math.Abs(_speeds[i]) < 30) { _speeds[i] = 0; Shift(i, _targets[i]); continue; }
            var push = (_speeds[i] + pull * off) * time;
            _speeds[i] = (_speeds[i] - pull * push) * decay;
            Shift(i, _targets[i] + (off + push) * decay);
            moving = true;
        }
        if (!_settling || moving) return;
        var (from, to) = (_from, _to);
        Clear();
        if (from != to) _move(from, to);
        Ended?.Invoke();
    }

    private void Cancel()
    {
        _pressed = false;
        if (!_dragging || _settling) return;
        Clear();
        Ended?.Invoke();
    }

    private void Clear()
    {
        CompositionTarget.Rendering -= Frame;
        _dragging = _settling = false;
        foreach (var item in _blocks.SelectMany(b => b))
        {
            item.RenderTransform = null;
            Canvas.SetZIndex(item, 0);
        }
        foreach (var part in _blocks[_from]) Lift(part, false);
    }
}
