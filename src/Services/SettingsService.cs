using System.Text.Json;
using CmdDock.Models;

namespace CmdDock.Services;

public sealed class SettingsService
{
    private readonly JsonSerializerOptions _jsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    public SettingsService()
    {
        DataDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CmdDock");
        LogsDirectory = Path.Combine(DataDirectory, "logs");
        SettingsPath = Path.Combine(DataDirectory, "settings.json");
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(LogsDirectory);
    }

    public string DataDirectory { get; }
    public string LogsDirectory { get; }
    public string SettingsPath { get; }

    public AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                var settings = JsonSerializer.Deserialize<AppSettings>(json, _jsonOptions);
                if (settings != null)
                {
                    settings.EnsureDefaults();
                    return settings;
                }
            }
        }
        catch (Exception)
        {
        }

        var defaults = new AppSettings();
        defaults.EnsureDefaults();
        return defaults;
    }

    public void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(DataDirectory);
            var json = JsonSerializer.Serialize(settings, _jsonOptions);
            File.WriteAllText(SettingsPath, json);
        }
        catch (Exception)
        {
        }
    }

    public string? SaveTranscript(string profileName, string text)
    {
        try
        {
            Directory.CreateDirectory(LogsDirectory);
            var safeName = string.Concat(profileName.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
            var path = Path.Combine(LogsDirectory, $"{DateTime.Now:yyyyMMdd-HHmmss}-{safeName}.txt");
            File.WriteAllText(path, text);
            return path;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
