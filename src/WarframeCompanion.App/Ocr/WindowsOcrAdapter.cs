using System.Drawing.Imaging;
using WarframeCompanion.Core.Capture;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace WarframeCompanion.App.Ocr;

internal sealed class WindowsOcrAdapter
{
    private readonly OcrEngine? _engine;

    public WindowsOcrAdapter()
    {
        _engine = CreateEnglishEngine();
    }

    public bool IsAvailable => _engine is not null;

    public async Task<IReadOnlyList<DetectedRewardSlot>> RecognizeRewardSlotsAsync(
        Bitmap bandBitmap,
        CancellationToken cancellationToken)
    {
        if (_engine is null)
        {
            throw new InvalidOperationException("Windows English OCR language pack is not installed.");
        }

        cancellationToken.ThrowIfCancellationRequested();

        using var memoryStream = new MemoryStream();
        bandBitmap.Save(memoryStream, ImageFormat.Png);
        memoryStream.Position = 0;

        using var randomAccessStream = memoryStream.AsRandomAccessStream();
        var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(randomAccessStream);
        using var softwareBitmap = await decoder.GetSoftwareBitmapAsync(
            BitmapPixelFormat.Bgra8,
            BitmapAlphaMode.Premultiplied);

        cancellationToken.ThrowIfCancellationRequested();

        var ocrResult = await _engine.RecognizeAsync(softwareBitmap);
        var words = ExtractWordBoxes(ocrResult);
        return RewardSlotClusterer.ClusterWords(words, bandBitmap.Width);
    }

    private static OcrEngine? CreateEnglishEngine()
    {
        var englishLanguage = OcrEngine.AvailableRecognizerLanguages
            .FirstOrDefault(language => language.LanguageTag.StartsWith("en", StringComparison.OrdinalIgnoreCase));

        if (englishLanguage is not null)
        {
            return OcrEngine.TryCreateFromLanguage(englishLanguage);
        }

        return OcrEngine.TryCreateFromLanguage(new Language("en-US"));
    }

    private static List<OcrWordBox> ExtractWordBoxes(OcrResult ocrResult)
    {
        var words = new List<OcrWordBox>();
        foreach (var line in ocrResult.Lines)
        {
            foreach (var word in line.Words)
            {
                var rect = word.BoundingRect;
                words.Add(new OcrWordBox(word.Text, rect.X, rect.Y, rect.Width, rect.Height));
            }
        }

        return words;
    }
}
