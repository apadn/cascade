using System.Text.Json.Serialization;
using Cascade.Core.Models;

namespace Cascade.App.Services;

public enum AppTheme
{
    System = 0,
    Light,
    Dark,
}

public sealed class AppSettings
{
    public AppTheme Theme { get; set; } = AppTheme.System;
    public OverwriteMode Overwrite { get; set; } = OverwriteMode.Ask;
    public bool ExtractToSubfolder { get; set; } = true;
    public NameEncodingMode Encoding { get; set; } = NameEncodingMode.Auto;
    public PathTraversalPolicy PathPolicy { get; set; } = PathTraversalPolicy.Sanitize;
    public int MaxCompressionRatio { get; set; } = 400;
    public bool RestoreTimestamps { get; set; } = true;
    public bool SkipExistingNewer { get; set; }
    public bool AllowSymbolicLinks { get; set; }
    public bool NotifyOnCompletion { get; set; } = true;
    public bool OpenFolderWhenDone { get; set; }
    public bool DeleteArchiveAfterExtract { get; set; }
    public bool ContextMenuEnabled { get; set; } = true;
    public bool FileAssociationEnabled { get; set; } = true;
    public string? LastFolder { get; set; }
    public string? WindowPlacement { get; set; }
    public bool CheckUpdatesOnStartup { get; set; } = true;
    public string UpdateFeedUrl { get; set; } = "";
    public List<string> RecentFiles { get; set; } = new();
    public int DefaultLevel { get; set; } = 5;
    public int LastFormatIndex { get; set; }
    public bool HasCompletedOnboarding { get; set; }
}

public static class SettingsService
{
    private static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Cascade");

    private static string FilePath => Path.Combine(Folder, "settings.json");

    public static string DataFolder
    {
        get
        {
            Directory.CreateDirectory(Folder);
            return Folder;
        }
    }

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var json = File.ReadAllText(FilePath);
                var model = System.Text.Json.JsonSerializer.Deserialize(json, SettingsJsonContext.Default.AppSettings);
                if (model != null) return model;
            }
        }
        catch (Exception ex)
        {
            Log.Write("settings-load", ex);
        }
        return new AppSettings();
    }

    public static void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var json = System.Text.Json.JsonSerializer.Serialize(settings, SettingsJsonContext.Default.AppSettings);
            File.WriteAllText(FilePath, json);
        }
        catch (Exception ex)
        {
            Log.Write("settings-save", ex);
        }
    }

}

/// <summary>
/// Source-generated serializer: trimming removes the reflection-based path, so the settings
/// model needs a compile-time contract.
/// </summary>
[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(AppSettings))]
internal partial class SettingsJsonContext : JsonSerializerContext
{
}
