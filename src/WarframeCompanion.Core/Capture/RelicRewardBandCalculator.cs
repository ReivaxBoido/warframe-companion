namespace WarframeCompanion.Core.Capture;

public static class RelicRewardBandCalculator
{
    private const double TargetAspectRatio = 16.0 / 9.0;
    private const double BandLeftFraction = 0.16;
    private const double BandWidthFraction = 0.68;
    private const double BandTopFraction = 0.34;
    private const double BandHeightFraction = 0.16;

    public static ScreenRect CalculateBand(ScreenRect monitorBounds)
    {
        if (monitorBounds.Width <= 0 || monitorBounds.Height <= 0)
        {
            return new ScreenRect(monitorBounds.X, monitorBounds.Y, 0, 0);
        }

        var (hudX, hudY, hudWidth, hudHeight) = CalculateCenteredHudBounds(monitorBounds);

        var bandX = (int)Math.Round(hudX + (hudWidth * BandLeftFraction));
        var bandY = (int)Math.Round(hudY + (hudHeight * BandTopFraction));
        var bandWidth = (int)Math.Round(hudWidth * BandWidthFraction);
        var bandHeight = (int)Math.Round(hudHeight * BandHeightFraction);

        return new ScreenRect(bandX, bandY, bandWidth, bandHeight);
    }

    private static (double X, double Y, double Width, double Height) CalculateCenteredHudBounds(
        ScreenRect monitorBounds)
    {
        var aspectRatio = monitorBounds.Width / (double)monitorBounds.Height;
        if (aspectRatio > TargetAspectRatio)
        {
            var hudWidth = monitorBounds.Height * TargetAspectRatio;
            var offsetX = (monitorBounds.Width - hudWidth) / 2.0;
            return (monitorBounds.X + offsetX, monitorBounds.Y, hudWidth, monitorBounds.Height);
        }

        if (aspectRatio < TargetAspectRatio)
        {
            var hudHeight = monitorBounds.Width / TargetAspectRatio;
            var offsetY = (monitorBounds.Height - hudHeight) / 2.0;
            return (monitorBounds.X, monitorBounds.Y + offsetY, monitorBounds.Width, hudHeight);
        }

        return (monitorBounds.X, monitorBounds.Y, monitorBounds.Width, monitorBounds.Height);
    }
}
