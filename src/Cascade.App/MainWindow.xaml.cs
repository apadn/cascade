using Cascade.App.Services;
using Cascade.App.Views;
using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace Cascade.App;

public sealed partial class MainWindow : Window
{
    private bool _suppressNav;

    public MainWindow()
    {
        InitializeComponent();
        Title = "Cascade";

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBarGrid);

        ConfigureWindow();
        ApplyTheme();
        InitializeNavigation();
        RefreshRecent();

        RootGrid.AllowDrop = true;
        RootGrid.DragOver += OnDragOver;
        RootGrid.DragLeave += (_, _) => DropOverlay.Visibility = Visibility.Collapsed;
        RootGrid.Drop += OnDrop;

        ContentFrame.Navigate(typeof(HomePage));
        NavList.SelectedIndex = 0;

        Activated += OnFirstActivated;
        Closed += OnClosed;
    }

    private void ConfigureWindow()
    {
        try
        {
            AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Cascade.ico"));

            if (AppWindowTitleBar.IsCustomizationSupported())
            {
                var bar = AppWindow.TitleBar;
                bar.ButtonBackgroundColor = Colors.Transparent;
                bar.ButtonInactiveBackgroundColor = Colors.Transparent;
                bar.PreferredHeightOption = TitleBarHeightOption.Standard;
            }

            RootGrid.Loaded += (_, _) => FitWindowToScreen();
        }
        catch (Exception ex)
        {
            Log.Write("window-setup", ex);
        }

        TryEnableMica();
    }

    /// <summary>Sizes the window in device independent pixels so layout keeps its proportions at any DPI.</summary>
    private void FitWindowToScreen()
    {
        try
        {
            var scale = RootGrid.XamlRoot?.RasterizationScale ?? 1.0;
            var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
            double availableWidth = area.Width / scale;
            double availableHeight = area.Height / scale;

            double width = Math.Min(1180, availableWidth * 0.96);
            double height = Math.Min(820, availableHeight * 0.94);

            int pixelWidth = (int)(width * scale);
            int pixelHeight = (int)(height * scale);

            AppWindow.Resize(new SizeInt32(pixelWidth, pixelHeight));
            AppWindow.Move(new PointInt32(
                area.X + (area.Width - pixelWidth) / 2,
                area.Y + (area.Height - pixelHeight) / 2));
        }
        catch (Exception ex)
        {
            Log.Write("window-fit", ex);
        }
    }

    private void TryEnableMica()
    {
        try
        {
            if (MicaController.IsSupported())
            {
                SystemBackdrop = new MicaBackdrop { Kind = MicaKind.Base };
            }
        }
        catch (Exception ex)
        {
            Log.Write("mica", ex);
        }
    }

    public void ApplyTheme()
    {
        var theme = App.Settings.Theme switch
        {
            AppTheme.Light => ElementTheme.Light,
            AppTheme.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };
        RootGrid.RequestedTheme = theme;
        UpdateTitleBarColors();
    }

    private void UpdateTitleBarColors()
    {
        try
        {
            var dark = RootGrid.ActualTheme == ElementTheme.Dark;
            var bar = AppWindow.TitleBar;
            var foreground = dark ? Colors.White : Windows.UI.Color.FromArgb(255, 0x1D, 0x1D, 0x1F);
            bar.ButtonForegroundColor = foreground;
            bar.ButtonHoverBackgroundColor = dark
                ? Windows.UI.Color.FromArgb(40, 255, 255, 255)
                : Windows.UI.Color.FromArgb(20, 0, 0, 0);
        }
        catch
        {
            // title bar customization is optional
        }
    }

    private void InitializeNavigation()
    {
        NavList.ItemsSource = new[]
        {
            new NavItem("\uE8E5", "打开压缩包", typeof(HomePage)),
            new NavItem("\uE710", "创建压缩包", typeof(CreatePage)),
            new NavItem("\uE713", "设置", typeof(SettingsPage)),
            new NavItem("\uE946", "关于 Cascade", typeof(AboutPage)),
        };

        VersionLine.Text = $"版本 {UpdateService.CurrentVersion.ToString(3)}";
        EngineLine.Text = "7-Zip SDK · libarchive";
    }

    private void OnNavSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressNav) return;
        if (NavList.SelectedItem is not NavItem item) return;

        var current = ContentFrame.CurrentSourcePageType;
        if (current != item.Page)
        {
            ContentFrame.Navigate(item.Page);
        }
        SubtitleText.Text = item.Title;
    }

    public void NavigateTo(Type page, object? parameter = null)
    {
        ContentFrame.Navigate(page, parameter);
        _suppressNav = true;
        NavList.SelectedIndex = page == typeof(HomePage) ? 0 : page == typeof(CreatePage) ? 1 : page == typeof(SettingsPage) ? 2 : page == typeof(AboutPage) ? 3 : -1;
        _suppressNav = false;
        SubtitleText.Text = page == typeof(ArchivePage) ? "归档视图" : string.Empty;
    }

    public async void OpenArchive(string path)
    {
        if (!File.Exists(path))
        {
            await ShowMessageAsync("无法打开", $"文件不存在：{path}");
            return;
        }

        AddRecentFile(path);
        NavigateTo(typeof(ArchivePage), path);
        SubtitleText.Text = Path.GetFileName(path);
    }

    /// <summary>Explorer “解压到此处”: open the archive and start extracting right away.</summary>
    public void ExtractArchiveFromShell(string path)
    {
        if (!File.Exists(path))
        {
            _ = ShowMessageAsync("无法打开", $"文件不存在：{path}");
            return;
        }

        AddRecentFile(path);
        NavigateTo(typeof(ArchivePage), new ArchiveRequest(path, ExtractAll: true));
        SubtitleText.Text = Path.GetFileName(path);
        Log.Info($"shell extract: {path}");
    }

    /// <summary>Explorer “创建压缩包”: open the create page with the target preselected.</summary>
    public void CompressFromShell(string path)
    {
        var target = Directory.Exists(path) || File.Exists(path)
            ? path
            : Environment.CurrentDirectory;

        NavigateTo(typeof(CreatePage));
        if (ContentFrame.Content is CreatePage page)
        {
            page.AddSource(target);
            Log.Info($"shell compress: {target}");
        }
    }

    public void AddRecentFile(string path)
    {
        try
        {
            path = Path.GetFullPath(path);
        }
        catch
        {
            return;
        }

        var list = App.Settings.RecentFiles;
        list.RemoveAll(p => string.Equals(NormalizePath(p), path, StringComparison.OrdinalIgnoreCase));
        list.Insert(0, path);
        while (list.Count > 8) list.RemoveAt(list.Count - 1);
        SettingsService.Save(App.Settings);
        RefreshRecent();
    }

    private static string NormalizePath(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch
        {
            return path;
        }
    }

    private void RefreshRecent()
    {
        var alive = App.Settings.RecentFiles.Where(File.Exists).ToList();
        if (alive.Count != App.Settings.RecentFiles.Count)
        {
            App.Settings.RecentFiles = alive;
            SettingsService.Save(App.Settings);
        }

        var items = alive
            .Select(p => new RecentItem(Path.GetFileName(p), p))
            .ToList();
        RecentList.ItemsSource = items;
        RecentEmpty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnRecentClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is RecentItem item) OpenArchive(item.FullPath);
    }

    /// <summary>Dialogs need a XamlRoot, which does not exist until the tree is loaded.</summary>
    private async Task<bool> EnsureRootAsync()
    {
        if (RootGrid.XamlRoot != null) return true;

        var ready = new TaskCompletionSource();
        void OnLoaded(object sender, RoutedEventArgs e)
        {
            RootGrid.Loaded -= OnLoaded;
            ready.TrySetResult();
        }

        RootGrid.Loaded += OnLoaded;
        await ready.Task;
        return RootGrid.XamlRoot != null;
    }

    /// <summary>Handles "Cascade.exe --install" from the setup package.</summary>
    public async Task RunInstallAsync(bool desktopShortcut, bool quiet)
    {
        var code = Installer.Install(desktopShortcut, out var message);

        if (!quiet)
        {
            await EnsureRootAsync();
            var title = code switch { 0 => "安装完成", 2 => "请先退出 Cascade", _ => "安装失败" };
            await ShowMessageAsync(title,
                code == 0 ? message + "\n\n可以从开始菜单或桌面启动 Cascade。" : message);
        }

        Close();
    }

    /// <summary>Handles "Cascade.exe --uninstall" from 应用和功能.</summary>
    public async Task RunUninstallAsync(bool quiet)
    {
        await EnsureRootAsync();

        if (!quiet)
        {
            var confirmed = await ConfirmAsync("卸载 Cascade",
                "将删除程序文件、开始菜单与桌面快捷方式，以及右键菜单集成。你的压缩包和解压出的文件不会被删除。",
                "卸载");
            if (!confirmed)
            {
                Close();
                return;
            }
        }

        var code = Installer.Uninstall(out var message);
        if (!quiet)
        {
            var title = code switch { 0 => "卸载完成", 2 => "请先退出 Cascade", _ => "卸载失败" };
            await ShowMessageAsync(title, message);
        }

        Close();
    }

    public async Task ShowMessageAsync(string title, string message)
    {
        await EnsureRootAsync();
        var dialog = new ContentDialog
        {
            Title = title,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
            CloseButtonText = "好",
            XamlRoot = RootGrid.XamlRoot,
            DefaultButton = ContentDialogButton.Close,
        };
        await dialog.ShowAsync();
    }

    public async Task<bool> ConfirmAsync(string title, string message, string primary, string secondary = "取消")
    {
        await EnsureRootAsync();
        var dialog = new ContentDialog
        {
            Title = title,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = primary,
            CloseButtonText = secondary,
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = RootGrid.XamlRoot,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    private void OnFirstActivated(object sender, WindowActivatedEventArgs args)
    {
        Activated -= OnFirstActivated;
        var argsList = Environment.GetCommandLineArgs();
        for (int i = 1; i < argsList.Length; i++)
        {
            var candidate = argsList[i].Trim('"');
            if (File.Exists(candidate))
            {
                OpenArchive(candidate);
                break;
            }
        }
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        SettingsService.Save(App.Settings);
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.DragUIOverride.Caption = "在 Cascade 中打开";
            e.DragUIOverride.IsCaptionVisible = true;
            DropOverlay.Visibility = Visibility.Visible;
        }
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        DropOverlay.Visibility = Visibility.Collapsed;
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;

        try
        {
            var items = await e.DataView.GetStorageItemsAsync();
            var file = items.OfType<StorageFile>().FirstOrDefault();
            if (file != null) OpenArchive(file.Path);
        }
        catch (Exception ex)
        {
            Log.Write("drop", ex);
        }
    }

    public static async Task<string?> PickOpenFileAsync()
    {
        var picker = new FileOpenPicker();
        picker.SuggestedStartLocation = PickerLocationId.Downloads;
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.Window!));
        var file = await picker.PickSingleFileAsync();
        return file?.Path;
    }

    public static async Task<string?> PickFolderAsync(string? startAt = null)
    {
        var picker = new FolderPicker();
        picker.SuggestedStartLocation = PickerLocationId.Downloads;
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.Window!));
        var folder = await picker.PickSingleFolderAsync();
        return folder?.Path;
    }

    public static async Task<string?> PickSaveFileAsync(string suggestedName, string extension, string typeLabel)
    {
        var picker = new FileSavePicker();
        picker.SuggestedFileName = suggestedName;
        picker.FileTypeChoices.Add(typeLabel, new List<string> { extension });
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.Window!));
        var file = await picker.PickSaveFileAsync();
        return file?.Path;
    }

    /// <summary>Renders the current window surface to a PNG (used by the self-diagnostics screenshot tour).</summary>
    public async Task<bool> CaptureAsync(string filePath)
    {
        try
        {
            var bitmap = new Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap();
            await bitmap.RenderAsync(RootGrid);
            var pixels = await bitmap.GetPixelsAsync();
            var pixelBytes = new byte[pixels.Length];
            using (var pixelReader = Windows.Storage.Streams.DataReader.FromBuffer(pixels))
            {
                pixelReader.ReadBytes(pixelBytes);
            }

            var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
            var encoder = await Windows.Graphics.Imaging.BitmapEncoder.CreateAsync(
                Windows.Graphics.Imaging.BitmapEncoder.PngEncoderId, stream);
            encoder.SetPixelData(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8,
                Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied,
                (uint)bitmap.PixelWidth, (uint)bitmap.PixelHeight, 96, 96, pixelBytes);
            await encoder.FlushAsync();

            stream.Seek(0);
            var buffer = new byte[stream.Size];
            using var reader = new Windows.Storage.Streams.DataReader(stream.GetInputStreamAt(0));
            await reader.LoadAsync((uint)stream.Size);
            reader.ReadBytes(buffer);
            await File.WriteAllBytesAsync(filePath, buffer);
            return true;
        }
        catch (Exception ex)
        {
            Log.Write("capture", ex);
            return false;
        }
    }

    public async Task RunCaptureTourAsync(string folder, string? archivePath)
    {
        try
        {
            Directory.CreateDirectory(folder);

            if (!string.IsNullOrEmpty(archivePath) && File.Exists(archivePath))
            {
                OpenArchive(archivePath);
                await Task.Delay(2200);
                await CaptureAsync(Path.Combine(folder, "01-archive.png"));

                if (ContentFrame.Content is ArchivePage page)
                {
                    Log.Info("capture: opening preview");
                    page.OpenPreviewForFirstFile();
                    await Task.Delay(1400);
                    await CaptureAsync(Path.Combine(folder, "02-archive-preview.png"));
                }
            }

            Log.Info("capture: home");
            NavigateTo(typeof(HomePage));
            await Task.Delay(900);
            await CaptureAsync(Path.Combine(folder, "03-home.png"));

            Log.Info("capture: create");
            NavigateTo(typeof(CreatePage));
            await Task.Delay(900);
            await CaptureAsync(Path.Combine(folder, "04-create.png"));

            Log.Info("capture: settings");
            NavigateTo(typeof(SettingsPage));
            await Task.Delay(900);
            await CaptureAsync(Path.Combine(folder, "05-settings.png"));

            Log.Info("capture: about");
            NavigateTo(typeof(AboutPage));
            await Task.Delay(900);
            await CaptureAsync(Path.Combine(folder, "06-about.png"));

            Log.Info("capture: done");
        }
        catch (Exception ex)
        {
            Log.Write("capture-tour", ex);
        }
        finally
        {
            Close();
        }
    }
}

public sealed record NavItem(string Glyph, string Title, Type Page);

public sealed record RecentItem(string DisplayName, string FullPath);
