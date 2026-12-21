namespace WarframeCompanion.Core.Capture;

public static class RewardRowLocator
{
    private const double VerticalRowGapFactor = 1.0;
    private const double EffectiveBandWidthFraction = 0.68;

    public static IReadOnlyList<IReadOnlyList<DetectedRewardSlot>> LocateCandidateRows(
        IReadOnlyList<OcrWordBox> words,
        int viewportWidth,
        int maxSlotsPerRow = RewardSlotClusterer.DefaultMaxSlots)
    {
        if (maxSlotsPerRow <= 0 || words.Count == 0)
        {
            return [];
        }

        var validWords = words
            .Where(word => !string.IsNullOrWhiteSpace(word.Text) && word.Width > 0 && word.Height > 0)
            .OrderBy(word => word.Top)
            .ToArray();

        if (validWords.Length == 0)
        {
            return [];
        }

        var verticalBands = GroupIntoVerticalBands(validWords);
        var effectiveBandWidth = (int)Math.Round(Math.Max(1, viewportWidth) * EffectiveBandWidthFraction);
        var candidateRows = new List<IReadOnlyList<DetectedRewardSlot>>(verticalBands.Count);

        foreach (var bandWords in verticalBands)
        {
            var rowSlots = RewardSlotClusterer.ClusterWords(bandWords, effectiveBandWidth, maxSlotsPerRow);
            if (rowSlots.Count > 0)
            {
                candidateRows.Add(rowSlots);
            }
        }

        return candidateRows;
    }

    private static List<List<OcrWordBox>> GroupIntoVerticalBands(IReadOnlyList<OcrWordBox> sortedWords)
    {
        var bands = new List<List<OcrWordBox>>();
        var currentBand = new List<OcrWordBox> { sortedWords[0] };
        var currentBottom = sortedWords[0].Top + sortedWords[0].Height;
        var heightSum = sortedWords[0].Height;

        for (var index = 1; index < sortedWords.Count; index++)
        {
            var word = sortedWords[index];
            var averageHeight = heightSum / currentBand.Count;
            var maxAllowedGap = Math.Max(word.Height, averageHeight) * VerticalRowGapFactor;

            if (word.Top - currentBottom <= maxAllowedGap)
            {
                currentBand.Add(word);
                currentBottom = Math.Max(currentBottom, word.Top + word.Height);
                heightSum += word.Height;
            }
            else
            {
                bands.Add(currentBand);
                currentBand = [word];
                currentBottom = word.Top + word.Height;
                heightSum = word.Height;
            }
        }

        bands.Add(currentBand);
        return bands;
    }
}
