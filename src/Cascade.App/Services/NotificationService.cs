using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace Cascade.App.Services;

public static class NotificationService
{
    private static bool _initialized;
    private static bool _available;

    public static void Initialize()
    {
        if (_initialized) return;
        _initialized = true;
        try
        {
            AppNotificationManager.Default.Register();
            _available = true;
        }
        catch (Exception ex)
        {
            _available = false;
            Log.Write("toast-init", ex);
        }
    }

    /// <summary>Sends a system toast. Falls back silently when notifications are unavailable.</summary>
    public static void Notify(string title, string message)
    {
        if (!App.Settings.NotifyOnCompletion) return;
        if (!_available) return;

        try
        {
            var notification = new AppNotificationBuilder()
                .AddText(title)
                .AddText(message)
                .BuildNotification();
            AppNotificationManager.Default.Show(notification);
        }
        catch (Exception ex)
        {
            Log.Write("toast", ex);
        }
    }

    public static void Shutdown()
    {
        if (!_available) return;
        try
        {
            AppNotificationManager.Default.Unregister();
        }
        catch
        {
            // ignore
        }
    }
}
