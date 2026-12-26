namespace WarframeCompanion.Core.Capture;

public static class InventoryGridDetector
{
    public const int MaxSlotsPerRow = 12;

    private const double HorizontalGapHeightFactor = 3.0;
    private const double VerticalCenterHeightFactor = 0.8;

    public static bool HasInventoryHeader(IReadOnlyList<OcrWordBox> words)
    {
        if (words.Count < 2)
        {
            return false;
        }

        var primeWords = new List<OcrWordBox>();
        var partsWords = new List<OcrWordBox>();

        foreach (var word in words)
        {
            var token = NormalizeLettersOnly(word.Text);
            if (token == "prime")
            {
                primeWords.Add(word);
            }
            else if (token == "parts")
            {
                partsWords.Add(word);
            }
        }

        foreach (var prime in primeWords)
        {
            var primeCenterY = prime.Top + (prime.Height / 2.0);
            var primeRight = prime.Left + prime.Width;

            foreach (var parts in partsWords)
            {
                if (parts.Left < prime.Left)
                {
                    continue;
                }

                var maxHeight = Math.Max(prime.Height, parts.Height);
                if (maxHeight <= 0)
                {
                    continue;
                }

                var partsCenterY = parts.Top + (parts.Height / 2.0);
                var horizontalGap = parts.Left - primeRight;
                var verticalCenterDelta = Math.Abs(partsCenterY - primeCenterY);

                if (horizontalGap <= maxHeight * HorizontalGapHeightFactor &&
                    verticalCenterDelta <= maxHeight * VerticalCenterHeightFactor)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static string NormalizeLettersOnly(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        return new string(text.Where(char.IsLetter).Select(char.ToLowerInvariant).ToArray());
    }
}
