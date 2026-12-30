using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI.ViewManagement;

namespace Matalot;

/// <summary>
/// פריטים ברוחב משתנה, אחד ליד השני. מה שלא נכנס יורד לשורה הבאה, ולכן אין גלילה לצדדים.
/// אפשר לשנות את הסדר בגרירה: הפריט צמוד לעכבר, והאחרים מפנים לו מקום.
/// </summary>
public sealed partial class WrapRow : Panel
{
    private const double Threshold = 6;
    private readonly List<UIElement> _order = [];
    private readonly Dictionary<UIElement, Rect> _slots = [];
    private UIElement? _pressed, _dragged;
    private Point _start, _grip;
    private TranslateTransform _shift = new();
    private int _from;

    public WrapRow()
    {
        AddHandler(PointerPressedEvent, new PointerEventHandler(Pressed), true);
        AddHandler(PointerMovedEvent, new PointerEventHandler(Moved), true);
        AddHandler(PointerReleasedEvent, new PointerEventHandler((_, args) => { if (_dragged is not null) ReleasePointerCapture(args.Pointer); Finish(); }), true);
        PointerCanceled += (_, _) => Finish();
        PointerCaptureLost += (_, _) => Finish();
    }

    public double Spacing { get; set; } = 8;
    /// <summary>כל פריט בשורה משלו, לכל הרוחב.</summary>
    public bool Rows { get; set; }

    /// <summary>נקרא אחרי גרירה: מאיזה מקום ולאיזה מקום. null: אין גרירה.</summary>
    public Action<int, int>? Reordered { get; set; }
    /// <summary>האם שני פריטים יכולים להחליף מקום. null: כולם.</summary>
    public Func<UIElement, UIElement, bool>? SameKind { get; set; }

    public void Fill(IEnumerable<UIElement> items)
    {
        (_pressed, _dragged) = (null, null);
        Children.Clear();
        _order.Clear();
        _slots.Clear();
        foreach (var item in items) { Children.Add(item); _order.Add(item); }
    }

    /// <summary>הוספה והסרה של פריט אחד, בלי לבנות את השאר מחדש.</summary>
    public void Insert(int at, UIElement item)
    {
        Finish();
        _order.Insert(at, item);
        Children.Add(item);
    }

    public void Remove(UIElement item)
    {
        Finish();
        _order.Remove(item);
        _slots.Remove(item);
        Children.Remove(item);
    }

    protected override Size MeasureOverride(Size available)
    {
        foreach (var item in Children) item.Measure(new(available.Width, double.PositiveInfinity));
        return Place(available.Width);
    }

    protected override Size ArrangeOverride(Size final)
    {
        Place(final.Width);
        foreach (var item in Children) item.Arrange(_slots[item]);
        return final;
    }

    private Size Place(double width)
    {
        double x = 0, y = 0, row = 0, widest = 0;
        foreach (var item in _order)
        {
            var size = Rows ? new Size(width, item.DesiredSize.Height) : item.DesiredSize;
            if (x > 0 && x + size.Width > width) (x, y, row) = (0, y + row + Spacing, 0);
            _slots[item] = new(x, y, size.Width, size.Height);
            x += size.Width + Spacing;
            row = Math.Max(row, size.Height);
            widest = Math.Max(widest, x - Spacing);
        }
        return new(widest, y + row);
    }

    // ---- גרירה

    private void Pressed(object sender, PointerRoutedEventArgs args)
    {
        _pressed = null;
        var point = args.GetCurrentPoint(this);
        // במגע הגרירה שייכת לגלילה
        if (_dragged is not null || Reordered is null || _order.Count < 2 || args.Pointer.PointerDeviceType == PointerDeviceType.Touch || !point.Properties.IsLeftButtonPressed) return;
        Press(point.Position);
    }

    private void Press(Point at)
    {
        _start = at;
        _pressed = _order.FirstOrDefault(i => _slots[i].Contains(at));
    }

    private void Moved(object sender, PointerRoutedEventArgs args)
    {
        if (_pressed is null) return;
        var point = args.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed) { Finish(); return; }
        // הלכידה עוברת לכאן, ולכן השחרור לא נחשב ללחיצה על הקישור
        if (Drag(point.Position)) CapturePointer(args.Pointer);
    }

    /// <summary>true: הגרירה התחילה עכשיו.</summary>
    private bool Drag(Point at)
    {
        var began = false;
        if (_dragged is null)
        {
            if (_pressed is null || Math.Abs(at.X - _start.X) < Threshold && Math.Abs(at.Y - _start.Y) < Threshold) return false;
            began = true;
            _dragged = _pressed;
            _from = _order.IndexOf(_dragged);
            _grip = new(_start.X - _slots[_dragged].X, _start.Y - _slots[_dragged].Y);
            _dragged.RenderTransform = _shift = new();
            Canvas.SetZIndex(_dragged, 1);
            if (Rows) DragOrder.Lift((FrameworkElement)_dragged, true);
            Glide(true);
        }
        var over = _order.FindIndex(i => i != _dragged && SameKind?.Invoke(i, _dragged) != false && (Rows ? at.Y >= _slots[i].Top && at.Y <= _slots[i].Bottom : Middle(_slots[i], at)));
        if (over >= 0)
        {
            _order.Remove(_dragged);
            _order.Insert(over, _dragged);
            InvalidateMeasure();
            UpdateLayout();
        }
        var slot = _slots[_dragged];
        (_shift.X, _shift.Y) = (Rows ? 0 : at.X - _grip.X - slot.X, at.Y - _grip.Y - slot.Y);
        return began;
    }

    // רק החלק האמצעי של פריט מחליף מקום. אחרת פריט רחב וצר היו מתחלפים הלוך ושוב
    private static bool Middle(Rect slot, Point at) =>
        at.Y >= slot.Top && at.Y <= slot.Bottom && at.X >= slot.Left + slot.Width * .25 && at.X <= slot.Right - slot.Width * .25;

    private void Finish()
    {
        _pressed = null;
        if (_dragged is not { } item) return;
        _dragged = null;
        item.RenderTransform = null;
        Canvas.SetZIndex(item, 0);
        if (Rows) DragOrder.Lift((FrameworkElement)item, false);
        Glide(false);
        var to = _order.IndexOf(item);
        if (to != _from) Reordered?.Invoke(_from, to);
    }

    // רק בזמן גרירה, אחרת הפריטים היו עפים למקומם בכל פתיחה של דף
    private void Glide(bool on)
    {
        on &= new UISettings().AnimationsEnabled;
        foreach (var item in _order)
        {
            var visual = ElementCompositionPreview.GetElementVisual(item);
            if (!on || item == _dragged) { visual.ImplicitAnimations = null; continue; }
            var move = visual.Compositor.CreateVector3KeyFrameAnimation();
            move.Target = "Offset";
            move.Duration = TimeSpan.FromMilliseconds(160);
            move.InsertExpressionKeyFrame(1, "this.FinalValue");
            var all = visual.Compositor.CreateImplicitAnimationCollection();
            all["Offset"] = move;
            visual.ImplicitAnimations = all;
        }
    }
}
