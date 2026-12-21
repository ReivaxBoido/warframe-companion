using System.Runtime.InteropServices;
using WarframeCompanion.Core.Capture;

namespace WarframeCompanion.App.Capture;

internal sealed record BandCapture(Bitmap Image, ScreenRect BandBounds) : IDisposable
{
    public void Dispose()
    {
        Image.Dispose();
    }
}

internal sealed class ScreenCaptureService
{
    public BandCapture CaptureRewardBand()
    {
        var screen = ResolveTargetScreen();
        var bounds = screen.Bounds;
        var monitorRect = new ScreenRect(bounds.X, bounds.Y, bounds.Width, bounds.Height);
        var band = RelicRewardBandCalculator.CalculateBand(monitorRect);

        var bitmap = new Bitmap(band.Width, band.Height);
        try
        {
            using var graphics = Graphics.FromImage(bitmap);
            graphics.CopyFromScreen(band.X, band.Y, 0, 0, new Size(band.Width, band.Height), CopyPixelOperation.SourceCopy);
            return new BandCapture(bitmap, band);
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    private static Screen ResolveTargetScreen()
    {
        var foregroundHandle = GetForegroundWindow();
        if (foregroundHandle != IntPtr.Zero)
        {
            return Screen.FromHandle(foregroundHandle);
        }

        return Screen.PrimaryScreen ?? Screen.AllScreens[0];
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
}
