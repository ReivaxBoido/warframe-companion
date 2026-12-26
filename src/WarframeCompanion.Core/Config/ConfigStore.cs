using System.Text.Json;

namespace WarframeCompanion.Core.Config;

public sealed class ConfigStore
{
    public const string FileName = "config.json";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly string _configDirectory;
    private readonly string _configFilePath;

    public ConfigStore(string? configDirectory = null)
    {
        _configDirectory = string.IsNullOrWhiteSpace(configDirectory)
            ? GetDefaultConfigDirectory()
            : configDirectory;
        _configFilePath = Path.Combine(_configDirectory, FileName);
    }

    public static string GetDefaultConfigDirectory() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WarframeCompanion");

    public async Task<AppConfig> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_configFilePath))
        {
            return AppConfig.Default;
        }

        try
        {
            await using var stream = File.OpenRead(_configFilePath);
            var dto = await JsonSerializer.DeserializeAsync<ConfigDto>(stream, SerializerOptions, cancellationToken)
                .ConfigureAwait(false);

            if (dto is null)
            {
                return AppConfig.Default;
            }

            return new AppConfig(
                dto.Hotkey ?? AppConfig.DefaultHotkey,
                dto.Platform ?? AppConfig.DefaultPlatform,
                dto.OverlayTimeoutSeconds ?? AppConfig.DefaultOverlayTimeoutSeconds,
                dto.Crossplay ?? AppConfig.DefaultCrossplay).Normalize();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return AppConfig.Default;
        }
    }

    public async Task SaveAsync(AppConfig config, CancellationToken cancellationToken = default)
    {
        var normalized = config.Normalize();
        var dto = new ConfigDto(
            normalized.Hotkey,
            normalized.Platform,
            normalized.OverlayTimeoutSeconds,
            normalized.Crossplay);

        Directory.CreateDirectory(_configDirectory);
        var tempFilePath = Path.Combine(_configDirectory, $"config.{Guid.NewGuid():N}.tmp");

        try
        {
            await using (var stream = File.Create(tempFilePath))
            {
                await JsonSerializer.SerializeAsync(stream, dto, SerializerOptions, cancellationToken)
                    .ConfigureAwait(false);
            }

            File.Move(tempFilePath, _configFilePath, overwrite: true);
        }
        catch
        {
            TryDeleteTempFile(tempFilePath);
            throw;
        }
    }

    private static void TryDeleteTempFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private sealed record ConfigDto(
        string? Hotkey,
        string? Platform,
        int? OverlayTimeoutSeconds,
        bool? Crossplay);
}
