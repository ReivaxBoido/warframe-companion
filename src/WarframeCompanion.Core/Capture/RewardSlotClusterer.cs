namespace WarframeCompanion.Core.Capture;

public static class RewardSlotClusterer
{
    public const int DefaultMaxSlots = 4;

    private const double MinimumGapPixels = 12.0;
    private const double BandWidthGapFraction = 0.035;
    private const double LineCenterToleranceFactor = 0.6;

    public static IReadOnlyList<DetectedRewardSlot> ClusterWords(
        IReadOnlyList<OcrWordBox> words,
        int bandWidth,
        int maxSlots = DefaultMaxSlots)
    {
        if (maxSlots <= 0 || words.Count == 0)
        {
            return [];
        }

        var validWords = words
            .Where(IsValidWord)
            .OrderBy(word => word.Left)
            .ToArray();

        if (validWords.Length == 0)
        {
            return [];
        }

        var gapThreshold = Math.Max(MinimumGapPixels, Math.Max(0, bandWidth) * BandWidthGapFraction);
        var clusters = GroupIntoHorizontalClusters(validWords, gapThreshold);

        if (clusters.Count > maxSlots)
        {
            clusters = clusters
                .OrderByDescending(GetClusterCharacterCount)
                .ThenBy(GetClusterLeft)
                .Take(maxSlots)
                .ToList();
        }

        clusters.Sort((left, right) => GetClusterLeft(left).CompareTo(GetClusterLeft(right)));

        var slots = new DetectedRewardSlot[clusters.Count];
        for (var index = 0; index < clusters.Count; index++)
        {
            slots[index] = BuildSlot(index, clusters[index]);
        }

        return slots;
    }

    private static bool IsValidWord(OcrWordBox word) =>
        !string.IsNullOrWhiteSpace(word.Text) && word.Width > 0 && word.Height > 0;

    private static List<List<OcrWordBox>> GroupIntoHorizontalClusters(
        IReadOnlyList<OcrWordBox> sortedWords,
        double gapThreshold)
    {
        var clusters = new List<List<OcrWordBox>>();
        var currentCluster = new List<OcrWordBox> { sortedWords[0] };
        var currentRight = sortedWords[0].Left + sortedWords[0].Width;

        for (var index = 1; index < sortedWords.Count; index++)
        {
            var word = sortedWords[index];
            var gap = word.Left - currentRight;
            if (gap <= gapThreshold)
            {
                currentCluster.Add(word);
                currentRight = Math.Max(currentRight, word.Left + word.Width);
            }
            else
            {
                clusters.Add(currentCluster);
                currentCluster = [word];
                currentRight = word.Left + word.Width;
            }
        }

        clusters.Add(currentCluster);
        return clusters;
    }

    private static DetectedRewardSlot BuildSlot(int slotIndex, IReadOnlyList<OcrWordBox> cluster)
    {
        var orderedText = ReconstructReadingOrder(cluster);
        var minLeft = cluster.Min(word => word.Left);
        var minTop = cluster.Min(word => word.Top);
        var maxRight = cluster.Max(word => word.Left + word.Width);
        var maxBottom = cluster.Max(word => word.Top + word.Height);

        var rect = new ScreenRect(
            (int)Math.Floor(minLeft),
            (int)Math.Floor(minTop),
            (int)Math.Ceiling(maxRight - minLeft),
            (int)Math.Ceiling(maxBottom - minTop));

        return new DetectedRewardSlot(slotIndex, orderedText, rect);
    }

    private static string ReconstructReadingOrder(IReadOnlyList<OcrWordBox> cluster)
    {
        var averageHeight = cluster.Average(word => word.Height);
        var lineTolerance = averageHeight * LineCenterToleranceFactor;

        var lines = new List<(double CenterY, List<OcrWordBox> Words)>();
        foreach (var word in cluster.OrderBy(GetVerticalCenter))
        {
            var centerY = GetVerticalCenter(word);
            var matchedLineIndex = -1;

            for (var lineIndex = 0; lineIndex < lines.Count; lineIndex++)
            {
                if (Math.Abs(lines[lineIndex].CenterY - centerY) <= lineTolerance)
                {
                    matchedLineIndex = lineIndex;
                    break;
                }
            }

            if (matchedLineIndex >= 0)
            {
                var line = lines[matchedLineIndex];
                line.Words.Add(word);
                lines[matchedLineIndex] = (line.Words.Average(GetVerticalCenter), line.Words);
            }
            else
            {
                lines.Add((centerY, [word]));
            }
        }

        var orderedWords = lines
            .OrderBy(line => line.CenterY)
            .SelectMany(line => line.Words.OrderBy(word => word.Left))
            .Select(word => word.Text.Trim());

        return string.Join(' ', orderedWords);
    }

    private static double GetVerticalCenter(OcrWordBox word) => word.Top + (word.Height / 2.0);

    private static double GetClusterLeft(IReadOnlyList<OcrWordBox> cluster) => cluster.Min(word => word.Left);

    private static int GetClusterCharacterCount(IReadOnlyList<OcrWordBox> cluster) =>
        cluster.Sum(word => word.Text.Trim().Length);
}
