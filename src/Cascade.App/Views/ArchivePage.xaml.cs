using Cascade.App.Converters;
using Cascade.App.Services;
using Cascade.Core.Archives;
using Cascade.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;

namespace Cascade.App.Views;

/// <summary>Navigation parameter for the archive page.</summary>
public sealed record ArchiveRequest(string Path, bool ExtractAll = false);

public sealed partial class ArchivePage : Page
{
    private IArchiveReader? _reader;
    private ArchiveInfo? _info;
    private List<EntryVm> _all = new();
    private CancellationTokenSource? _cts;
    private bool _busy;
    private bool _previewOpen;
    private string? _pendingPath;

    public ArchivePage()
    {
        InitializeComponent();
    }

    protected override async void OnNavigatedTo(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        var path = e.Parameter as string;
        var extractAll = false;
        if (e.Parameter is ArchiveRequest request)
        {
            path = request.Path;
            extractAll = request.ExtractAll;
        }

        if (!string.IsNullOrEmpty(path))
        {
            await LoadArchiveAsync(path);
            if (extractAll) await ExtractWhenLoadedAsync();
        }
    }

    /// <summary>Content dialogs need a XamlRoot, which only exists once the page is in the tree.</summary>
    private async Task ExtractWhenLoadedAsync()
    {
        if (XamlRoot == null)
        {
            var ready = new TaskCompletionSource();
            void OnLoaded(object sender, RoutedEventArgs e)
            {
                Loaded -= OnLoaded;
                ready.TrySetResult();
            }

            Loaded += OnLoaded;
            await ready.Task;
        }

        await ExtractAllAsync();
    }

    private async Task LoadArchiveAsync(string path, string? password = null)
    {
        SetBusy(true, "正在读取压缩包…");
        try
        {
            var encoding = App.Settings.Encoding;
            var (reader, info) = await Task.Run(() =>
            {
                var r = ArchiveService.OpenReader(path, password, encoding);
                return (r, r.CreateInfo());
            });

            _reader?.Dispose();
            _reader = reader;
            _info = info;
            _pendingPath = path;

            ArchiveName.Text = Path.GetFileName(path);
            FormatText.Text = info.FormatDisplayName.ToUpperInvariant();
            FormatBadge.Visibility = Visibility.Visible;
            EncryptedBadge.Visibility = info.HasEncryptedEntries || info.IsEncryptedHeader ? Visibility.Visible : Visibility.Collapsed;

            var ratio = info.TotalSize > 0 ? (double)info.TotalSize / Math.Max(1, info.TotalPackedSize) : 1;
            ArchiveMeta.Text = $"{info.EntryCount} 个条目 · 原始 {BytesToTextConverter.FormatSize(info.TotalSize)} · " +
                               $"压缩后 {BytesToTextConverter.FormatSize(info.TotalPackedSize)} · {ratio:0.#}× · {info.EngineName}";

            BuildEntries();
            StatusText.Text = info.IsSolid ? "固实压缩包，部分解压需要完整读取数据块。" : "就绪";
        }
        catch (ArchiveException ex) when (password == null && ex.Message.Contains("密码"))
        {
            SetBusy(false);
            var pwd = await PromptPasswordAsync(Path.GetFileName(path));
            if (pwd == null) { StatusText.Text = "已取消打开。"; return; }
            await LoadArchiveAsync(path, pwd);
        }
        catch (Exception ex)
        {
            SetBusy(false);
            StatusText.Text = "打开失败。";
            await App.Window!.ShowMessageAsync("无法打开压缩包", ex.Message);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void BuildEntries()
    {
        if (_reader == null) return;

        _all = _reader.Entries.Select(entry => new EntryVm(entry)).ToList();
        EntryList.ItemsSource = _all;
        EmptyState.Visibility = _all.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        SelectionInfo.Text = $"{_all.Count} 个条目";
    }

    private async Task<string?> PromptPasswordAsync(string name)
    {
        var box = new PasswordBox { PlaceholderText = "密码", Width = 300 };
        var dialog = new ContentDialog
        {
            Title = "需要密码",
            Content = new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    new TextBlock { Text = $"“{name}”已加密，请输入密码。", TextWrapping = TextWrapping.Wrap },
                    box,
                },
            },
            PrimaryButtonText = "打开",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? box.Password : null;
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        var query = SearchBox.Text?.Trim() ?? string.Empty;
        if (query.Length == 0)
        {
            EntryList.ItemsSource = _all;
            EmptyState.Visibility = _all.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            return;
        }

        var filtered = _all.Where(v => v.Entry.Path.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
        EntryList.ItemsSource = filtered;
        EmptyState.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var count = EntryList.SelectedItems.Count;
        ExtractSelectedButton.Visibility = count > 0 && !_busy ? Visibility.Visible : Visibility.Collapsed;
        var bytes = EntryList.SelectedItems.OfType<EntryVm>().Where(v => !v.Entry.IsDirectory).Sum(v => v.Entry.Size);
        SelectionInfo.Text = count == 0 ? $"{_all.Count} 个条目" : $"已选 {count} 项 · {BytesToTextConverter.FormatSize(bytes)}";

        if (_previewOpen && count == 1 && EntryList.SelectedItems[0] is EntryVm vm)
        {
            _ = ShowPreviewAsync(vm);
        }
    }

    private void OnEntryClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not EntryVm vm) return;
        if (!_previewOpen) TogglePreview(true);
        _ = ShowPreviewAsync(vm);
    }

    private void OnTogglePreview(object sender, RoutedEventArgs e) => TogglePreview(!_previewOpen);

    private void TogglePreview(bool open)
    {
        _previewOpen = open;
        PreviewPane.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        PreviewPane.Width = open ? 300 : 0;

        if (open && EntryList.SelectedItems.Count == 1 && EntryList.SelectedItems[0] is EntryVm vm)
        {
            _ = ShowPreviewAsync(vm);
        }
    }

    private async Task ShowPreviewAsync(EntryVm vm)
    {
        PreviewTitle.Text = vm.Name;
        PreviewMeta.Text = $"{vm.SizeText} · {vm.Entry.Method ?? "—"}";
        PreviewImage.Visibility = Visibility.Collapsed;
        PreviewImage.Source = null;
        PreviewText.Text = string.Empty;
        PreviewHint.Visibility = Visibility.Collapsed;

        if (vm.Entry.IsDirectory)
        {
            PreviewHint.Text = "目录条目";
            PreviewHint.Visibility = Visibility.Visible;
            return;
        }

        if (_reader == null) return;
        if (vm.Entry.Size > 24 * 1024 * 1024)
        {
            PreviewHint.Text = "文件过大，不提供预览。";
            PreviewHint.Visibility = Visibility.Visible;
            return;
        }

        var ext = vm.Entry.Extension;
        var isImage = ext is ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp" or ".webp" or ".ico" or ".tif" or ".tiff";
        var maxBytes = isImage ? 24 * 1024 * 1024 : 96 * 1024;

        var data = await Task.Run(() => _reader.ReadEntry(vm.Entry.Index, maxBytes, null));
        if (data == null || data.Length == 0)
        {
            PreviewHint.Text = "无法读取该条目（可能已加密）。";
            PreviewHint.Visibility = Visibility.Visible;
            return;
        }

        if (isImage)
        {
            try
            {
                var bitmap = new BitmapImage();
                using var stream = new InMemoryRandomAccessStream();
                using (var writer = new DataWriter(stream))
                {
                    writer.WriteBytes(data);
                    await writer.StoreAsync();
                    await writer.FlushAsync();
                    writer.DetachStream();
                }
                stream.Seek(0);
                await bitmap.SetSourceAsync(stream);
                PreviewImage.Source = bitmap;
                PreviewImage.Visibility = Visibility.Visible;
                return;
            }
            catch
            {
                // fall through to hex view
            }
        }

        if (IsProbablyText(data))
        {
            var text = DecodeText(data);
            PreviewText.Text = text.Length > 20000 ? text[..20000] + "\n…" : text;
        }
        else
        {
            PreviewText.Text = HexDump(data, 2048);
        }
    }

    private static bool IsProbablyText(byte[] data)
    {
        int sample = Math.Min(data.Length, 4096);
        int printable = 0;
        for (int i = 0; i < sample; i++)
        {
            byte b = data[i];
            if (b == 0) return false;
            if (b is >= 0x20 and < 0x7F or 9 or 10 or 13) printable++;
            else if (b >= 0x80) printable++;
        }
        return printable >= sample * 0.9;
    }

    private static string DecodeText(byte[] data)
    {
        try
        {
            var utf8 = System.Text.Encoding.GetEncoding("utf-8", System.Text.EncoderFallback.ExceptionFallback,
                System.Text.DecoderFallback.ExceptionFallback);
            return utf8.GetString(data);
        }
        catch
        {
            System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
            return System.Text.Encoding.GetEncoding(936).GetString(data);
        }
    }

    private static string HexDump(byte[] data, int limit)
    {
        var sb = new System.Text.StringBuilder();
        int count = Math.Min(data.Length, limit);
        for (int i = 0; i < count; i += 16)
        {
            sb.Append(i.ToString("X6")).Append("  ");
            for (int j = 0; j < 16; j++)
            {
                sb.Append(i + j < count ? data[i + j].ToString("X2") : "  ").Append(' ');
            }
            sb.Append("  ");
            for (int j = 0; j < 16 && i + j < count; j++)
            {
                byte b = data[i + j];
                sb.Append(b is >= 0x20 and < 0x7F ? (char)b : '.');
            }
            sb.AppendLine();
        }
        if (data.Length > count) sb.AppendLine($"… 共 {data.Length:N0} 字节");
        return sb.ToString();
    }

    private async void OnExtractAll(object sender, RoutedEventArgs e) => await ExtractAllAsync();

    /// <summary>Runs the full-extract flow, used by the shell "解压到此处" verb.</summary>
    public async Task ExtractAllAsync()
    {
        if (_reader == null || _info == null || _busy) return;
        var indices = _reader.Entries.Where(entry => !entry.IsDirectory).Select(entry => entry.Index).ToList();
        await ExtractAsync(indices, extractAll: true);
    }

    private async void OnExtractSelected(object sender, RoutedEventArgs e)
    {
        if (_reader == null || _busy) return;
        var indices = EntryList.SelectedItems.OfType<EntryVm>().Select(v => v.Entry.Index).ToList();
        if (indices.Count == 0) return;
        await ExtractAsync(indices, extractAll: false);
    }

    private async Task ExtractAsync(List<uint> indices, bool extractAll)
    {
        if (_reader == null || _info == null || _pendingPath == null) return;

        var dialog = new ExtractDialog(_pendingPath, _info, indices.Count)
        {
            XamlRoot = XamlRoot,
        };
        var result = await dialog.ShowAsync();
        if (result != ContentDialogResult.Primary) return;

        var options = dialog.BuildOptions();
        _cts = new CancellationTokenSource();
        SetBusy(true, "正在解压…");
        CancelButton.Visibility = Visibility.Visible;

        var progress = new Progress<OperationProgress>(p =>
        {
            Progress.IsIndeterminate = p.TotalBytes <= 0;
            Progress.Value = p.Percent;
            StatusText.Text = string.IsNullOrEmpty(p.CurrentEntry)
                ? $"解压中 {p.Percent:0}%"
                : $"解压中 {p.Percent:0}% · {p.CurrentEntry}";
        });

        try
        {
            var extraction = await Task.Run(() => _reader.Extract(indices, options, progress, _cts.Token));
            var summary = $"完成：{extraction.Succeeded} 个文件，{BytesToTextConverter.FormatSize(extraction.BytesWritten)}，" +
                          $"用时 {extraction.Elapsed.TotalSeconds:0.0} 秒";
            if (extraction.Skipped > 0) summary += $" · 跳过 {extraction.Skipped}";
            if (extraction.Dangerous > 0) summary += $" · 拦截危险路径 {extraction.Dangerous}";

            if (extraction.PasswordRequired)
            {
                StatusText.Text = "密码错误。";
                await App.Window!.ShowMessageAsync("密码错误", "压缩包密码不正确，未解压任何内容。");
            }
            else if (extraction.Failed > 0)
            {
                StatusText.Text = $"完成，但有 {extraction.Failed} 个条目失败。";
                var details = string.Join(Environment.NewLine, extraction.Errors.Take(8));
                await App.Window!.ShowMessageAsync("部分条目解压失败", details);
            }
            else
            {
                StatusText.Text = summary;
            }

            NotificationService.Notify("解压完成", summary);

            if (options.OpenFolderWhenDone && Directory.Exists(options.Destination))
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = options.Destination,
                    UseShellExecute = true,
                });
            }
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "已取消。";
        }
        catch (Exception ex)
        {
            StatusText.Text = "解压失败。";
            await App.Window!.ShowMessageAsync("解压失败", ex.Message);
        }
        finally
        {
            CancelButton.Visibility = Visibility.Collapsed;
            SetBusy(false);
            _cts?.Dispose();
            _cts = null;
        }
    }

    private async void OnTest(object sender, RoutedEventArgs e)
    {
        if (_reader == null || _busy) return;
        _cts = new CancellationTokenSource();
        SetBusy(true, "正在校验…");
        CancelButton.Visibility = Visibility.Visible;
        try
        {
            var indices = _reader.Entries.Select(entry => entry.Index).ToList();
            var progress = new Progress<OperationProgress>(p =>
            {
                Progress.IsIndeterminate = p.TotalBytes <= 0;
                Progress.Value = p.Percent;
                StatusText.Text = $"校验中 {p.Percent:0}%";
            });
            var result = await Task.Run(() => _reader.Test(indices, progress, _cts.Token));
            StatusText.Text = result.Failed == 0
                ? $"校验通过：{result.Succeeded} 个条目，用时 {result.Elapsed.TotalSeconds:0.0} 秒"
                : $"校验发现 {result.Failed} 个问题。";
            if (result.Failed > 0)
            {
                await App.Window!.ShowMessageAsync("校验结果", string.Join(Environment.NewLine, result.Errors.Take(8)));
            }
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "已取消。";
        }
        catch (Exception ex)
        {
            StatusText.Text = "校验失败。";
            await App.Window!.ShowMessageAsync("校验失败", ex.Message);
        }
        finally
        {
            CancelButton.Visibility = Visibility.Collapsed;
            SetBusy(false);
            _cts?.Dispose();
            _cts = null;
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e) => _cts?.Cancel();

    private void SetBusy(bool busy, string? message = null)
    {
        _busy = busy;
        Progress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        if (!busy) Progress.IsIndeterminate = false;
        else Progress.IsIndeterminate = true;
        ExtractAllButton.IsEnabled = !busy;
        TestButton.IsEnabled = !busy;
        if (busy) ExtractSelectedButton.Visibility = Visibility.Collapsed;
        if (message != null) StatusText.Text = message;
    }

    /// <summary>Opens the preview pane for the first regular file (used by the diagnostics tour).</summary>
    public void OpenPreviewForFirstFile()
    {
        var first = _all.FirstOrDefault(v => !v.Entry.IsDirectory);
        if (first == null) return;
        TogglePreview(true);

        // Selecting the row raises SelectionChanged, which already starts the preview;
        // calling ShowPreviewAsync here as well would race two reads on the same handle.
        EntryList.SelectedItem = first;
    }
}

public sealed class EntryVm
{
    public EntryVm(ArchiveEntry entry)
    {
        Entry = entry;
        var normalized = entry.Path.Replace('\\', '/').TrimEnd('/');
        var slash = normalized.LastIndexOf('/');
        Name = slash >= 0 ? normalized[(slash + 1)..] : normalized;
        Folder = slash >= 0 ? normalized[..slash] : string.Empty;
        SizeText = entry.IsDirectory ? "—" : BytesToTextConverter.FormatSize(entry.Size);
        PackedText = entry.IsDirectory ? "—" : BytesToTextConverter.FormatSize(entry.PackedSize);
        TimeText = entry.Modified?.ToString("yyyy-MM-dd HH:mm") ?? "—";
        Glyph = entry.IsDirectory ? "\uE8B7" : IconFor(entry.Extension);
        FolderVisible = string.IsNullOrEmpty(Folder) ? Visibility.Collapsed : Visibility.Visible;
    }

    public ArchiveEntry Entry { get; }
    public string Name { get; }
    public string Folder { get; }
    public string SizeText { get; }
    public string PackedText { get; }
    public string TimeText { get; }
    public string Glyph { get; }
    public Visibility FolderVisible { get; }

    private static string IconFor(string? ext) => ext switch
    {
        ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp" or ".webp" or ".ico" or ".tif" or ".tiff" => "\uE91B",
        ".mp3" or ".wav" or ".flac" or ".aac" or ".m4a" or ".ogg" => "\uE8D6",
        ".mp4" or ".mkv" or ".avi" or ".mov" or ".webm" or ".wmv" => "\uE714",
        ".txt" or ".md" or ".log" or ".json" or ".xml" or ".yml" or ".yaml" or ".ini" or ".csv" => "\uE8A5",
        ".cs" or ".js" or ".ts" or ".py" or ".java" or ".go" or ".rs" or ".cpp" or ".h" or ".html" or ".css" or ".sh" or ".ps1" => "\uE943",
        ".exe" or ".dll" or ".msi" => "\uE7B8",
        ".zip" or ".7z" or ".rar" or ".gz" or ".xz" or ".tar" => "\uE7B8",
        _ => "\uE7C3",
    };
}
