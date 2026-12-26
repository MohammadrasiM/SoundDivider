using System.Windows;

namespace SoundDivider;

public partial class App : Application
{
    private EventWaitHandle? show;
    private RegisteredWaitHandle? listener;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\SoundDivider.Show", out bool first);
        if (!first)
        {
            show.Set();
            Shutdown();
            return;
        }

        var window = new MainWindow();
        MainWindow = window;
        listener = ThreadPool.RegisterWaitForSingleObject(show, (_, _) =>
            Dispatcher.InvokeAsync(window.Restore), null, Timeout.Infinite, false);
        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        listener?.Unregister(null);
        show?.Dispose();
        base.OnExit(e);
    }
}
