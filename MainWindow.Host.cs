namespace Matalot;

// מה שהמסך המשותף צריך לדעת על התוכנה.
public sealed partial class MainWindow : IShellHost
{
    LogFile IShellHost.Log => AppInfo.Log;
    MenuChoices IShellHost.Choices => new(_settings.AutoUpdate, _settings.Beta, _settings.DebugUntil, _settings.AutoTried);
    bool IShellHost.Busy => _updating || Typing;
#if DEBUG
    bool IShellHost.CanInstall => false;
#endif

    bool IShellHost.Save(MenuChoices choices)
    {
        var before = ((IShellHost)this).Choices;
        Set(choices);
        if (Settings.Save(_settings)) return true;
        Set(before);
        return false;

        void Set(MenuChoices c) => (_settings.AutoUpdate, _settings.Beta, _settings.DebugUntil, _settings.AutoTried) = (c.AutoUpdate, c.Beta, c.DebugUntil, c.AutoTried);
    }

    Task IShellHost.RefreshAsync() => RefreshAsync();

    async Task<AppRelease?> IShellHost.FindUpdateAsync(CancellationToken token)
    {
        AppInfo.Updates.Beta = _settings.Beta;
        return await Task.Run(() => { InstallerUpdate.Clean(AppInfo.Identity); return AppInfo.Updates.CheckAsync(token); }, token);
    }

    void IShellHost.OnUpdating(bool started)
    {
        OnUpdating(started);
    }

    Task IShellHost.InstallUpdateAsync(IProgress<double> progress, CancellationToken token) =>
        InstallerUpdate.UpdateAsync(AppInfo.Updates, AppInfo.Identity, progress, token);

    string IShellHost.CreateReport() => FaultReport.Create(Settings.DataDir, AppInfo.Identity, AppInfo.Log,
    [
        ("Automatic update", _settings.AutoUpdate), ("Trial versions", _settings.Beta), ("Language", Texts.Current.Language),
    ]);
}
