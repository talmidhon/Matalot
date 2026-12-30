using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.Globalization;

namespace Matalot;

/// <summary>בחירת תאריך: היום, מחר או יום מהלוח.</summary>
internal static class DatePick
{
    /// <summary>chosen מקבל null כשמסירים את התאריך, ולא נקרא כשסוגרים בלי לבחור.</summary>
    public static void Show(FrameworkElement at, DateOnly? current, Action<DateOnly?> chosen)
    {
        var flyout = new Flyout { Placement = FlyoutPlacementMode.Bottom };
        void Choose(DateOnly? day)
        {
            flyout.Hide();
            if (day != current) chosen(day);
        }
        Button Choice(string key, Func<DateOnly?> day)
        {
            var button = new Button { Content = Say(key), HorizontalAlignment = HorizontalAlignment.Stretch };
            // התאריך נקבע בלחיצה, גם אם החלונית נשארה פתוחה אחרי חצות
            button.Click += (_, _) => Choose(day());
            return button;
        }

        var near = new Grid { ColumnSpacing = 8 };
        near.ColumnDefinitions.Add(new());
        near.ColumnDefinitions.Add(new());
        var tomorrow = Choice("date.tomorrow", () => Dates.Today.AddDays(1));
        Grid.SetColumn(tomorrow, 1);
        near.Children.Add(Choice("date.today", () => Dates.Today));
        near.Children.Add(tomorrow);

        var calendar = new CalendarView
        {
            CalendarIdentifier = Dates.Gregorian ? CalendarIdentifiers.Gregorian : CalendarIdentifiers.Hebrew,
            Language = "he-IL", FirstDayOfWeek = Windows.Globalization.DayOfWeek.Sunday, BorderThickness = default,
            Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
        };
        // צהריים, כדי ששעון קיץ לא יעביר ליום אחר
        DateTimeOffset Noon(DateOnly day) => new(day.ToDateTime(new TimeOnly(12, 0)));
        if (current is { } day)
        {
            calendar.SelectedDates.Add(Noon(day));
            calendar.SetDisplayDate(Noon(day));
        }
        calendar.SelectedDatesChanged += (_, args) =>
        {
            // לחיצה על היום שכבר נבחר משאירה אותו
            if (args.AddedDates.Count > 0) Choose(DateOnly.FromDateTime(args.AddedDates[0].LocalDateTime));
            else flyout.Hide();
        };

        var panel = new StackPanel { Spacing = 8, FlowDirection = FlowDirection.RightToLeft };
        panel.Children.Add(near);
        panel.Children.Add(calendar);
        if (current is not null) panel.Children.Add(Choice("date.none", () => null));
        flyout.Content = panel;
        flyout.ShowAt(at);
    }
}
