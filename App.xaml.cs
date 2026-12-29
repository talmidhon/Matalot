using Microsoft.UI.Xaml;

namespace Matalot;

public partial class App : Application
{
    private Window? _window;

    public App()
    {
        InitializeComponent();
        // תקלה שלא טופלה נרשמת ביומן, כדי שתופיע בדיווח
        UnhandledException += (_, args) => AppInfo.Log.Write("תקלה שלא טופלה", args.Exception);
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = new MainWindow();
        _window.Activate();
    }
}
