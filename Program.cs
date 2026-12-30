using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace Matalot;

public static class Program
{
    [STAThread]
    public static void Main()
    {
        Use();

        // מופע יחיד
        var name = "Local\\talmidhon.Matalot";
#if DEBUG
        // עותק בדיקה עם נתונים משלו יכול לרוץ לצד התוכנה המותקנת
        if (Environment.GetEnvironmentVariable("KIT_TEST_DATA") is { Length: > 0 } data) name += ".test." + data.Replace('\\', '/');
#endif
        AppLink.Use(name);
        using var instance = new Mutex(false, name);
        bool first;
        try { first = instance.WaitOne(0); }
        catch (AbandonedMutexException) { first = true; }
        if (!first) { AppLink.Send(AppLink.Given); return; }

        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(parameters =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            _ = new App();
        });
    }
}
