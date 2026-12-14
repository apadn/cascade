using Cascade.App.Converters;
using Cascade.App.Services;
using Cascade.Core.Archives;
using Cascade.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Cascade.App.Views;

public sealed partial class ExtractDialog : UserControl
{
    private readonly ContentDialog _dialog;
    private readonly string _archivePath;
    private readonly int _entryCount;

    public ExtractDialog(string archivePath, ArchiveInfo info, int entryCount)
    {
        InitializeComponent();
        _archivePath = archivePath;
        _entryCount = entryCount;

        DestBox.Text = ArchiveService.SuggestExtractPath(archivePath);
        OverwriteBox.SelectedIndex = (int)App.Settings.Overwrite;
        EncodingBox.SelectedIndex = (int)App.Settings.Encoding;
        SubfolderCheck.IsChecked = App.Settings.ExtractToSubfolder;
        TimestampsCheck.IsChecked = App.Settings.RestoreTimestamps;
        OpenFolderCheck.IsChecked = App.Settings.OpenFolderWhenDone;

        if (!string.IsNullOrEmpty(App.Settings.LastFolder)) DestBox.Text = App.Settings.LastFolder;

        SafetyHint.Text = entryCount > 0
            ? $"将解压 {entryCount} 个文件，共 {BytesToTextConverter.FormatSize(info.TotalSize)}。路径穿越与越权写入会被自动拦截。"
            : "路径穿越与越权写入会被自动拦截。";

        _dialog = new ContentDialog
        {
            Title = "解压",
            Content = this,
            PrimaryButtonText = "开始解压",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = this.XamlRoot,
        };
    }

    public async Task<ContentDialogResult> ShowAsync()
    {
        _dialog.XamlRoot = XamlRoot;
        return await _dialog.ShowAsync();
    }

    private async void OnBrowse(object sender, RoutedEventArgs e)
    {
        var folder = await MainWindow.PickFolderAsync(DestBox.Text);
        if (!string.IsNullOrEmpty(folder)) DestBox.Text = folder;
    }

    private void OnOverwriteChanged(object sender, SelectionChangedEventArgs e)
    {
        // Selection changes simply feed BuildOptions; nothing to re-render.
    }

    public ExtractOptions BuildOptions()
    {
        var options = new ExtractOptions
        {
            Destination = string.IsNullOrWhiteSpace(DestBox.Text) ? ArchiveService.SuggestExtractPath(_archivePath) : DestBox.Text!,
            Overwrite = (OverwriteMode)Math.Max(0, OverwriteBox.SelectedIndex),
            Encoding = (NameEncodingMode)Math.Max(0, EncodingBox.SelectedIndex),
            Password = string.IsNullOrEmpty(PasswordBox.Password) ? null : PasswordBox.Password,
            ExtractToSubfolder = SubfolderCheck.IsChecked == true,
            RestoreTimestamps = TimestampsCheck.IsChecked == true,
            OpenFolderWhenDone = OpenFolderCheck.IsChecked == true,
            PathPolicy = App.Settings.PathPolicy,
            SkipExistingNewer = App.Settings.SkipExistingNewer,
        };

        App.Settings.Overwrite = options.Overwrite;
        App.Settings.Encoding = options.Encoding;
        App.Settings.ExtractToSubfolder = options.ExtractToSubfolder;
        App.Settings.LastFolder = options.Destination;
        SettingsService.Save(App.Settings);
        return options;
    }
}
