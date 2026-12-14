using Microsoft.Win32;

namespace Cascade.App.Services;

/// <summary>
/// Registers Explorer integration under HKCU only (no elevation required).
/// On Windows 11 these verbs appear under "显示更多选项" because the modern menu
/// requires a packaged sparse manifest.
/// </summary>
public static class ShellIntegration
{
    private const string VerbKey = "Cascade.Open";
    private const string ExtractVerbKey = "Cascade.ExtractHere";

    public static string ExecutablePath
    {
        get
        {
            var exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe) && exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return exe;
            return Path.Combine(AppContext.BaseDirectory, "Cascade.exe");
        }
    }

    public static bool IsContextMenuRegistered()
    {
        try
        {
            using var fileKey = Registry.CurrentUser.OpenSubKey($@"Software\Classes\*\shell\{VerbKey}");
            using var dirKey = Registry.CurrentUser.OpenSubKey($@"Software\Classes\Directory\shell\{ExtractVerbKey}");
            return fileKey != null && dirKey != null;
        }
        catch
        {
            return false;
        }
    }

    public static void RegisterContextMenu()
    {
        var exe = ExecutablePath;
        var icon = $"{exe},0";

        // Files: open with Cascade
        WriteVerb($@"Software\Classes\*\shell\{VerbKey}", "用 Cascade 打开",
            $"\"{exe}\" \"%1\"", icon, multiSelect: true);
        // Files: extract here
        WriteVerb($@"Software\Classes\*\shell\{ExtractVerbKey}", "解压到此处",
            $"\"{exe}\" --extract \"%1\"", icon, multiSelect: false);
        // Directories: create archive
        WriteVerb($@"Software\Classes\Directory\shell\Cascade.Compress", "用 Cascade 创建压缩包",
            $"\"{exe}\" --compress \"%1\"", icon, multiSelect: false);
        // Directory background: create archive from folder
        WriteVerb($@"Software\Classes\Directory\Background\shell\Cascade.CompressHere", "在这里创建压缩包",
            $"\"{exe}\" --compress-here \"%V\"", icon, multiSelect: false);
    }

    private static void WriteVerb(string path, string label, string command, string icon, bool multiSelect)
    {
        using var key = Registry.CurrentUser.CreateSubKey(path);
        key.SetValue(null, label);
        key.SetValue("Icon", icon);
        if (multiSelect) key.SetValue("MultiSelectModel", "Player");
        using var cmd = key.CreateSubKey("command");
        cmd.SetValue(null, command);
    }

    public static void UnregisterContextMenu()
    {
        DeleteTree($@"Software\Classes\*\shell\{VerbKey}");
        DeleteTree($@"Software\Classes\*\shell\{ExtractVerbKey}");
        DeleteTree($@"Software\Classes\Directory\shell\Cascade.Compress");
        DeleteTree($@"Software\Classes\Directory\Background\shell\Cascade.CompressHere");
    }

    private static readonly string[] AssociatedExtensions =
    {
        ".7z", ".rar", ".tar", ".gz", ".tgz", ".bz2", ".xz", ".zst", ".cab", ".iso",
    };

    public static void RegisterAssociations()
    {
        var exe = ExecutablePath;
        foreach (var ext in AssociatedExtensions)
        {
            using var key = Registry.CurrentUser.CreateSubKey($@"Software\Classes\Cascade{ext}");
            key.SetValue(null, $"Cascade {ext} 压缩包");
            key.SetValue("FriendlyTypeName", $"Cascade {ext} 压缩包");
            using (var icon = key.CreateSubKey("DefaultIcon"))
            {
                icon.SetValue(null, $"{exe},0");
            }
            using (var cmd = key.CreateSubKey(@"shell\open\command"))
            {
                cmd.SetValue(null, $"\"{exe}\" \"%1\"");
            }
            using (var open = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{ext}\OpenWithProgids"))
            {
                open.SetValue($"Cascade{ext}", Array.Empty<byte>(), RegistryValueKind.Binary);
            }
        }
        NotifyShell();
    }

    public static void UnregisterAssociations()
    {
        foreach (var ext in AssociatedExtensions)
        {
            DeleteTree($@"Software\Classes\Cascade{ext}");
            try
            {
                using var open = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{ext}\OpenWithProgids", writable: true);
                open?.DeleteValue($"Cascade{ext}", throwOnMissingValue: false);
            }
            catch
            {
                // ignore
            }
        }
        NotifyShell();
    }

    /// <summary>Adds Cascade to the "Open with" list and the installed applications key.</summary>
    public static void RegisterApplicationEntry()
    {
        var exe = ExecutablePath;
        try
        {
            using var app = Registry.CurrentUser.CreateSubKey(@"Software\Classes\Applications\Cascade.exe");
            app.SetValue("FriendlyAppName", "Cascade");
            using (var cmd = app.CreateSubKey(@"shell\open\command"))
            {
                cmd.SetValue(null, $"\"{exe}\" \"%1\"");
            }

            using var capability = Registry.CurrentUser.CreateSubKey(
                @"Software\Cascade\Capabilities");
            capability.SetValue("ApplicationName", "Cascade");
            capability.SetValue("ApplicationDescription", "现代化的压缩包管理器");

            using var registered = Registry.CurrentUser.CreateSubKey(
                @"Software\RegisteredApplications");
            registered.SetValue("Cascade", @"Software\Cascade\Capabilities");
        }
        catch (Exception ex)
        {
            Log.Write("assoc", ex);
        }
    }

    private static void DeleteTree(string path)
    {
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(path, throwOnMissingSubKey: false);
        }
        catch
        {
            // ignore
        }
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

    private static void NotifyShell() => SHChangeNotify(0x08000000, 0x0000, IntPtr.Zero, IntPtr.Zero);
}
