using System.Diagnostics;
using System.Reflection;
using Microsoft.Win32;

namespace Cascade.App.Services;

/// <summary>
/// Per-user installation without elevation: files land in %LOCALAPPDATA%\Programs\Cascade,
/// the uninstall entry, shortcuts and shell verbs are written under HKCU.
/// The setup package is a 7-Zip SFX that extracts to a temp folder and runs "Cascade.exe --install".
/// </summary>
public static class Installer
{
    public const string ProductName = "Cascade";
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Cascade";

    public static string InstallDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", ProductName);

    public static string InstalledExe => Path.Combine(InstallDirectory, "Cascade.exe");

    public static bool IsInstalled => File.Exists(InstalledExe);

    public static string SourceDirectory
    {
        get
        {
            var exe = Environment.ProcessPath;
            return string.IsNullOrEmpty(exe)
                ? AppContext.BaseDirectory
                : Path.GetDirectoryName(exe) ?? AppContext.BaseDirectory;
        }
    }

    /// <summary>Copies the running payload into place and wires up shortcuts and registry entries.</summary>
    public static int Install(bool createDesktopShortcut, out string message)
    {
        try
        {
            var source = SourceDirectory;
            var target = InstallDirectory;

            if (IsRunningFromInstallDirectory())
            {
                message = $"Cascade 正在运行，请先退出程序再重新安装。\n\n当前版本仍在 {target}，无需卸载。";
                return 2;
            }

            if (!string.Equals(Path.GetFullPath(source).TrimEnd('\\'),
                    Path.GetFullPath(target).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            {
                CopyDirectory(source, target);
            }

            CreateShortcut(InstalledExe, Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs", $"{ProductName}.lnk"));

            if (createDesktopShortcut)
            {
                CreateShortcut(InstalledExe, Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), $"{ProductName}.lnk"));
            }

            WriteUninstallEntry();
            ShellIntegration.RegisterApplicationEntry();
            ShellIntegration.RegisterContextMenu();
            ShellIntegration.RegisterAssociations();

            message = $"已安装到 {target}";
            return 0;
        }
        catch (Exception ex)
        {
            Log.Write("install", ex);
            message = $"安装失败：{ex.Message}";
            return 1;
        }
    }

    /// <summary>Removes shortcuts, registry entries and finally the payload directory.</summary>
    public static int Uninstall(out string message)
    {
        try
        {
            RemoveShortcut(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs", $"{ProductName}.lnk"));
            RemoveShortcut(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), $"{ProductName}.lnk"));

            ShellIntegration.UnregisterContextMenu();
            ShellIntegration.UnregisterAssociations();

            using (var key = Registry.CurrentUser.OpenSubKey(UninstallKey, writable: true))
            {
                key?.DeleteValue("DisplayName", throwOnMissingValue: false);
            }

            Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false);
            Registry.CurrentUser.DeleteSubKeyTree(@"Software\Cascade", throwOnMissingSubKey: false);

            var target = InstallDirectory;

            if (IsRunningFromInstallDirectory())
            {
                message = "Cascade 正在运行，请先退出程序再卸载。";
                return 2;
            }

            ScheduleDirectoryRemoval(target);

            message = $"已从 {target} 卸载。";
            return 0;
        }
        catch (Exception ex)
        {
            Log.Write("uninstall", ex);
            message = $"卸载失败：{ex.Message}";
            return 1;
        }
    }

    /// <summary>
    /// A copy running from the install directory holds locks on its own DLLs, so copying over it
    /// fails halfway. The setup process itself runs from a temp folder and is ignored.
    /// </summary>
    private static bool IsRunningFromInstallDirectory()
    {
        foreach (var process in Process.GetProcessesByName(ProductName))
        {
            try
            {
                if (process.Id == Environment.ProcessId) continue;

                var path = process.MainModule?.FileName;
                if (path != null && path.StartsWith(InstallDirectory, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            catch
            {
                // Other sessions deny MainModule access; their files cannot be replaced anyway.
            }
            finally
            {
                process.Dispose();
            }
        }

        return false;
    }

    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);

        foreach (var directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(Path.Combine(target, Path.GetRelativePath(source, directory)));
        }

        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var destination = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination, overwrite: true);
        }
    }

    private static void WriteUninstallEntry()
    {
        using var key = Registry.CurrentUser.CreateSubKey(UninstallKey);
        var version = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0);

        key.SetValue("DisplayName", ProductName);
        key.SetValue("DisplayVersion", version.ToString(3));
        key.SetValue("Publisher", "Cascade Labs");
        key.SetValue("DisplayIcon", $"{InstalledExe},0");
        key.SetValue("InstallLocation", InstallDirectory);
        key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
        key.SetValue("UninstallString", $"\"{InstalledExe}\" --uninstall");
        key.SetValue("QuietUninstallString", $"\"{InstalledExe}\" --uninstall --quiet");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        key.SetValue("EstimatedSize", (int)Math.Max(1, DirectorySize(InstallDirectory) / 1024), RegistryValueKind.DWord);
    }

    private static long DirectorySize(string path)
    {
        try
        {
            return Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>
    /// Writes the .lnk through IShellLink. The dynamic WScript.Shell route needs reflection
    /// metadata that trimming removes, so the COM interfaces are declared explicitly.
    /// </summary>
    private static void CreateShortcut(string target, string shortcutPath)
    {
        var folder = Path.GetDirectoryName(shortcutPath);
        if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);

        var link = (IShellLinkW)new ShellLinkCoClass();
        try
        {
            link.SetPath(target);
            link.SetWorkingDirectory(Path.GetDirectoryName(target) ?? string.Empty);
            link.SetIconLocation(target, 0);
            link.SetDescription("现代化的压缩包管理器");
            ((IPersistFile)link).Save(shortcutPath, true);
        }
        finally
        {
            System.Runtime.InteropServices.Marshal.FinalReleaseComObject(link);
        }
    }

    [System.Runtime.InteropServices.ComImport, System.Runtime.InteropServices.Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLinkCoClass
    {
    }

    [System.Runtime.InteropServices.ComImport, System.Runtime.InteropServices.Guid("000214F9-0000-0000-C000-000000000046"),
     System.Runtime.InteropServices.InterfaceType(System.Runtime.InteropServices.ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] System.Text.StringBuilder pszFile, int cch, IntPtr pfd, uint fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] System.Text.StringBuilder pszName, int cch);
        void SetDescription([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] System.Text.StringBuilder pszDir, int cch);
        void SetWorkingDirectory([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] System.Text.StringBuilder pszArgs, int cch);
        void SetArguments([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] System.Text.StringBuilder pszIconPath, int cch, out int piIcon);
        void SetIconLocation([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
        void Resolve(IntPtr hwnd, uint fFlags);
        void SetPath([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] string pszFile);
    }

    [System.Runtime.InteropServices.ComImport, System.Runtime.InteropServices.Guid("0000010B-0000-0000-C000-000000000046"),
     System.Runtime.InteropServices.InterfaceType(System.Runtime.InteropServices.ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPersistFile
    {
        void GetClassID(out Guid pClassID);
        [System.Runtime.InteropServices.PreserveSig] int IsDirty();
        void Load([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
        void Save([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] string pszFileName, [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)] bool fRemember);
        void SaveCompleted([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] string pszFileName);
        void GetCurFile([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] out string ppszFileName);
    }

    private static void RemoveShortcut(string shortcutPath)
    {
        try
        {
            if (File.Exists(shortcutPath)) File.Delete(shortcutPath);
        }
        catch
        {
            // shortcut is recreated on the next install
        }
    }

    /// <summary>The running executable cannot delete itself, so a detached shell finishes the job.</summary>
    private static void ScheduleDirectoryRemoval(string directory)
    {
        if (!Directory.Exists(directory)) return;
        if (!directory.StartsWith(InstallDirectory, StringComparison.OrdinalIgnoreCase)) return;

        // The shell must not run with the install folder as its working directory,
        // otherwise Windows keeps that directory locked and the final rmdir fails.
        var script = $"cd /d \"{Path.GetTempPath().TrimEnd('\\')}\" & ping -n 3 127.0.0.1 >nul & " +
                     $"rmdir /s /q \"{directory}\" & ping -n 2 127.0.0.1 >nul & if exist \"{directory}\" rmdir /s /q \"{directory}\"";

        var info = new ProcessStartInfo("cmd.exe", "/c " + script)
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = Path.GetTempPath(),
        };

        Process.Start(info);
    }
}
