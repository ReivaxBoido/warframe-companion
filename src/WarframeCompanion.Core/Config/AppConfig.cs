namespace WarframeCompanion.Core.Config;

public sealed record AppConfig(
    string Hotkey,
    string Platform,
    int OverlayTimeoutSeconds,
    bool Crossplay = AppConfig.DefaultCrossplay)
{
    public const string DefaultHotkey = "F9";
    public const string DefaultPlatform = "pc";
    public const bool DefaultCrossplay = true;
    public const int DefaultOverlayTimeoutSeconds = 15;
    public const int MinOverlayTimeoutSeconds = 3;
    public const int MaxOverlayTimeoutSeconds = 60;

    public static readonly IReadOnlyList<string> AllowedPlatforms =
    [
        "pc",
        "playstation",
        "xbox",
        "switch"
    ];

    public static AppConfig Default { get; } = new(
        DefaultHotkey,
        DefaultPlatform,
        DefaultOverlayTimeoutSeconds,
        DefaultCrossplay);

    public AppConfig Normalize()
    {
        var hotkey = string.IsNullOrWhiteSpace(Hotkey) ? DefaultHotkey : Hotkey.Trim();
        var platform = NormalizePlatform(Platform);
        var timeout = Math.Clamp(
            OverlayTimeoutSeconds,
            MinOverlayTimeoutSeconds,
            MaxOverlayTimeoutSeconds);

        return new AppConfig(hotkey, platform, timeout, Crossplay);
    }

    public static string NormalizePlatform(string? platform)
    {
        if (string.IsNullOrWhiteSpace(platform))
        {
            return DefaultPlatform;
        }

        var normalized = platform.Trim().ToLowerInvariant();
        return AllowedPlatforms.Contains(normalized, StringComparer.Ordinal)
            ? normalized
            : DefaultPlatform;
    }
}
