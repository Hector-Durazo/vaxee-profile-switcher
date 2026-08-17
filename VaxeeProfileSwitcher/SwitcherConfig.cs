using System.Text.Json;

namespace VaxeeProfileSwitcher;

internal sealed class SwitcherConfig
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public List<string> TriggerProcesses { get; set; } = new() { "cs2" };

    public int PollIntervalMilliseconds { get; set; } = 1000;

    public static string ConfigPath
    {
        get
        {
            var overridePath = Environment.GetEnvironmentVariable("VAXEE_SWITCHER_CONFIG");
            if (!string.IsNullOrWhiteSpace(overridePath))
            {
                return Path.GetFullPath(overridePath);
            }

            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "VaxeeProfileSwitcher",
                "config.json");
        }
    }

    public static SwitcherConfig LoadOrCreate()
    {
        if (!File.Exists(ConfigPath))
        {
            var defaultConfig = new SwitcherConfig();
            defaultConfig.NormalizeAndValidate();
            defaultConfig.Save();
            return defaultConfig;
        }

        var json = File.ReadAllText(ConfigPath);
        var config = JsonSerializer.Deserialize<SwitcherConfig>(json, JsonOptions)
                     ?? throw new InvalidDataException("The configuration file is empty.");
        config.NormalizeAndValidate();
        return config;
    }

    public void Save()
    {
        NormalizeAndValidate();
        var directory = Path.GetDirectoryName(ConfigPath)
                        ?? throw new InvalidOperationException("The configuration path has no parent directory.");
        Directory.CreateDirectory(directory);

        var temporaryPath = ConfigPath + ".tmp";
        File.WriteAllText(temporaryPath, JsonSerializer.Serialize(this, JsonOptions));
        File.Move(temporaryPath, ConfigPath, overwrite: true);
    }

    public void NormalizeAndValidate()
    {
        TriggerProcesses = TriggerProcesses
            .Select(NormalizeProcessName)
            .Where(process => process.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(process => process, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (PollIntervalMilliseconds is < 250 or > 10_000)
        {
            throw new InvalidDataException("PollIntervalMilliseconds must be between 250 and 10000.");
        }
    }

    public static string NormalizeProcessName(string value)
    {
        var trimmed = value.Trim().Trim('"');
        if (trimmed.Length == 0)
        {
            return string.Empty;
        }

        var fileName = Path.GetFileName(trimmed);
        return fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? fileName[..^4]
            : fileName;
    }
}
