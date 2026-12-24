using HomeNetworkWatcher.App.Ui;

namespace HomeNetworkWatcher.App;

internal static class Program
{
    private const string MutexName = @"Local\HomeNetworkWatcher.SingleInstance";
    internal const string ShowEventName = @"Local\HomeNetworkWatcher.Show";

    [STAThread]
    private static void Main(string[] args)
    {
        using var mutex = new Mutex(false, MutexName);
        var waitForOld = args.Contains("--elevated-restart") ? TimeSpan.FromSeconds(15) : TimeSpan.Zero;
        bool owned;
        try
        {
            owned = mutex.WaitOne(waitForOld);
        }
        catch (AbandonedMutexException)
        {
            owned = true;
        }

        if (!owned)
        {
            // Already running: bring that window forward instead of starting a second watcher.
            try
            {
                using var show = EventWaitHandle.OpenExisting(ShowEventName);
                show.Set();
            }
            catch (WaitHandleCannotBeOpenedException)
            {
            }

            return;
        }

        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
            MessageBox.Show(e.Exception.Message, "Home Network Watcher", MessageBoxButtons.OK, MessageBoxIcon.Error);

        using var services = AppServices.Create();
        Application.Run(new MainForm(services, startMinimized: args.Contains("--minimized") || services.Watcher.Settings.StartMinimized));
        mutex.ReleaseMutex();
    }
}
