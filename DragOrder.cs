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
    private TranslateTransform[] _shifts = [];
    private double[] _tops = [], _targets = [];
    private int _from, _to;
    private double _start;
    private bool _pressed, _dragging, _settling;
    // נבדק פעם אחת בגרירה, כי הבדיקה עצמה איטית
    private double _ease;

    /// <summary>space: מה שהמיקומים נמדדים מולו. find: השורה והקבוצה שלה, או null כשהאלמנט אינו שורה.</summary>
    public DragOrder(UIElement host, Func<FrameworkElement> space, Func<FrameworkElement, (IReadOnlyList<FrameworkElement>, int)?> find, Action<int, int> move)
    {
        (_host, _space, _find, _move) = (host, space, find, move);
        host.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(Pressed), true);
        host.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(Moved), true);
        host.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(Released), true);
        host.AddHandler(UIElement.PointerCanceledEvent, new PointerEventHandler((_, _) => Cancel()), true);
    }

    /// <summary>נקרא כשמתחילה גרירה וכשהיא נגמרת.</summary>
    public Action? Started { get; init; }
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
        _tops = items.Select(i => i.TransformToVisual(space).TransformPoint(default).Y).ToArray();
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
        var began = false;
        if (!_dragging)
        {
            if (Math.Abs(by) < Threshold || _items.Count < 2) return false;
            _dragging = began = true;
            _start += Math.Sign(by) * Threshold;
            by = y - _start;
            // RenderTransform ולא Translation: על שורה של ListView ההזזה של Composition נכשלת
            _shifts = _items.Select(i => { var shift = new TranslateTransform(); i.RenderTransform = shift; return shift; }).ToArray();
            _targets = new double[_items.Count];
            _ease = new UISettings().AnimationsEnabled ? .22 : 1;
            Canvas.SetZIndex(row, 1);
            Lift(row, true);
            CompositionTarget.Rendering += Frame;
            Started?.Invoke();
        }
        by = Math.Clamp(by, _tops[0] - _tops[_from], _tops[^1] + _items[^1].ActualHeight - _tops[_from] - row.ActualHeight);
        _shifts[_from].Y = _targets[_from] = by;
        // שורה מפנה מקום כשהקצה של הנגררת עובר את אמצעה. לפי האמצע של הנגררת אי אפשר היה להגיע למקום האחרון
        double top = _tops[_from] + by, bottom = top + row.ActualHeight;
        double Middle(int i) => _tops[i] + _items[i].ActualHeight / 2;
        var others = Enumerable.Range(0, _items.Count);
        _to = _from + others.Count(i => i > _from && bottom > Middle(i)) - others.Count(i => i < _from && top < Middle(i));
        for (var i = 0; i < _items.Count; i++)
            if (i != _from)
                _targets[i] = i > _from && i <= _to ? -row.ActualHeight : i < _from && i >= _to ? row.ActualHeight : 0;
        return began;
    }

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
        var row = _items[_from];
        var rest = _to > _from ? _tops[_to] + _items[_to].ActualHeight - row.ActualHeight : _tops[_to];
        _targets[_from] = rest - _tops[_from];
        _settling = true;
    }

    // בכל פריים כל שורה מתקרבת ליעד שלה
    private void Frame(object? sender, object args)
    {
        var moving = false;
        for (var i = 0; i < _shifts.Length; i++)
        {
            var left = _targets[i] - _shifts[i].Y;
            if (Math.Abs(left) < .5) _shifts[i].Y = _targets[i];
            else { _shifts[i].Y += left * _ease; moving = true; }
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
        foreach (var item in _items)
        {
            item.RenderTransform = null;
            Canvas.SetZIndex(item, 0);
        }
        Lift(_items[_from], false);
    }
}
