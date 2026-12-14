using Cascade.App.Services;
using Microsoft.UI.Xaml;

namespace Cascade.App;

public partial class App : Application
{
    public static MainWindow? Window { get; private set; }
    public static AppSettings Settings { get; internal set; } = new();

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            Log.Write("unhandled", e.Exception);
            e.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("domain", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Write("task", e.Exception);
            e.SetObserved();
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Settings = SettingsService.Load();
        NotificationService.Initialize();
        Window = new MainWindow();
        Window.Activate();

        var argv = Environment.GetCommandLineArgs();

        var install = argv.Any(a => string.Equals(a, "--install", StringComparison.OrdinalIgnoreCase));
        if (install)
        {
            var desktop = !argv.Any(a => string.Equals(a, "--no-desktop-shortcut", StringComparison.OrdinalIgnoreCase));
            var silent = argv.Any(a => string.Equals(a, "--quiet", StringComparison.OrdinalIgnoreCase));
            Window.DispatcherQueue.TryEnqueue(async () => await Window.RunInstallAsync(desktop, silent));
            return;
        }

        var uninstall = argv.Any(a => string.Equals(a, "--uninstall", StringComparison.OrdinalIgnoreCase));
        if (uninstall)
        {
            var quiet = argv.Any(a => string.Equals(a, "--quiet", StringComparison.OrdinalIgnoreCase));
            Window.DispatcherQueue.TryEnqueue(async () => await Window.RunUninstallAsync(quiet));
            return;
        }

        int i = Array.FindIndex(argv, a => string.Equals(a, "--screenshot", StringComparison.OrdinalIgnoreCase));
        if (i >= 0 && i + 1 < argv.Length)
        {
            var folder = argv[i + 1];
            var archive = i + 2 < argv.Length ? argv[i + 2] : null;
            Window.DispatcherQueue.TryEnqueue(async () => await Window.RunCaptureTourAsync(folder, archive));
            return;
        }

        Window.DispatcherQueue.TryEnqueue(() => DispatchArguments(argv));
    }

    /// <summary>Maps Explorer verbs and file associations onto in-app actions.</summary>
    private static void DispatchArguments(string[] argv)
    {
        if (Window == null) return;

        var extract = ValueAfter(argv, "--extract");
        if (!string.IsNullOrEmpty(extract))
        {
            Window.ExtractArchiveFromShell(extract);
            return;
        }

        var compress = ValueAfter(argv, "--compress") ?? ValueAfter(argv, "--compress-here");
        if (!string.IsNullOrEmpty(compress))
        {
            Window.CompressFromShell(compress);
            return;
        }

        foreach (var arg in argv.Skip(1))
        {
            if (arg.StartsWith("--", StringComparison.Ordinal)) continue;
            if (!File.Exists(arg)) continue;
            Window.OpenArchive(arg);
            return;
        }

        // Launching with a folder (for example from a shortcut) picks it up for compression.
        foreach (var arg in argv.Skip(1))
        {
            if (arg.StartsWith("--", StringComparison.Ordinal)) continue;
            if (Directory.Exists(arg)) Window.CompressFromShell(arg);
        }
    }

    private static string? ValueAfter(string[] argv, string name)
    {
        var index = Array.FindIndex(argv, a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));
        return index >= 0 && index + 1 < argv.Length ? argv[index + 1] : null;
    }
}
