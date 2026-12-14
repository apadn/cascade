using Cascade.App.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Cascade.App.Views;

public sealed partial class AboutPage : Page
{
    public AboutPage()
    {
        InitializeComponent();
        PageLayout.Constrain(Scroller, Root, 740);
        var version = UpdateService.CurrentVersion;
        VersionText.Text = $"版本 {version.ToString(3)} · x64 · 自包含发布";
        LicenseText.Text =
            "7-Zip — GNU LGPL + unRAR 限制条款\n" +
            "libarchive — BSD 2-Clause\n" +
            "Windows App SDK / WinUI 3 — MIT\n" +
            "本产品包含由 Igor Pavlov 开发的 7-Zip 代码。\n" +
            "完整许可见安装目录 THIRD-PARTY-NOTICES.md。";
    }

    private async void OnCheckUpdate(object sender, RoutedEventArgs e)
    {
        CheckUpdateButton.IsEnabled = false;
        UpdateProgress.Visibility = Visibility.Visible;
        UpdateProgress.IsIndeterminate = true;
        UpdateStatus.Text = "正在检查…";

        try
        {
            var feed = string.IsNullOrWhiteSpace(App.Settings.UpdateFeedUrl) ? null : App.Settings.UpdateFeedUrl;
            if (feed == null)
            {
                UpdateStatus.Text = "尚未配置更新源。可在“设置 → 通知与更新”中填写 JSON 清单地址。";
                return;
            }

            var info = await UpdateService.CheckAsync(feed);
            if (info == null)
            {
                UpdateStatus.Text = "无法读取更新信息，请检查地址或网络。";
                return;
            }

            if (!UpdateService.IsNewer(info.Version))
            {
                UpdateStatus.Text = $"已是最新版本（{UpdateService.CurrentVersion.ToString(3)}）。";
                return;
            }

            UpdateStatus.Text = $"发现新版本 {info.Version}。";
            if (!await App.Window!.ConfirmAsync("发现更新", $"版本 {info.Version} 可用：\n{info.Notes}", "下载并安装"))
            {
                return;
            }

            UpdateProgress.IsIndeterminate = false;
            var progress = new Progress<double>(p =>
            {
                UpdateProgress.Value = p * 100;
                UpdateStatus.Text = $"下载中 {p * 100:0}%";
            });
            var file = await UpdateService.DownloadAsync(info, progress);
            if (file == null)
            {
                UpdateStatus.Text = "下载失败。";
                return;
            }

            UpdateStatus.Text = "下载完成，正在启动安装程序…";
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = file,
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            UpdateStatus.Text = "检查更新失败。";
            Log.Write("update", ex);
        }
        finally
        {
            CheckUpdateButton.IsEnabled = true;
            UpdateProgress.Visibility = Visibility.Collapsed;
        }
    }

    private void OnOpenData(object sender, RoutedEventArgs e)
    {
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = SettingsService.DataFolder,
            UseShellExecute = true,
        });
    }

    private void OnOpenNotices(object sender, RoutedEventArgs e)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "THIRD-PARTY-NOTICES.md");
        if (!File.Exists(path))
        {
            _ = App.Window!.ShowMessageAsync("未找到", "未在安装目录找到 THIRD-PARTY-NOTICES.md。");
            return;
        }
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = path,
            UseShellExecute = true,
        });
    }
}
