using Cascade.App.Converters;
using Cascade.App.Services;
using Cascade.Core.Archives;
using Cascade.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Cascade.App.Views;

public sealed partial class CreatePage : Page
{
    private readonly List<SourceItem> _sources = new();
    private CancellationTokenSource? _cts;

    private static readonly (string Label, ArchiveFormat Format, string Extension)[] Formats =
    {
        ("7z · 高压缩率", ArchiveFormat.SevenZip, ".7z"),
        ("ZIP · 通用兼容", ArchiveFormat.Zip, ".zip"),
        ("TAR · 仅打包", ArchiveFormat.Tar, ".tar"),
        ("TAR.GZ", ArchiveFormat.GZip, ".tar.gz"),
        ("TAR.BZ2", ArchiveFormat.BZip2, ".tar.bz2"),
        ("TAR.XZ", ArchiveFormat.Xz, ".tar.xz"),
        ("TAR.ZST", ArchiveFormat.Zstd, ".tar.zst"),
    };

    public CreatePage()
    {
        InitializeComponent();
        PageLayout.Constrain(Scroller, Root, 820);
        FormatBox.SelectedIndex = Math.Clamp(App.Settings.LastFormatIndex, 0, Formats.Length - 1);
        LevelSlider.Value = App.Settings.DefaultLevel;
        RefreshSources();
        UpdateLevelText();
        UpdateOutputExtension();
    }

    private void RefreshSources()
    {
        SourceList.ItemsSource = null;
        SourceList.ItemsSource = _sources;
        SourceEmpty.Visibility = _sources.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void OnAddFiles(object sender, RoutedEventArgs e)
    {
        var picker = new Windows.Storage.Pickers.FileOpenPicker
        {
            SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.Downloads,
        };
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.Window!));
        var files = await picker.PickMultipleFilesAsync();
        foreach (var file in files)
        {
            if (_sources.Any(s => string.Equals(s.Path, file.Path, StringComparison.OrdinalIgnoreCase))) continue;
            _sources.Add(new SourceItem(file.Path, Path.GetFileName(file.Path), "\uE7C3"));
        }
        RefreshSources();
        if (string.IsNullOrWhiteSpace(OutputBox.Text) && _sources.Count > 0) SuggestOutput();
    }

    private async void OnAddFolder(object sender, RoutedEventArgs e)
    {
        var folder = await MainWindow.PickFolderAsync();
        if (string.IsNullOrEmpty(folder)) return;
        if (_sources.Any(s => string.Equals(s.Path, folder, StringComparison.OrdinalIgnoreCase))) return;
        _sources.Add(new SourceItem(folder, new DirectoryInfo(folder).Name + "\\", "\uE8B7"));
        RefreshSources();
        if (string.IsNullOrWhiteSpace(OutputBox.Text)) SuggestOutput();
    }

    private void OnClear(object sender, RoutedEventArgs e)
    {
        _sources.Clear();
        RefreshSources();
    }

    /// <summary>Adds a file or folder chosen from the Explorer context menu.</summary>
    public void AddSource(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;

        if (Directory.Exists(path))
        {
            if (_sources.Any(s => string.Equals(s.Path, path, StringComparison.OrdinalIgnoreCase))) return;
            var label = new DirectoryInfo(path).Name;
            _sources.Add(new SourceItem(path, (string.IsNullOrEmpty(label) ? path : label) + "\\", "\uE8B7"));
        }
        else if (File.Exists(path))
        {
            if (_sources.Any(s => string.Equals(s.Path, path, StringComparison.OrdinalIgnoreCase))) return;
            _sources.Add(new SourceItem(path, Path.GetFileName(path), "\uE7C3"));
        }
        else
        {
            return;
        }

        RefreshSources();
        if (string.IsNullOrWhiteSpace(OutputBox.Text)) SuggestOutput();
    }

    private void OnRemoveSource(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string path })
        {
            _sources.RemoveAll(s => s.Path == path);
            RefreshSources();
        }
    }

    private void SuggestOutput()
    {
        var first = _sources[0];
        var dir = Directory.Exists(first.Path)
            ? Directory.GetParent(first.Path)?.FullName ?? first.Path
            : Path.GetDirectoryName(first.Path) ?? Environment.CurrentDirectory;
        var name = Directory.Exists(first.Path)
            ? new DirectoryInfo(first.Path).Name
            : Path.GetFileNameWithoutExtension(first.Path);
        OutputBox.Text = Path.Combine(dir, name + Formats[Math.Max(0, FormatBox.SelectedIndex)].Extension);
    }

    private void UpdateOutputExtension()
    {
        if (string.IsNullOrWhiteSpace(OutputBox.Text)) return;
        var current = OutputBox.Text!;
        foreach (var (_, _, ext) in Formats)
        {
            if (current.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
            {
                current = current[..^ext.Length];
                break;
            }
        }
        OutputBox.Text = current + Formats[Math.Max(0, FormatBox.SelectedIndex)].Extension;
    }

    private void OnFormatChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        UpdateOutputExtension();
        EncryptNamesCheck.IsEnabled = FormatBox.SelectedIndex == 0;
        if (!EncryptNamesCheck.IsEnabled) EncryptNamesCheck.IsChecked = false;
        else EncryptNamesCheck.IsChecked = true;
    }

    private void OnLevelChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e) => UpdateLevelText();

    private void UpdateLevelText()
    {
        if (LevelText == null) return;
        var level = (int)Math.Round(LevelSlider.Value);
        LevelText.Text = level switch
        {
            0 => $"{level} · 仅存储",
            <= 3 => $"{level} · 快速",
            <= 6 => $"{level} · 均衡",
            <= 8 => $"{level} · 高压缩",
            _ => $"{level} · 极限",
        };
    }

    private async void OnBrowseOutput(object sender, RoutedEventArgs e)
    {
        var format = Formats[Math.Max(0, FormatBox.SelectedIndex)];
        var suggested = string.IsNullOrWhiteSpace(OutputBox.Text) ? "archive" : Path.GetFileNameWithoutExtension(OutputBox.Text);
        var path = await MainWindow.PickSaveFileAsync(suggested, format.Extension, $"{format.Label} 压缩包");
        if (!string.IsNullOrEmpty(path)) OutputBox.Text = path;
    }

    private async void OnCreate(object sender, RoutedEventArgs e)
    {
        if (_sources.Count == 0)
        {
            await App.Window!.ShowMessageAsync("没有内容", "请先添加要压缩的文件或文件夹。");
            return;
        }
        if (string.IsNullOrWhiteSpace(OutputBox.Text))
        {
            SuggestOutput();
            if (string.IsNullOrWhiteSpace(OutputBox.Text))
            {
                await App.Window!.ShowMessageAsync("缺少输出路径", "请指定压缩包的保存位置。");
                return;
            }
        }

        var format = Formats[Math.Max(0, FormatBox.SelectedIndex)];
        var output = OutputBox.Text!;
        if (!output.EndsWith(format.Extension, StringComparison.OrdinalIgnoreCase)) output += format.Extension;

        if (File.Exists(output) &&
            !await App.Window!.ConfirmAsync("文件已存在", $"“{Path.GetFileName(output)}”已存在，要覆盖吗？", "覆盖"))
        {
            return;
        }

        var options = new CreateOptions
        {
            Format = format.Format,
            Level = (int)Math.Round(LevelSlider.Value),
            Password = string.IsNullOrEmpty(PasswordBox.Password) ? null : PasswordBox.Password,
            EncryptFileNames = EncryptNamesCheck.IsChecked == true,
        };

        App.Settings.LastFormatIndex = FormatBox.SelectedIndex;
        App.Settings.DefaultLevel = options.Level;
        SettingsService.Save(App.Settings);

        _cts = new CancellationTokenSource();
        SetBusy(true);
        var progress = new Progress<OperationProgress>(p =>
        {
            Progress.IsIndeterminate = p.TotalBytes <= 0;
            Progress.Value = p.Percent;
            StatusText.Text = string.IsNullOrEmpty(p.CurrentEntry)
                ? $"压缩中 {p.Percent:0}%"
                : $"压缩中 {p.Percent:0}% · {p.CurrentEntry}";
        });

        try
        {
            var sources = _sources.Select(s => s.Path).ToList();
            await Task.Run(() => ArchiveService.CreateArchive(output, sources, options, progress, _cts.Token));
            var size = BytesToTextConverter.FormatSize(new FileInfo(output).Length);
            StatusText.Text = $"已创建 {Path.GetFileName(output)}（{size}）";
            NotificationService.Notify("压缩完成", $"{Path.GetFileName(output)} · {size}");
            App.Window?.OpenArchive(output);
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "已取消。";
        }
        catch (Exception ex)
        {
            StatusText.Text = "创建失败。";
            await App.Window!.ShowMessageAsync("创建失败", ex.Message);
        }
        finally
        {
            SetBusy(false);
            _cts?.Dispose();
            _cts = null;
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e) => _cts?.Cancel();

    private void SetBusy(bool busy)
    {
        CreateButton.IsEnabled = !busy;
        CancelButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        Progress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        if (busy) Progress.IsIndeterminate = true;
    }
}

public sealed record SourceItem(string Path, string Display, string Glyph);
