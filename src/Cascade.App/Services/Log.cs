namespace Cascade.App.Services;

public static class Log
{
    private static readonly object Gate = new();
    private static string LogPath => Path.Combine(SettingsService.DataFolder, "cascade.log");

    public static void Write(string scope, Exception? ex)
    {
        if (ex == null) return;
        try
        {
            lock (Gate)
            {
                var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{scope}] {ex.GetType().Name}: {ex.Message}{Environment.NewLine}{ex.StackTrace}{Environment.NewLine}";
                File.AppendAllText(LogPath, line);
            }
        }
        catch
        {
            // logging must never throw
        }
    }

    public static void Info(string message)
    {
        try
        {
            lock (Gate)
            {
                File.AppendAllText(LogPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [info] {message}{Environment.NewLine}");
            }
        }
        catch
        {
            // ignore
        }
    }
}
