using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using SqlLockMonitor.Models;

namespace SqlLockMonitor.Services;

public sealed record ConfigLoadResult(
    AppConfig Config,
    string ConfigPath,
    bool CreatedDefaultFile,
    string? WarningMessage);

public static class ConfigService
{
    public const string DefaultFileName = "config.json";

    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static string GetDefaultConfigPath(string? baseDirectory = null)
    {
        if (!string.IsNullOrWhiteSpace(baseDirectory))
        {
            return Path.Combine(baseDirectory, DefaultFileName);
        }

        var processDir = Path.GetDirectoryName(Environment.ProcessPath);
        var dir = !string.IsNullOrWhiteSpace(processDir)
            ? processDir
            : AppContext.BaseDirectory;
        return Path.Combine(dir, DefaultFileName);
    }

    public static ConfigLoadResult LoadOrCreate(string? configPath = null)
    {
        var path = string.IsNullOrWhiteSpace(configPath)
            ? GetDefaultConfigPath()
            : configPath;

        if (!File.Exists(path))
        {
            var defaultConfig = new AppConfig();
            defaultConfig.Normalize();

            try
            {
                var directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrWhiteSpace(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                var json = JsonSerializer.Serialize(defaultConfig, WriteOptions);
                File.WriteAllText(path, json + Environment.NewLine, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                return new ConfigLoadResult(defaultConfig, path, CreatedDefaultFile: true, WarningMessage: null);
            }
            catch (Exception ex)
            {
                return new ConfigLoadResult(
                    defaultConfig,
                    path,
                    CreatedDefaultFile: false,
                    WarningMessage: $"無法自動建立預設設定檔 ({Path.GetFileName(path)})：{ex.Message}，已改用內建預設值。");
            }
        }

        try
        {
            var json = File.ReadAllText(path, Encoding.UTF8);
            var loaded = JsonSerializer.Deserialize<AppConfig>(json, ReadOptions) ?? new AppConfig();
            loaded.Normalize();
            return new ConfigLoadResult(loaded, path, CreatedDefaultFile: false, WarningMessage: null);
        }
        catch (Exception ex)
        {
            var fallback = new AppConfig();
            fallback.Normalize();
            return new ConfigLoadResult(
                fallback,
                path,
                CreatedDefaultFile: false,
                WarningMessage: $"讀取設定檔 ({Path.GetFileName(path)}) 失敗：{ex.Message}，已改用內建預設值。");
        }
    }
}
