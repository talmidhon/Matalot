using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Matalot.Pages;

public sealed partial class SettingsPage : UserControl
{
    private readonly AppSettings _settings;
    private readonly Action _applyTheme, _showKeys, _backup, _showCounts;
    private readonly Action<FrameworkElement> _restore;

    public SettingsPage(AppSettings settings, Action applyTheme, Action showKeys, Action backup, Action<FrameworkElement> restore, Action showCounts)
    {
        (_settings, _applyTheme, _showKeys, _backup, _restore, _showCounts) = (settings, applyTheme, showKeys, backup, restore, showCounts);
        InitializeComponent();
        Theme.SelectedIndex = (int)settings.Theme;
        Calendar.SelectedIndex = settings.Gregorian ? 1 : 0;
        Counts.IsOn = !settings.HideCounts;
    }

    private void Backup_Click(object sender, RoutedEventArgs args) => _backup();

    private void Restore_Click(object sender, RoutedEventArgs args) => _restore((FrameworkElement)sender);

    private void Keys_Click(object sender, RoutedEventArgs args) => _showKeys();

    private void Calendar_SelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (Calendar.SelectedIndex < 0 || _settings.Gregorian == (Calendar.SelectedIndex == 1)) return;
        Dates.Gregorian = _settings.Gregorian = Calendar.SelectedIndex == 1;
        Settings.Save(_settings);
    }

    private void Counts_Toggled(object sender, RoutedEventArgs args)
    {
        if (_settings.HideCounts == !Counts.IsOn) return;
        _settings.HideCounts = !Counts.IsOn;
        _showCounts();
        Settings.Save(_settings);
    }

    private void Theme_SelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (Theme.SelectedIndex < 0 || (int)_settings.Theme == Theme.SelectedIndex) return;
        _settings.Theme = (ElementTheme)Theme.SelectedIndex;
        _applyTheme();
        Settings.Save(_settings);
    }
}
