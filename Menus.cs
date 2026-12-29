using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Matalot;

/// <summary>תפריטים שנבנים בקוד, בכיוון עברי.</summary>
internal static class Menus
{
    public static MenuFlyout New()
    {
        var style = new Style(typeof(MenuFlyoutPresenter)) { BasedOn = (Style)Application.Current.Resources["DefaultMenuFlyoutPresenterStyle"] };
        style.Setters.Add(new Setter(FrameworkElement.FlowDirectionProperty, FlowDirection.RightToLeft));
        return new() { MenuFlyoutPresenterStyle = style };
    }

    public static void Add(this MenuFlyout menu, string key, bool enabled, Action act)
    {
        var item = new MenuFlyoutItem { Text = Say(key), IsEnabled = enabled };
        item.Click += (_, _) => act();
        menu.Items.Add(item);
    }
}
