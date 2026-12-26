using System.Drawing.Drawing2D;
using System.Drawing.Text;
using WarframeCompanion.Core.Capture;
using WarframeCompanion.Core.Models;

namespace WarframeCompanion.App.Ui;

internal sealed record OverlayBadge(
    ScreenRect AnchorBounds,
    string Text,
    Color TextColor,
    string? SecondaryText = null,
    Color? SecondaryTextColor = null);

internal sealed class OverlayForm : Form
{
    private const int WsExLayered = 0x00080000;
    private const int WsExTransparent = 0x00000020;
    private const int WsExTopMost = 0x00000008;
    private const int WsExNoActivate = 0x08000000;
    private const int WsExToolWindow = 0x00000080;
    private const int WmNcHitTest = 0x0084;
    private const int HtTransparent = -1;
    private const int TopHeadroomPixels = 72;

    private const string PriceSeparator = " | ";

    private static readonly Color TransparentSentinel = Color.FromArgb(1, 0, 1);
    private static readonly Color PillBackground = Color.FromArgb(24, 28, 36);
    private static readonly Color PillBorder = Color.FromArgb(120, 150, 190);
    private static readonly Color LowestPriceColor = Color.White;
    private static readonly Color LowerQuartilePriceColor = Color.FromArgb(248, 222, 126);
    private static readonly Color SeparatorColor = Color.FromArgb(150, 162, 180);
    private static readonly Font BadgeFont = new("Segoe UI", 12f, FontStyle.Bold, GraphicsUnit.Point);
    private static readonly Font NoticeFont = new("Segoe UI", 11f, FontStyle.Bold, GraphicsUnit.Point);

    private readonly System.Windows.Forms.Timer _hideTimer;
    private OverlayBadge[] _badges = [];
    private string? _noticeText;

    public OverlayForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = TransparentSentinel;
        TransparencyKey = TransparentSentinel;
        DoubleBuffered = true;

        _hideTimer = new System.Windows.Forms.Timer();
        _hideTimer.Tick += (_, _) => HideOverlay();
    }

    public event EventHandler? OverlayHidden;

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WsExLayered | WsExTransparent | WsExTopMost | WsExNoActivate | WsExToolWindow;
            return cp;
        }
    }

    public void ShowLoading(ScreenRect bandBounds, IReadOnlyList<DetectedRewardSlot> slots, int timeoutSeconds)
    {
        _noticeText = null;
        _badges = slots
            .Select(slot => new OverlayBadge(slot.RelativeBounds, "...", Color.FromArgb(220, 226, 236)))
            .ToArray();

        ShowAtBand(bandBounds, timeoutSeconds);
    }

    public void UpdateResults(
        ScreenRect bandBounds,
        IReadOnlyList<DetectedRewardSlot> slots,
        IReadOnlyList<RelicSlotResult> results,
        int timeoutSeconds)
    {
        _noticeText = null;
        var count = Math.Min(slots.Count, results.Count);
        var badges = new OverlayBadge[count];

        for (var index = 0; index < count; index++)
        {
            badges[index] = CreateBadge(slots[index].RelativeBounds, results[index]);
        }

        _badges = badges;
        ShowAtBand(bandBounds, timeoutSeconds);
    }

    public void UpdateSingleBadge(int index, RelicSlotResult result, int timeoutSeconds)
    {
        if (index < 0 || index >= _badges.Length)
        {
            return;
        }

        _badges[index] = CreateBadge(_badges[index].AnchorBounds, result);

        Invalidate();
        RestartHideTimer(timeoutSeconds);
    }

    private static OverlayBadge CreateBadge(ScreenRect anchorBounds, RelicSlotResult result)
    {
        if (result.Status == SlotDisplayStatus.Priced &&
            result.LowestPlatinum is not null &&
            result.LowerQuartilePlatinum is not null)
        {
            return new OverlayBadge(
                anchorBounds,
                $"{result.LowestPlatinum.Value}p",
                LowestPriceColor,
                $"{result.LowerQuartilePlatinum.Value}p",
                LowerQuartilePriceColor);
        }

        return new OverlayBadge(anchorBounds, result.DisplayLabel, GetStatusColor(result.Status));
    }

    public void ShowNotice(ScreenRect bandBounds, string message, int timeoutSeconds)
    {
        _badges = [];
        _noticeText = message;
        ShowAtBand(bandBounds, Math.Min(timeoutSeconds, 4));
    }

    public void HideOverlay()
    {
        _hideTimer.Stop();
        var wasVisible = Visible;
        Hide();
        if (wasVisible)
        {
            OverlayHidden?.Invoke(this, EventArgs.Empty);
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmNcHitTest)
        {
            m.Result = new IntPtr(HtTransparent);
            return;
        }

        base.WndProc(ref m);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var graphics = e.Graphics;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        graphics.Clear(TransparentSentinel);

        if (!string.IsNullOrWhiteSpace(_noticeText))
        {
            DrawCenteredNotice(graphics, _noticeText);
            return;
        }

        foreach (var badge in _badges)
        {
            DrawBadge(graphics, badge);
        }
    }

    private void ShowAtBand(ScreenRect bandBounds, int timeoutSeconds)
    {
        Bounds = new Rectangle(
            bandBounds.X,
            bandBounds.Y - TopHeadroomPixels,
            bandBounds.Width,
            bandBounds.Height + TopHeadroomPixels);

        if (!Visible)
        {
            Show();
        }

        Invalidate();
        RestartHideTimer(timeoutSeconds);
    }

    private void RestartHideTimer(int timeoutSeconds)
    {
        _hideTimer.Stop();
        _hideTimer.Interval = Math.Max(1, timeoutSeconds) * 1000;
        _hideTimer.Start();
    }

    private void DrawBadge(Graphics graphics, OverlayBadge badge)
    {
        if (badge.SecondaryText is null || badge.SecondaryTextColor is null)
        {
            var textSize = graphics.MeasureString(badge.Text, BadgeFont);
            var pillWidth = (int)Math.Ceiling(textSize.Width) + 22;
            var pillHeight = (int)Math.Ceiling(textSize.Height) + 10;

            var centerX = badge.AnchorBounds.X + (badge.AnchorBounds.Width / 2);
            var pillX = Math.Clamp(centerX - (pillWidth / 2), 4, Math.Max(4, Width - pillWidth - 4));
            var pillY = Math.Max(4, TopHeadroomPixels + badge.AnchorBounds.Y - pillHeight - 10);

            DrawPill(graphics, new Rectangle(pillX, pillY, pillWidth, pillHeight), badge.Text, BadgeFont, badge.TextColor);
            return;
        }

        DrawDualSegmentBadge(
            graphics,
            badge.AnchorBounds,
            badge.Text,
            badge.TextColor,
            badge.SecondaryText,
            badge.SecondaryTextColor.Value);
    }

    private void DrawDualSegmentBadge(
        Graphics graphics,
        ScreenRect anchorBounds,
        string leftText,
        Color leftColor,
        string rightText,
        Color rightColor)
    {
        using var format = new StringFormat(StringFormat.GenericTypographic)
        {
            FormatFlags = StringFormatFlags.MeasureTrailingSpaces
        };

        var leftSize = graphics.MeasureString(leftText, BadgeFont, PointF.Empty, format);
        var separatorSize = graphics.MeasureString(PriceSeparator, BadgeFont, PointF.Empty, format);
        var rightSize = graphics.MeasureString(rightText, BadgeFont, PointF.Empty, format);

        var contentWidth = leftSize.Width + separatorSize.Width + rightSize.Width;
        var contentHeight = Math.Max(leftSize.Height, Math.Max(separatorSize.Height, rightSize.Height));
        var pillWidth = (int)Math.Ceiling(contentWidth) + 22;
        var pillHeight = (int)Math.Ceiling(contentHeight) + 10;

        var centerX = anchorBounds.X + (anchorBounds.Width / 2);
        var pillX = Math.Clamp(centerX - (pillWidth / 2), 4, Math.Max(4, Width - pillWidth - 4));
        var pillY = Math.Max(4, TopHeadroomPixels + anchorBounds.Y - pillHeight - 10);
        var pillRect = new Rectangle(pillX, pillY, pillWidth, pillHeight);

        DrawPillShell(graphics, pillRect);

        var drawX = pillRect.X + ((pillRect.Width - contentWidth) / 2f);
        var drawY = pillRect.Y + ((pillRect.Height - contentHeight) / 2f);

        using var leftBrush = new SolidBrush(leftColor);
        using var separatorBrush = new SolidBrush(SeparatorColor);
        using var rightBrush = new SolidBrush(rightColor);

        graphics.DrawString(leftText, BadgeFont, leftBrush, new PointF(drawX, drawY), format);
        drawX += leftSize.Width;
        graphics.DrawString(PriceSeparator, BadgeFont, separatorBrush, new PointF(drawX, drawY), format);
        drawX += separatorSize.Width;
        graphics.DrawString(rightText, BadgeFont, rightBrush, new PointF(drawX, drawY), format);
    }

    private void DrawCenteredNotice(Graphics graphics, string message)
    {
        var textSize = graphics.MeasureString(message, NoticeFont);
        var pillWidth = (int)Math.Ceiling(textSize.Width) + 28;
        var pillHeight = (int)Math.Ceiling(textSize.Height) + 12;
        var pillX = Math.Max(4, (Width - pillWidth) / 2);
        var pillY = Math.Max(4, TopHeadroomPixels - pillHeight);

        DrawPill(graphics, new Rectangle(pillX, pillY, pillWidth, pillHeight), message, NoticeFont, Color.FromArgb(245, 224, 150));
    }

    private static void DrawPill(Graphics graphics, Rectangle rect, string text, Font font, Color textColor)
    {
        DrawPillShell(graphics, rect);
        using var textBrush = new SolidBrush(textColor);
        using var format = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center
        };

        graphics.DrawString(text, font, textBrush, rect, format);
    }

    private static void DrawPillShell(Graphics graphics, Rectangle rect)
    {
        using var path = CreateRoundedRectanglePath(rect, 10);
        using var fillBrush = new SolidBrush(PillBackground);
        using var borderPen = new Pen(PillBorder, 1.5f);

        graphics.FillPath(fillBrush, path);
        graphics.DrawPath(borderPen, path);
    }

    private static GraphicsPath CreateRoundedRectanglePath(Rectangle bounds, int radius)
    {
        var diameter = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(bounds.X, bounds.Y, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Y, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static Color GetStatusColor(SlotDisplayStatus status) =>
        status switch
        {
            SlotDisplayStatus.Priced => Color.FromArgb(248, 222, 126),
            SlotDisplayStatus.Untradeable => Color.FromArgb(148, 204, 255),
            SlotDisplayStatus.Unmatched => Color.FromArgb(200, 205, 214),
            SlotDisplayStatus.NoSellers => Color.FromArgb(182, 188, 198),
            _ => Color.FromArgb(255, 130, 130)
        };

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _hideTimer.Dispose();
        }

        base.Dispose(disposing);
    }
}
