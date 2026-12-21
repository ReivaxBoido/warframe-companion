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
    private const int MinClientWidth = 640;
    private const int MinClientHeight = 360;

    public BandCapture CaptureRewardBand()
    {
        var targetBounds = ResolveTargetBounds();
        var band = RelicRewardBandCalculator.CalculateBand(targetBounds);
        return CaptureRegion(band);
    }

    public BandCapture CaptureFullTarget()
    {
        var targetBounds = ResolveTargetBounds();
        return CaptureRegion(targetBounds);
    }

    private static BandCapture CaptureRegion(ScreenRect region)
    {
        var bitmap = new Bitmap(region.Width, region.Height);
        try
        {
            using var graphics = Graphics.FromImage(bitmap);
            graphics.CopyFromScreen(region.X, region.Y, 0, 0, new Size(region.Width, region.Height), CopyPixelOperation.SourceCopy);
            return new BandCapture(bitmap, region);
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    private static ScreenRect ResolveTargetBounds()
    {
        var foregroundHandle = GetForegroundWindow();
        if (foregroundHandle != IntPtr.Zero)
        {
            var screen = Screen.FromHandle(foregroundHandle);
            if (TryGetClientBounds(foregroundHandle, out var clientBounds))
            {
                var intersected = Rectangle.Intersect(
                    new Rectangle(clientBounds.X, clientBounds.Y, clientBounds.Width, clientBounds.Height),
                    screen.Bounds);

                if (intersected.Width >= MinClientWidth && intersected.Height >= MinClientHeight)
                {
                    return new ScreenRect(intersected.X, intersected.Y, intersected.Width, intersected.Height);
                }
            }

            return new ScreenRect(screen.Bounds.X, screen.Bounds.Y, screen.Bounds.Width, screen.Bounds.Height);
        }

        var primary = Screen.PrimaryScreen ?? Screen.AllScreens[0];
        return new ScreenRect(primary.Bounds.X, primary.Bounds.Y, primary.Bounds.Width, primary.Bounds.Height);
    }

    private static bool TryGetClientBounds(IntPtr windowHandle, out ScreenRect clientBounds)
    {
        clientBounds = default;
        if (!GetClientRect(windowHandle, out var clientRect))
        {
            return false;
        }

        var width = clientRect.Right - clientRect.Left;
        var height = clientRect.Bottom - clientRect.Top;
        if (width < MinClientWidth || height < MinClientHeight)
        {
            return false;
        }

        var origin = new NativePoint(clientRect.Left, clientRect.Top);
        if (!ClientToScreen(windowHandle, ref origin))
        {
            return false;
        }

        clientBounds = new ScreenRect(origin.X, origin.Y, width, height);
        return true;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;

        public NativePoint(int x, int y)
        {
            X = x;
            Y = y;
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr hWnd, out NativeRect lpRect);

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(IntPtr hWnd, ref NativePoint lpPoint);
}
