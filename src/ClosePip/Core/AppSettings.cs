using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClosePip.Core;

public sealed record AppSettings
{
    public const int CurrentVersion = 1;

    public int Version { get; init; } = CurrentVersion;

    public bool Enabled { get; init; } = true;

    public Hotkey Hotkey { get; init; } = Hotkey.Default;

    public static AppSettings Default => new();
}

public sealed record SettingsLoadResult(AppSettings Settings, string? Notice);

public sealed record SettingsSaveResult(bool Success, string? Error);

/// <summary>Loads and atomically saves the per-user settings file.</summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public SettingsStore(string? filePath = null)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            filePath = Path.Combine(localAppData, "ClosePip", "settings.json");
        }

        FilePath = Path.GetFullPath(filePath);
    }

    public string FilePath { get; }

    public SettingsLoadResult Load()
    {
        if (!File.Exists(FilePath))
        {
            return new SettingsLoadResult(AppSettings.Default, null);
        }

        string raw;
        try
        {
            raw = File.ReadAllText(FilePath, Encoding.UTF8);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new SettingsLoadResult(
                AppSettings.Default,
                $"无法读取设置文件，已使用默认快捷键 Esc。{ex.Message}");
        }

        try
        {
            var dto = JsonSerializer.Deserialize<SettingsDto>(raw, JsonOptions);
            if (dto is null || dto.Version != AppSettings.CurrentVersion)
            {
                throw new JsonException("版本不受支持。");
            }

            if (dto.Hotkey is null)
            {
                throw new JsonException("缺少快捷键。");
            }

            if (!Hotkey.TryParse(dto.Hotkey.Key, dto.Hotkey.Modifiers, out var hotkey, out var hotkeyError))
            {
                throw new JsonException(hotkeyError ?? "快捷键无效。");
            }

            var settings = new AppSettings
            {
                Version = AppSettings.CurrentVersion,
                Enabled = dto.Enabled ?? true,
                Hotkey = hotkey,
            };
            return new SettingsLoadResult(settings, null);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            var backupNote = TryBackupInvalidFile(out var backupPath)
                ? $"原文件已备份为 {Path.GetFileName(backupPath)}。"
                : "原文件未能备份。";
            return new SettingsLoadResult(
                AppSettings.Default,
                $"设置文件内容无效，已恢复默认快捷键 Esc。{backupNote}");
        }
    }

    public SettingsSaveResult Save(AppSettings settings)
    {
        var tempPath = FilePath + ".tmp";
        try
        {
            var directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var dto = new SettingsDto
            {
                Version = AppSettings.CurrentVersion,
                Enabled = settings.Enabled,
                Hotkey = new HotkeyDto
                {
                    Key = settings.Hotkey.KeyName,
                    Modifiers = settings.Hotkey.ModifierNames.ToArray(),
                },
            };
            var json = JsonSerializer.Serialize(dto, JsonOptions);
            File.WriteAllText(tempPath, json, Utf8NoBom);
            File.Move(tempPath, FilePath, overwrite: true);
            return new SettingsSaveResult(true, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            try
            {
                if (File.Exists(tempPath)) File.Delete(tempPath);
            }
            catch
            {
                // Best effort cleanup only.
            }

            return new SettingsSaveResult(false, ex.Message);
        }
    }

    private bool TryBackupInvalidFile(out string backupPath)
    {
        backupPath = FilePath + ".bad";
        try
        {
            File.Move(FilePath, backupPath, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private sealed class SettingsDto
    {
        public int Version { get; set; }

        public bool? Enabled { get; set; }

        public HotkeyDto? Hotkey { get; set; }
    }

    private sealed class HotkeyDto
    {
        public string? Key { get; set; }

        public string[]? Modifiers { get; set; }
    }
}
