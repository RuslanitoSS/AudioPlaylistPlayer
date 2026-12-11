using Microsoft.Extensions.DependencyInjection;
using AudioPlaylistPlayer.Core.Models;
using AudioPlaylistPlayer.Core.Persistence;
using AudioPlaylistPlayer.Core.Playback;

namespace AudioPlaylistPlayer.Mobile;

public partial class App : Application
{
    public App()
    {
        InitializeComponent();

        // ИСПРАВЛЕНИЕ КРАША: любое необработанное исключение (например, при ошибке
        // навигации или воспроизведения на Android) раньше завершало процесс.
        // Теперь показываем сообщение и остаёмся в приложении.
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
#if ANDROID
        Java.Lang.Thread.DefaultUncaughtExceptionHandler = new LogCrashHandler();
#endif
    }

    private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        var ex = e.ExceptionObject as Exception;
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            try
            {
                // ИСПРАВЛЕНИЕ СБОРКИ: `Windows` — это свойство экземпляра Application,
                // а обработчик статический (CS0120). Берём текущее приложение через Current.
                var page = (Current as Application)?.Windows?.FirstOrDefault()?.Page;
                if (page is not null)
                    await page.DisplayAlertAsync(
                        "Непредвиденная ошибка",
                        ex?.Message ?? "Неизвестная ошибка.",
                        "ОК");
            }
            catch
            {
                // не должны ронять приложение из-за обработки краша
            }
        });
    }

#if ANDROID
    private sealed class LogCrashHandler : Java.Lang.Object, Java.Lang.Thread.IUncaughtExceptionHandler
    {
        public void UncaughtException(Java.Lang.Thread thread, Java.Lang.Throwable ex)
        {
            System.Diagnostics.Debug.WriteLine($"[UNCAUGHT] {ex}");
        }
    }
#endif

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var window = new Window(new AppShell());
        window.Stopped += (_, _) => SaveState();
        window.Destroying += (_, _) => SaveState();
        return window;
    }

    private static void SaveState()
    {
        try
        {
            var services = IPlatformApplication.Current?.Services;
            if (services is null) return;

            var store = services.GetRequiredService<AppStateStore>();
            var library = services.GetRequiredService<MusicLibrary>();
            var playlists = services.GetRequiredService<PlaylistLibrary>();
            var settings = services.GetRequiredService<AppSettings>();
            var player = services.GetRequiredService<PlayerController>();

            store.SaveFrom(MauiProgram.StateFilePath, library, playlists, settings, player);
        }
        catch
        {
            // Не должны ронять приложение из-за ошибки сохранения
        }
    }
}
