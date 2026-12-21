using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using WarframeCompanion.Core.Capture;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace WarframeCompanion.App.Ocr;

internal sealed class WindowsOcrAdapter
{
    private const int HighContrastScaleFactor = 2;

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
        var words = await RecognizeWordsAsync(bandBitmap, coordinateScale: 1.0, cancellationToken);
        return RewardSlotClusterer.ClusterWords(words, bandBitmap.Width);
    }

    public async Task<IReadOnlyList<DetectedRewardSlot>> RecognizeRewardSlotsHighContrastAsync(
        Bitmap bandBitmap,
        CancellationToken cancellationToken)
    {
        using var enhancedBitmap = CreateWarmGoldHighContrastBitmap(bandBitmap);
        var words = await RecognizeWordsAsync(enhancedBitmap, HighContrastScaleFactor, cancellationToken);
        return RewardSlotClusterer.ClusterWords(words, bandBitmap.Width);
    }

    public async Task<IReadOnlyList<IReadOnlyList<DetectedRewardSlot>>> RecognizeCandidateRowsAsync(
        Bitmap fullBitmap,
        CancellationToken cancellationToken)
    {
        var words = await RecognizeWordsAsync(fullBitmap, coordinateScale: 1.0, cancellationToken);
        return RewardRowLocator.LocateCandidateRows(words, fullBitmap.Width);
    }

    private async Task<List<OcrWordBox>> RecognizeWordsAsync(
        Bitmap bitmap,
        double coordinateScale,
        CancellationToken cancellationToken)
    {
        if (_engine is null)
        {
            throw new InvalidOperationException("Windows English OCR language pack is not installed.");
        }

        cancellationToken.ThrowIfCancellationRequested();

        using var memoryStream = new MemoryStream();
        bitmap.Save(memoryStream, ImageFormat.Png);
        memoryStream.Position = 0;

        using var randomAccessStream = memoryStream.AsRandomAccessStream();
        var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(randomAccessStream);
        using var softwareBitmap = await decoder.GetSoftwareBitmapAsync(
            BitmapPixelFormat.Bgra8,
            BitmapAlphaMode.Premultiplied);

        cancellationToken.ThrowIfCancellationRequested();

        var ocrResult = await _engine.RecognizeAsync(softwareBitmap);
        return ExtractWordBoxes(ocrResult, coordinateScale);
    }

    private static Bitmap CreateWarmGoldHighContrastBitmap(Bitmap source)
    {
        var targetWidth = source.Width * HighContrastScaleFactor;
        var targetHeight = source.Height * HighContrastScaleFactor;
        var target = new Bitmap(targetWidth, targetHeight);

        try
        {
            using var graphics = Graphics.FromImage(target);
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;

            using var attributes = new ImageAttributes();
            attributes.SetColorMatrix(CreateWarmGoldContrastMatrix());

            graphics.DrawImage(
                source,
                new Rectangle(0, 0, targetWidth, targetHeight),
                0,
                0,
                source.Width,
                source.Height,
                GraphicsUnit.Pixel,
                attributes);

            return target;
        }
        catch
        {
            target.Dispose();
            throw;
        }
    }

    private static ColorMatrix CreateWarmGoldContrastMatrix() =>
        new([
            [-0.7f, -0.7f, -0.7f, 0f, 0f],
            [-0.4f, -0.4f, -0.4f, 0f, 0f],
            [0.5f, 0.5f, 0.5f, 0f, 0f],
            [0f, 0f, 0f, 1f, 0f],
            [0.9f, 0.9f, 0.9f, 0f, 1f]
        ]);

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

    private static List<OcrWordBox> ExtractWordBoxes(OcrResult ocrResult, double coordinateScale)
    {
        var words = new List<OcrWordBox>();
        foreach (var line in ocrResult.Lines)
        {
            foreach (var word in line.Words)
            {
                var rect = word.BoundingRect;
                words.Add(new OcrWordBox(
                    word.Text,
                    rect.X / coordinateScale,
                    rect.Y / coordinateScale,
                    rect.Width / coordinateScale,
                    rect.Height / coordinateScale));
            }
        }

        return words;
    }
}
