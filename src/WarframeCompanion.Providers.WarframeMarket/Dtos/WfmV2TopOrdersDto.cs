using System.Text.Json.Serialization;

namespace WarframeCompanion.Providers.WarframeMarket.Dtos;

internal sealed class WfmV2OrderDto
{
    [JsonPropertyName("type")]
    public string? Type { get; init; }

    [JsonPropertyName("platinum")]
    public int Platinum { get; init; }

    [JsonPropertyName("visible")]
    public bool Visible { get; init; }

    [JsonPropertyName("user")]
    public WfmV2OrderUserDto? User { get; init; }
}

internal sealed class WfmV2OrderUserDto
{
    [JsonPropertyName("status")]
    public string? Status { get; init; }
}
