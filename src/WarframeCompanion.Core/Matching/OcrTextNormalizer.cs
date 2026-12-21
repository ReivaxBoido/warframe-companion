using System.Text.RegularExpressions;

namespace WarframeCompanion.Core.Matching;

public static partial class OcrTextNormalizer
{
    private static readonly HashSet<string> StatusTokens = new(StringComparer.Ordinal)
    {
        "owned",
        "crafted",
        "equipped"
    };

    public static string Normalize(string? rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return string.Empty;
        }

        var text = rawText.Replace('×', 'x').ToLowerInvariant();
        text = QuantityPrefixRegex().Replace(text, string.Empty);
        text = AdjacentPipeRegex().Replace(text, "i");
        text = NonAlphanumericRegex().Replace(text, " ");

        var tokens = text
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(token => !StatusTokens.Contains(token));

        var joined = string.Join(' ', tokens);
        return ApplyGlyphSubstitutions(joined);
    }

    private static string ApplyGlyphSubstitutions(string text) =>
        text
            .Replace('0', 'o')
            .Replace('1', 'i')
            .Replace('5', 's')
            .Replace("rn", "m", StringComparison.Ordinal)
            .Replace("vv", "w", StringComparison.Ordinal);

    [GeneratedRegex(@"^\s*\d+\s*x\s+", RegexOptions.CultureInvariant)]
    private static partial Regex QuantityPrefixRegex();

    [GeneratedRegex(@"(?<=[a-z0-9])\||\|(?=[a-z0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex AdjacentPipeRegex();

    [GeneratedRegex(@"[^a-z0-9]+", RegexOptions.CultureInvariant)]
    private static partial Regex NonAlphanumericRegex();
}
