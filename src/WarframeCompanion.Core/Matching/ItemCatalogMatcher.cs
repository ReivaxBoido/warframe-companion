using WarframeCompanion.Core.Models;

namespace WarframeCompanion.Core.Matching;

public sealed class ItemCatalogMatcher
{
    public const double DefaultMinimumConfidence = 0.80;

    private const int MinimumInputLength = 4;
    private const string BlueprintSuffix = " blueprint";

    private static readonly string[] UntradeableTargets =
    [
        "forma blueprint",
        "forma"
    ];

    private readonly List<NormalizedCandidate> _candidates;
    private readonly double _minimumConfidence;

    public ItemCatalogMatcher(
        IEnumerable<MarketItem> catalog,
        double minimumConfidence = DefaultMinimumConfidence)
    {
        _minimumConfidence = minimumConfidence;
        _candidates = BuildCandidates(catalog);
    }

    public ItemMatchResult Match(string? rawOcrText)
    {
        var normalized = OcrTextNormalizer.Normalize(rawOcrText);
        if (normalized.Length < MinimumInputLength || IsExcludedInputSuffix(normalized))
        {
            return new ItemMatchResult(MatchStatus.Unmatched, null, 0.0, normalized);
        }

        if (IsUntradeableMatch(normalized))
        {
            return new ItemMatchResult(MatchStatus.Untradeable, null, 1.0, normalized);
        }

        var exactMatch = FindExactCandidate(normalized);
        if (exactMatch is not null)
        {
            return new ItemMatchResult(MatchStatus.Matched, exactMatch.Item, 1.0, normalized);
        }

        return FindBestFuzzyMatch(normalized);
    }

    private bool IsUntradeableMatch(string normalizedInput)
    {
        foreach (var target in UntradeableTargets)
        {
            if (CalculateSimilarity(normalizedInput, target) >= _minimumConfidence)
            {
                return true;
            }
        }

        return false;
    }

    private NormalizedCandidate? FindExactCandidate(string normalizedInput)
    {
        var withBlueprint = AppendBlueprintIfMissing(normalizedInput);

        return _candidates
            .Where(candidate =>
                string.Equals(candidate.NormalizedName, normalizedInput, StringComparison.Ordinal) ||
                (withBlueprint is not null &&
                 string.Equals(candidate.NormalizedName, withBlueprint, StringComparison.Ordinal)))
            .OrderBy(candidate => Math.Abs(candidate.NormalizedName.Length - normalizedInput.Length))
            .ThenBy(candidate => candidate.Item.ItemKey, StringComparer.Ordinal)
            .FirstOrDefault();
    }

    private ItemMatchResult FindBestFuzzyMatch(string normalizedInput)
    {
        var withBlueprint = AppendBlueprintIfMissing(normalizedInput);
        NormalizedCandidate? bestCandidate = null;
        var bestScore = 0.0;
        var bestLengthDelta = int.MaxValue;

        foreach (var candidate in _candidates)
        {
            var score = ScoreCandidate(candidate.NormalizedName, normalizedInput, withBlueprint);
            var lengthDelta = Math.Abs(candidate.NormalizedName.Length - normalizedInput.Length);

            if (IsBetterCandidate(candidate, score, lengthDelta, bestCandidate, bestScore, bestLengthDelta))
            {
                bestCandidate = candidate;
                bestScore = score;
                bestLengthDelta = lengthDelta;
            }
        }

        if (bestCandidate is null || bestScore < _minimumConfidence)
        {
            return new ItemMatchResult(MatchStatus.Unmatched, null, bestScore, normalizedInput);
        }

        return new ItemMatchResult(MatchStatus.Matched, bestCandidate.Item, bestScore, normalizedInput);
    }

    private static double ScoreCandidate(string candidateName, string normalizedInput, string? withBlueprint)
    {
        var score = CalculateSimilarity(normalizedInput, candidateName);
        if (withBlueprint is not null && candidateName.EndsWith(BlueprintSuffix, StringComparison.Ordinal))
        {
            var blueprintScore = CalculateSimilarity(withBlueprint, candidateName);
            if (blueprintScore > score)
            {
                score = blueprintScore;
            }
        }

        return score;
    }

    private static bool IsBetterCandidate(
        NormalizedCandidate candidate,
        double score,
        int lengthDelta,
        NormalizedCandidate? bestCandidate,
        double bestScore,
        int bestLengthDelta)
    {
        if (bestCandidate is null)
        {
            return true;
        }

        const double scoreEpsilon = 1e-12;
        if (score > bestScore + scoreEpsilon)
        {
            return true;
        }

        if (Math.Abs(score - bestScore) > scoreEpsilon)
        {
            return false;
        }

        if (lengthDelta != bestLengthDelta)
        {
            return lengthDelta < bestLengthDelta;
        }

        return string.CompareOrdinal(candidate.Item.ItemKey, bestCandidate.Item.ItemKey) < 0;
    }

    private static string? AppendBlueprintIfMissing(string normalizedInput) =>
        normalizedInput.EndsWith(BlueprintSuffix, StringComparison.Ordinal)
            ? null
            : normalizedInput + BlueprintSuffix;

    private static bool IsExcludedInputSuffix(string normalizedInput) =>
        normalizedInput.EndsWith(" set", StringComparison.Ordinal) ||
        normalizedInput.EndsWith(" relic", StringComparison.Ordinal);

    private static double CalculateSimilarity(string left, string right)
    {
        var maxLength = Math.Max(left.Length, right.Length);
        if (maxLength == 0)
        {
            return 1.0;
        }

        var distance = CalculateLevenshteinDistance(left, right);
        return 1.0 - (distance / (double)maxLength);
    }

    private static int CalculateLevenshteinDistance(string source, string target)
    {
        var sourceLength = source.Length;
        var targetLength = target.Length;
        var row = new int[targetLength + 1];

        for (var j = 0; j <= targetLength; j++)
        {
            row[j] = j;
        }

        for (var i = 1; i <= sourceLength; i++)
        {
            var previousDiagonal = row[0];
            row[0] = i;

            for (var j = 1; j <= targetLength; j++)
            {
                var temp = row[j];
                var substitutionCost = source[i - 1] == target[j - 1] ? 0 : 1;
                var deletion = row[j] + 1;
                var insertion = row[j - 1] + 1;
                var substitution = previousDiagonal + substitutionCost;

                row[j] = Math.Min(Math.Min(deletion, insertion), substitution);
                previousDiagonal = temp;
            }
        }

        return row[targetLength];
    }

    private static List<NormalizedCandidate> BuildCandidates(IEnumerable<MarketItem> catalog)
    {
        var candidates = new List<NormalizedCandidate>();
        foreach (var item in catalog)
        {
            if (!IsPrimePartCandidate(item))
            {
                continue;
            }

            var normalizedName = OcrTextNormalizer.Normalize(item.DisplayName);
            if (!string.IsNullOrEmpty(normalizedName))
            {
                candidates.Add(new NormalizedCandidate(item, normalizedName));
            }
        }

        return candidates;
    }

    private static bool IsPrimePartCandidate(MarketItem item)
    {
        var isPrime = HasTag(item, "prime") ||
                      item.DisplayName.Contains("Prime", StringComparison.OrdinalIgnoreCase);

        if (!isPrime)
        {
            return false;
        }

        if (HasTag(item, "set") || HasTag(item, "relic"))
        {
            return false;
        }

        return !item.DisplayName.EndsWith(" Set", StringComparison.OrdinalIgnoreCase) &&
               !item.DisplayName.EndsWith(" Relic", StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasTag(MarketItem item, string tag) =>
        item.Tags.Any(existing => string.Equals(existing, tag, StringComparison.OrdinalIgnoreCase));

    private sealed record NormalizedCandidate(MarketItem Item, string NormalizedName);
}
