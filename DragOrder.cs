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
/// ליד הקצה של מה שרואים הרשימה נגללת לבד.
/// הגרירה המובנית של WinUI לא פועלת בתפריט הצד, וברשימה היא קופצנית.
/// </summary>
internal sealed class DragOrder
{
    private const double Threshold = 6;
    // המרחק מהקצה שבו מתחילה הגלילה, והמהירות בקצה עצמו, בנקודות לשנייה. מעבר לקצה היא עולה עד פי שניים
    private const double Edge = 40, Pace = 600;
    private readonly UIElement _host;
    private readonly Func<FrameworkElement, (IReadOnlyList<FrameworkElement> Items, int Index)?> _find;
    private readonly Action<int, int> _move;
    private IReadOnlyList<FrameworkElement> _items = [];
    // כל שורה עם השורות שזזות איתה
    private FrameworkElement[][] _blocks = [];
    private TranslateTransform[][] _shifts = [];
    private double[] _tops = [], _heights = [], _targets = [];
    private int _from, _to;
    private ScrollViewer? _scroll;
    // הלחיצה במקום שלה בתוך הרשימה, והלחיצה והעכבר ביחס למה שרואים
    private double _start, _pressedAt, _mouse;
    // הגלילה שביקשו בגלגלת ועוד לא נעשתה
    private double _wheel;
    private bool _pressed, _dragging, _settling;
    // המהירות של כל שורה, כדי שתאיץ ותאט ולא תזנק. קבוצה עוברת מרחק גדול, ובלי זה רואים קפיצה
    private double[] _speeds = [];
    private readonly System.Diagnostics.Stopwatch _clock = new();
    // נבדק פעם אחת בגרירה, כי הבדיקה עצמה איטית
    private bool _animated;
    // שורות שאפשר לשחרר עליהן, והשורה שהנגררת נמצאת מעליה עכשיו. -1: אין
    private bool[] _takes = [];
    private int _onto = -1;
    private bool _sinking;
    // מהמרכז של שורה שמקבלת, בגבהים שלה: עד כאן הנגררת נעצרת לידה והשם שלה גלוי, ומכאן היא עוברת לצד השני
    private const double Near = .7, Past = -.1;

    /// <summary>find: השורה והקבוצה שלה, או null כשהאלמנט אינו שורה.</summary>
    public DragOrder(UIElement host, Func<FrameworkElement, (IReadOnlyList<FrameworkElement>, int)?> find, Action<int, int> move)
    {
        (_host, _find, _move) = (host, find, move);
        host.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(Pressed), true);
        host.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(Moved), true);
        host.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler(Wheel), true);
        host.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(Released), true);
        host.AddHandler(UIElement.PointerCanceledEvent, new PointerEventHandler((_, _) => Cancel()), true);
    }

    /// <summary>השורות שמתחת לשורה וזזות איתה, לפי השורה שנגררת. בלי זה כל שורה זזה לבד.</summary>
    public Func<FrameworkElement, FrameworkElement, IReadOnlyList<FrameworkElement>>? Under { get; init; }
    /// <summary>האם אפשר לשחרר על השורה (הראשונה) את הנגררת (השנייה), ולא רק לידה.</summary>
    public Func<FrameworkElement, FrameworkElement, bool>? Takes { get; init; }
    /// <summary>הנגררת שוחררה על שורה שמקבלת אותה: הנגררת, והשורה.</summary>
    public Action<FrameworkElement, FrameworkElement>? Took { get; init; }
    /// <summary>הנגררת נשארת על המסך גם אחרי ששוחררה על שורה, מיד אחריה.</summary>
    public Func<FrameworkElement, bool>? Stays { get; init; }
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
            Press(items, index);
            Point(args);
            (_start, _pressedAt) = (Place, _mouse);
            return;
        }
    }

    // המקום של העכבר בתוך הרשימה, שמשתנה גם כשהיא נגללת והעכבר עומד
    private double Place => _mouse + (_scroll?.VerticalOffset ?? 0);

    private void Point(PointerRoutedEventArgs args) => _mouse = args.GetCurrentPoint(_scroll).Position.Y;

    private void Press(IReadOnlyList<FrameworkElement> items, int index)
    {
        (_items, _from, _to, _wheel, _pressed) = (items, index, index, 0, true);
        DependencyObject? parent = items[index];
        while (parent is not null and not ScrollViewer) parent = VisualTreeHelper.GetParent(parent);
        _scroll = parent as ScrollViewer;
        // מול התוכן ולא מול מה שרואים, ולכן המקומות נכונים גם אחרי גלילה
        var space = _scroll?.Content as UIElement ?? _host;
        _blocks = items.Select(i => (FrameworkElement[])[i, .. Under?.Invoke(i, items[index]) ?? []]).ToArray();
        double Top(FrameworkElement row) => row.TransformToVisual(space).TransformPoint(default).Y;
        _tops = items.Select(Top).ToArray();
        _heights = _blocks.Select((b, i) => Top(b[^1]) + b[^1].ActualHeight - _tops[i]).ToArray();
    }

    private void Moved(object sender, PointerRoutedEventArgs args)
    {
        if (!_pressed) return;
        if (!args.GetCurrentPoint(_host).Properties.IsLeftButtonPressed) { Cancel(); return; }
        Point(args);
        if (Drag()) _host.CapturePointer(args.Pointer);
    }

    /// <summary>true: הגרירה התחילה עכשיו.</summary>
    private bool Drag()
    {
        var by = Place - _start;
        var row = _items[_from];
        var height = _heights[_from];
        var began = false;
        if (!_dragging)
        {
            if (Math.Abs(by) < Threshold || _items.Count < 2) return false;
            _dragging = began = true;
            _start += Math.Sign(by) * Threshold;
            by = Place - _start;
            // RenderTransform ולא Translation: על שורה של ListView ההזזה של Composition נכשלת
            _shifts = _blocks.Select(b => b.Select(i => { var shift = new TranslateTransform(); i.RenderTransform = shift; return shift; }).ToArray()).ToArray();
            _targets = new double[_items.Count];
            _speeds = new double[_items.Count];
            _takes = _items.Select((i, at) => at != _from && Takes?.Invoke(i, row) == true).ToArray();
            _animated = new UISettings().AnimationsEnabled;
            _clock.Restart();
            foreach (var part in _blocks[_from]) { Canvas.SetZIndex(part, 1); Lift(part, true); }
            CompositionTarget.Rendering += Frame;
            Started?.Invoke(row);
        }
        // כשבקצה שורה שמקבלת, אפשר להמשיך מעט הלאה כדי לעבור אותה
        by = Math.Clamp(by, _tops[0] - _tops[_from] - (_takes[0] ? _heights[0] / 4 : 0), _tops[^1] + _heights[^1] - _tops[_from] - height + (_takes[^1] ? _heights[^1] / 4 : 0));
        // שורה מפנה מקום כשהקצה של הנגררת עובר את אמצעה. לפי האמצע של הנגררת אי אפשר היה להגיע למקום האחרון
        double top = _tops[_from] + by, bottom = top + height;
        double Middle(int i) => _tops[i] + _heights[i] / 2;
        var others = Enumerable.Range(0, _items.Count);
        // המרחק מהמרכז של שורה שמקבלת. חיובי: הנגררת עוד לא עברה אותה
        double Off(int i) => (top + height / 2 - Middle(i)) / _heights[i] * (i < _from ? 1 : -1);
        bool Passed(int i) => _takes[i] ? Off(i) < Past : i > _from ? bottom > Middle(i) : top < Middle(i);
        _to = _from + others.Count(i => i > _from && Passed(i)) - others.Count(i => i < _from && Passed(i));
        var onto = -1;
        for (var i = 0; i < _items.Count; i++) if (_takes[i] && Off(i) is >= Past and <= Near) onto = i;
        if (onto != _onto)
        {
            if (_onto >= 0) Mark(_items[_onto], false);
            if (onto >= 0) Mark(_items[onto], true);
            _onto = onto;
        }
        // מעל שורה שמקבלת הנגררת נעצרת לידה, כדי שיראו לאן היא נכנסת
        Shift(_from, _targets[_from] = onto < 0 ? by : Middle(onto) + Near * _heights[onto] * (onto < _from ? 1 : -1) - height / 2 - _tops[_from]);
        for (var i = 0; i < _items.Count; i++)
            if (i != _from)
                _targets[i] = i > _from && i <= _to ? -height : i < _from && i >= _to ? height : 0;
        return began;
    }

    private void Shift(int block, double y) { foreach (var shift in _shifts[block]) shift.Y = y; }

    // רקע אטום לשורה הנגררת, כדי שהטקסט שלה לא יתערבב עם מה שמתחתיה
    internal static void Lift(FrameworkElement row, bool up)
    {
        var brush = !up ? null : new SolidColorBrush(row.ActualTheme == ElementTheme.Dark
            ? Windows.UI.Color.FromArgb(255, 58, 58, 58)
            : Windows.UI.Color.FromArgb(255, 238, 238, 238));
        if (row is ListViewItem { ContentTemplateRoot: Panel panel }) panel.Background = brush ?? new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        else if (row is Border border)
        {
            if (up) border.Background = brush;
            else border.ClearValue(Border.BackgroundProperty);
        }
        else if (row is Control control)
        {
            if (up) control.Background = brush;
            else control.ClearValue(Control.BackgroundProperty);
        }
    }

    // השורה שתקבל את הנגררת, בגוון עדין של צבע ההדגשה
    private static void Mark(FrameworkElement row, bool on)
    {
        if (row is not Control control) return;
        if (!on) { control.ClearValue(Control.BackgroundProperty); return; }
        var accent = (Windows.UI.Color)Application.Current.Resources["SystemAccentColor"];
        accent.A = 70;
        control.Background = new SolidColorBrush(accent);
    }

    private void Released(object sender, PointerRoutedEventArgs args)
    {
        _pressed = false;
        if (!_dragging || _settling) return;
        _host.ReleasePointerCapture(args.Pointer);
        Drop();
    }

    private void Wheel(object sender, PointerRoutedEventArgs args)
    {
        // בזמן גרירה העכבר שייך לכאן, והגלגלת לא מגיעה לרשימה
        if (_dragging && !_settling && !args.Handled) _wheel -= args.GetCurrentPoint(_host).Properties.MouseWheelDelta;
    }

    /// <summary>גלילה כשהעכבר ליד הקצה או מעבר לו, מהר יותר ככל שהוא רחוק יותר. השורה הנגררת נשארת צמודה לעכבר.</summary>
    private void Scroll(double time)
    {
        if (_scroll is not { ScrollableHeight: > 0 } scroll) return;
        var by = _wheel * (1 - Math.Exp(-20 * time));
        _wheel -= by;
        // רק אם העכבר זז לכיוון הקצה. מי שתפס שורה שבקצה וגורר ממנו והלאה לא רוצה לגלול
        double up = Edge - _mouse, down = _mouse - (scroll.ViewportHeight - Edge);
        if (up > 0 && _mouse < _pressedAt) by -= Pace * Math.Min(up / Edge, 2) * time;
        else if (down > 0 && _mouse > _pressedAt) by += Pace * Math.Min(down / Edge, 2) * time;
        // לא מעבר לשורות שאפשר לגרור ביניהן
        var now = scroll.VerticalOffset;
        if (by < 0) by = Math.Max(by, Math.Min(0, _tops[0] - 8 - now));
        else by = Math.Min(by, Math.Max(0, _tops[^1] + _heights[^1] + 8 - scroll.ViewportHeight - now));
        if (Math.Abs(by) > .01)
        {
            scroll.ChangeView(null, now + by, null, true);
            scroll.UpdateLayout();
        }
        Drag();
    }

    // השורה נוחתת במקומה, ורק אז הסדר עצמו משתנה
    private void Drop()
    {
        if (_onto >= 0)
        {
            var height = _heights[_from];
            if (Stays?.Invoke(_items[_from]) == true)
            {
                // מיד אחרי השורה שקיבלה אותה
                if (_onto > _from) (_to, _targets[_onto]) = (_onto, -height);
            }
            else
            {
                // נבלעת בשורה, והשאר סוגרות את הרווח
                for (var i = 0; i < _items.Count; i++) _targets[i] = i > _from ? -height : 0;
                _targets[_from] = _tops[_onto] - (_onto > _from ? height : 0) - _tops[_from];
                _sinking = _settling = true;
                return;
            }
        }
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
        if (!_settling) Scroll(time);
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
        if (_sinking) _items[_from].Opacity = _animated ? _items[_from].Opacity * decay : 0;
        if (!_settling || moving) return;
        var (from, to, onto) = (_from, _to, _onto);
        Clear();
        if (onto >= 0) Took?.Invoke(_items[from], _items[onto]);
        else if (from != to) _move(from, to);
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
        _dragging = _settling = _sinking = false;
        if (_onto >= 0) Mark(_items[_onto], false);
        _onto = -1;
        _items[_from].ClearValue(UIElement.OpacityProperty);
        foreach (var item in _blocks.SelectMany(b => b))
        {
            item.RenderTransform = null;
            Canvas.SetZIndex(item, 0);
        }
        foreach (var part in _blocks[_from]) Lift(part, false);
    }
}
