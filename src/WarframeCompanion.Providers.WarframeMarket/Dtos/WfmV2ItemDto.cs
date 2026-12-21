using System.Text.Json.Serialization;

namespace WarframeCompanion.Providers.WarframeMarket.Dtos;

internal sealed class WfmV2ItemDto
{
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    [JsonPropertyName("slug")]
    public string? Slug { get; init; }

    [JsonPropertyName("tags")]
    public List<string>? Tags { get; init; }

    [JsonPropertyName("i18n")]
    public Dictionary<string, WfmV2ItemI18nDto>? I18n { get; init; }
}

internal sealed class WfmV2ItemI18nDto
{
    [JsonPropertyName("name")]
    public string? Name { get; init; }
}
