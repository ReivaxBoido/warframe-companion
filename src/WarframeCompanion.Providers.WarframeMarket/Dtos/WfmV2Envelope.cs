using System.Text.Json.Serialization;

namespace WarframeCompanion.Providers.WarframeMarket.Dtos;

internal sealed class WfmV2Envelope<T>
{
    [JsonPropertyName("apiVersion")]
    public string? ApiVersion { get; init; }

    [JsonPropertyName("data")]
    public T? Data { get; init; }

    [JsonPropertyName("error")]
    public object? Error { get; init; }
}
