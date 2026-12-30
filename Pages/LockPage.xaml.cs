using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Matalot.Pages;

/// <summary>מה שמוצג במקום פרויקט נעול.</summary>
public sealed partial class LockPage : UserControl
{
    private readonly Shell _shell;
    private readonly Library _library;
    private readonly Project _project;
    private readonly Action _opened;

    public LockPage(Shell shell, Library library, Project project, Action opened, bool focus)
    {
        (_shell, _library, _project, _opened) = (shell, library, project, opened);
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            if (focus) DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => Password.Focus(FocusState.Programmatic));
            if (_project.Lock?.Hello is not null && await Hello.SupportedAsync()) HelloButton.Visibility = Visibility.Visible;
        };
    }

    private async void Open_Click(object sender, RoutedEventArgs args) => await OpenAsync();

    private async void Password_KeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key != VirtualKey.Enter) return;
        args.Handled = true;
        await OpenAsync();
    }

    private async Task OpenAsync()
    {
        if (Password.Password.Length == 0 || !OpenButton.IsEnabled || _project.Lock is not { } info) return;
        var password = Password.Password;
        await TryAsync(async () => await Task.Run(() => Cipher.Derive(password, info.Salt)), "lock.wrong");
    }

    private async void Hello_Click(object sender, RoutedEventArgs args)
    {
        if (_project.Lock?.Hello is { } wrap) await TryAsync(() => Hello.UnwrapAsync(wrap), "lock.hello.failed");
    }

    private async Task TryAsync(Func<Task<byte[]?>> key, string failed)
    {
        OpenButton.IsEnabled = HelloButton.IsEnabled = false;
        Ring.IsActive = true;
        try
        {
            if (await key() is not { } opened) return;
            _library.Unlock(_project, opened);
            _shell.Problem.IsOpen = false;
            _opened();
        }
        catch (Exception ex) when (ex is CryptographicException or COMException or FormatException or System.Text.Json.JsonException)
        {
            AppInfo.Log.Write($"פתיחת פרויקט נעול נכשלה: {ex.GetType().Name}");
            _shell.ShowProblem(Say(failed));
            Password.SelectAll();
        }
        finally
        {
            OpenButton.IsEnabled = HelloButton.IsEnabled = true;
            Ring.IsActive = false;
        }
    }
}
