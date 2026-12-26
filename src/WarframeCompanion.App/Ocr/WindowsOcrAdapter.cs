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

    public async Task<IReadOnlyList<OcrWordBox>> RecognizeWordsAsync(
        Bitmap bitmap,
        CancellationToken cancellationToken)
    {
        return await RecognizeWordsCoreAsync(bitmap, coordinateScale: 1.0, cancellationToken);
    }

    public async Task<IReadOnlyList<DetectedRewardSlot>> RecognizeRewardSlotsAsync(
        Bitmap bandBitmap,
        CancellationToken cancellationToken)
    {
        var words = await RecognizeWordsCoreAsync(bandBitmap, coordinateScale: 1.0, cancellationToken);
        return RewardSlotClusterer.ClusterWords(words, bandBitmap.Width);
    }

    public async Task<IReadOnlyList<DetectedRewardSlot>> RecognizeRewardSlotsHighContrastAsync(
        Bitmap bandBitmap,
        CancellationToken cancellationToken)
    {
        using var enhancedBitmap = CreateContrastBitmap(bandBitmap, CreateWarmGoldContrastMatrix());
        var words = await RecognizeWordsCoreAsync(enhancedBitmap, HighContrastScaleFactor, cancellationToken);
        return RewardSlotClusterer.ClusterWords(words, bandBitmap.Width);
    }

    public async Task<IReadOnlyList<string>> RecognizeSlotTextHighContrastCandidatesAsync(
        Bitmap cropBitmap,
        CancellationToken cancellationToken)
    {
        var candidates = new List<string>(3);
        ColorMatrix[] matrices =
        [
            CreateWarmGoldContrastMatrix(),
            CreateChromaGoldContrastMatrix(),
            CreateGoldBoostContrastMatrix()
        ];

        foreach (var matrix in matrices)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var enhancedBitmap = CreateContrastBitmap(cropBitmap, matrix);
            var words = await RecognizeWordsCoreAsync(enhancedBitmap, HighContrastScaleFactor, cancellationToken);
            var joined = string.Join(' ', words.Select(word => word.Text.Trim()).Where(text => text.Length > 0));
            if (joined.Length > 0)
            {
                candidates.Add(joined);
            }
        }

        return candidates;
    }

    public async Task<IReadOnlyList<IReadOnlyList<DetectedRewardSlot>>> RecognizeCandidateRowsAsync(
        Bitmap fullBitmap,
        CancellationToken cancellationToken)
    {
        var words = await RecognizeWordsCoreAsync(fullBitmap, coordinateScale: 1.0, cancellationToken);
        return RewardRowLocator.LocateCandidateRows(words, fullBitmap.Width);
    }

    private async Task<List<OcrWordBox>> RecognizeWordsCoreAsync(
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

    private static Bitmap CreateContrastBitmap(Bitmap source, ColorMatrix matrix)
    {
        var targetWidth = source.Width * HighContrastScaleFactor;
        var targetHeight = source.Height * HighContrastScaleFactor;
        var target = new Bitmap(targetWidth, targetHeight);

        try
        {
            using var graphics = Graphics.FromImage(target);
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;

            using var attributes = new ImageAttributes();
            attributes.SetColorMatrix(matrix);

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

    private static ColorMatrix CreateChromaGoldContrastMatrix() =>
        new([
            [-2.2f, -2.2f, -2.2f, 0f, 0f],
            [-0.4f, -0.4f, -0.4f, 0f, 0f],
            [2.6f, 2.6f, 2.6f, 0f, 0f],
            [0f, 0f, 0f, 1f, 0f],
            [0.95f, 0.95f, 0.95f, 0f, 1f]
        ]);

    private static ColorMatrix CreateGoldBoostContrastMatrix() =>
        new([
            [1.8f, 1.8f, 1.8f, 0f, 0f],
            [1.4f, 1.4f, 1.4f, 0f, 0f],
            [-2.2f, -2.2f, -2.2f, 0f, 0f],
            [0f, 0f, 0f, 1f, 0f],
            [-0.35f, -0.35f, -0.35f, 0f, 1f]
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
