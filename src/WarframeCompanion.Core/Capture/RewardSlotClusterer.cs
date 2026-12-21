namespace WarframeCompanion.Core.Capture;

public static class RewardSlotClusterer
{
    public const int DefaultMaxSlots = 4;

    private const double MinimumGapPixels = 10.0;
    private const double BandWidthGapFraction = 0.020;
    private const double LineCenterToleranceFactor = 0.6;
    private const double VerticalBlockGapFactor = 1.0;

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
        var titleWords = ExtractTopContiguousBlockWords(cluster);
        var orderedText = string.Join(' ', titleWords.Select(word => word.Text.Trim()));
        var minLeft = titleWords.Min(word => word.Left);
        var minTop = titleWords.Min(word => word.Top);
        var maxRight = titleWords.Max(word => word.Left + word.Width);
        var maxBottom = titleWords.Max(word => word.Top + word.Height);

        var rect = new ScreenRect(
            (int)Math.Floor(minLeft),
            (int)Math.Floor(minTop),
            (int)Math.Ceiling(maxRight - minLeft),
            (int)Math.Ceiling(maxBottom - minTop));

        return new DetectedRewardSlot(slotIndex, orderedText, rect);
    }

    private static List<OcrWordBox> ExtractTopContiguousBlockWords(IReadOnlyList<OcrWordBox> cluster)
    {
        var averageHeight = cluster.Average(word => word.Height);
        var lineTolerance = averageHeight * LineCenterToleranceFactor;

        var lines = new List<VisualLine>();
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
                lines[matchedLineIndex] = new VisualLine(
                    line.Words.Average(GetVerticalCenter),
                    Math.Min(line.MinTop, word.Top),
                    Math.Max(line.MaxBottom, word.Top + word.Height),
                    line.Words);
            }
            else
            {
                lines.Add(new VisualLine(centerY, word.Top, word.Top + word.Height, [word]));
            }
        }

        lines.Sort((left, right) => left.CenterY.CompareTo(right.CenterY));

        var resultWords = new List<OcrWordBox>();
        var maxVerticalGap = averageHeight * VerticalBlockGapFactor;
        var previousBottom = lines[0].MaxBottom;
        resultWords.AddRange(lines[0].Words.OrderBy(word => word.Left));

        for (var index = 1; index < lines.Count; index++)
        {
            var line = lines[index];
            if (line.MinTop - previousBottom > maxVerticalGap)
            {
                break;
            }

            resultWords.AddRange(line.Words.OrderBy(word => word.Left));
            previousBottom = Math.Max(previousBottom, line.MaxBottom);
        }

        return resultWords;
    }

    private sealed record VisualLine(
        double CenterY,
        double MinTop,
        double MaxBottom,
        List<OcrWordBox> Words);

    private static double GetVerticalCenter(OcrWordBox word) => word.Top + (word.Height / 2.0);

    private static double GetClusterLeft(IReadOnlyList<OcrWordBox> cluster) => cluster.Min(word => word.Left);

    private static int GetClusterCharacterCount(IReadOnlyList<OcrWordBox> cluster) =>
        cluster.Sum(word => word.Text.Trim().Length);
}
