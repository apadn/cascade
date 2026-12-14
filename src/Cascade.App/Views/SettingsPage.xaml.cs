using Cascade.App.Services;
using Cascade.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Cascade.App.Views;

public sealed partial class SettingsPage : Page
{
    private bool _loading;

    public SettingsPage()
    {
        InitializeComponent();
        PageLayout.Constrain(Scroller, Root, 780);
        LoadSettings();
    }

    private void LoadSettings()
    {
        _loading = true;
        var s = App.Settings;
        ThemeBox.SelectedIndex = (int)s.Theme;
        OverwriteBox.SelectedIndex = (int)s.Overwrite;
        EncodingBox.SelectedIndex = (int)s.Encoding;
        PolicyBox.SelectedIndex = (int)s.PathPolicy;
        SubfolderCheck.IsChecked = s.ExtractToSubfolder;
        TimestampsCheck.IsChecked = s.RestoreTimestamps;
        SkipNewerCheck.IsChecked = s.SkipExistingNewer;
        SymlinkCheck.IsChecked = s.AllowSymbolicLinks;
        RatioBox.Value = s.MaxCompressionRatio;
        NotifyCheck.IsChecked = s.NotifyOnCompletion;
        CheckUpdatesCheck.IsChecked = s.CheckUpdatesOnStartup;
        FeedBox.Text = s.UpdateFeedUrl;
        DataPathText.Text = SettingsService.DataFolder;
        ContextStatus.Text = ShellIntegration.IsContextMenuRegistered() ? "已注册" : "未注册";
        _loading = false;
    }

    private void OnSettingChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        Save();
    }

    private void OnSettingChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        Save();
    }

    private void OnNumberChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_loading) return;
        Save();
    }

    private void OnFeedChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        Save();
    }

    private void Save()
    {
        var s = App.Settings;
        s.Theme = (AppTheme)Math.Max(0, ThemeBox.SelectedIndex);
        s.Overwrite = (OverwriteMode)Math.Max(0, OverwriteBox.SelectedIndex);
        s.Encoding = (NameEncodingMode)Math.Max(0, EncodingBox.SelectedIndex);
        s.PathPolicy = (PathTraversalPolicy)Math.Max(0, PolicyBox.SelectedIndex);
        s.ExtractToSubfolder = SubfolderCheck.IsChecked == true;
        s.RestoreTimestamps = TimestampsCheck.IsChecked == true;
        s.SkipExistingNewer = SkipNewerCheck.IsChecked == true;
        s.AllowSymbolicLinks = SymlinkCheck.IsChecked == true;
        s.MaxCompressionRatio = double.IsNaN(RatioBox.Value) ? 400 : (int)RatioBox.Value;
        s.NotifyOnCompletion = NotifyCheck.IsChecked == true;
        s.CheckUpdatesOnStartup = CheckUpdatesCheck.IsChecked == true;
        s.UpdateFeedUrl = FeedBox.Text?.Trim() ?? string.Empty;
        SettingsService.Save(s);
        App.Window?.ApplyTheme();
    }

    private async void OnApplyContextMenu(object sender, RoutedEventArgs e)
    {
        try
        {
            ShellIntegration.RegisterContextMenu();
            ShellIntegration.RegisterApplicationEntry();
            ContextStatus.Text = "已注册";
            await App.Window!.ShowMessageAsync("已完成", "右键菜单已注册。在 Windows 11 上它位于“显示更多选项”中。");
        }
        catch (Exception ex)
        {
            await App.Window!.ShowMessageAsync("注册失败", ex.Message);
        }
    }

    private async void OnRemoveContextMenu(object sender, RoutedEventArgs e)
    {
        try
        {
            ShellIntegration.UnregisterContextMenu();
            ContextStatus.Text = "未注册";
            await App.Window!.ShowMessageAsync("已完成", "右键菜单已移除。");
        }
        catch (Exception ex)
        {
            await App.Window!.ShowMessageAsync("移除失败", ex.Message);
        }
    }

    private async void OnRegisterAssoc(object sender, RoutedEventArgs e)
    {
        try
        {
            ShellIntegration.RegisterAssociations();
            await App.Window!.ShowMessageAsync("已注册", "Cascade 已加入相关格式的“打开方式”列表。\n可在系统设置中将其设为默认应用。");
        }
        catch (Exception ex)
        {
            await App.Window!.ShowMessageAsync("注册失败", ex.Message);
        }
    }

    private async void OnUnregisterAssoc(object sender, RoutedEventArgs e)
    {
        ShellIntegration.UnregisterAssociations();
        await App.Window!.ShowMessageAsync("已取消注册", "文件关联候选已移除。");
    }

    private void OnOpenDataFolder(object sender, RoutedEventArgs e)
    {
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = SettingsService.DataFolder,
            UseShellExecute = true,
        });
    }

    private void OnOpenLog(object sender, RoutedEventArgs e)
    {
        var log = Path.Combine(SettingsService.DataFolder, "cascade.log");
        if (!File.Exists(log))
        {
            _ = App.Window!.ShowMessageAsync("暂无日志", "还没有产生任何日志记录。");
            return;
        }
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = log,
            UseShellExecute = true,
        });
    }

    private async void OnReset(object sender, RoutedEventArgs e)
    {
        if (!await App.Window!.ConfirmAsync("恢复默认设置", "所有偏好设置将回到出厂状态，已注册的菜单项不会自动移除。", "恢复"))
            return;
        var fresh = new AppSettings();
        fresh.RecentFiles = App.Settings.RecentFiles;
        App.Settings = fresh;
        SettingsService.Save(fresh);
        LoadSettings();
        App.Window?.ApplyTheme();
    }
}
