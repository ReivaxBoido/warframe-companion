using System.Runtime.InteropServices;
using WarframeCompanion.App.Capture;
using WarframeCompanion.App.Hotkey;
using WarframeCompanion.App.Ocr;
using WarframeCompanion.Core.Capture;
using WarframeCompanion.Core.Config;
using WarframeCompanion.Core.Matching;
using WarframeCompanion.Core.Models;
using WarframeCompanion.Core.Services;

namespace WarframeCompanion.App.Ui;

internal sealed class TrayApplicationContext : ApplicationContext
{
    private const string AppTitle = "Warframe Relic Overlay";

    private readonly ConfigStore _configStore;
    private readonly RelicPriceLookupService _lookupService;
    private readonly ScreenCaptureService _captureService;
    private readonly WindowsOcrAdapter _ocrAdapter;
    private readonly GlobalHotkeyManager _hotkeyManager;
    private readonly OverlayForm _overlayForm;
    private readonly NotifyIcon _notifyIcon;
    private readonly Icon _trayIcon;
    private AppConfig _config;
    private CancellationTokenSource? _activeLookupCts;
    private bool _disposed;

    public TrayApplicationContext(
        AppConfig initialConfig,
        ConfigStore configStore,
        RelicPriceLookupService lookupService,
        ScreenCaptureService captureService,
        WindowsOcrAdapter ocrAdapter,
        GlobalHotkeyManager hotkeyManager,
        OverlayForm overlayForm)
    {
        _config = initialConfig.Normalize();
        _configStore = configStore;
        _lookupService = lookupService;
        _captureService = captureService;
        _ocrAdapter = ocrAdapter;
        _hotkeyManager = hotkeyManager;
        _overlayForm = overlayForm;
        _trayIcon = CreateTrayIcon();

        _notifyIcon = new NotifyIcon
        {
            Icon = _trayIcon,
            Text = AppTitle,
            Visible = true,
            ContextMenuStrip = BuildContextMenu()
        };

        _hotkeyManager.LookupHotkeyPressed += HandleLookupHotkeyPressed;
        _hotkeyManager.DismissHotkeyPressed += HandleDismissRequested;
        _overlayForm.OverlayHidden += HandleOverlayHidden;

        RegisterConfiguredHotkey(notifySuccess: true);
        if (!_ocrAdapter.IsAvailable)
        {
            ShowWarning("English OCR pack not found. Install English language OCR in Windows Settings.");
        }
    }

    private ContextMenuStrip BuildContextMenu()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Settings", null, HandleSettingsClicked);
        menu.Items.Add("Clear Cache", null, HandleClearCacheClicked);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitThread());
        return menu;
    }

    private async void HandleLookupHotkeyPressed(object? sender, EventArgs e)
    {
        if (_overlayForm.Visible)
        {
            DismissActiveLookup();
            return;
        }

        if (!_ocrAdapter.IsAvailable)
        {
            ShowWarning("Windows English OCR pack is missing. Install it in Windows Settings.");
            return;
        }

        CancelActiveLookup();
        using var cts = new CancellationTokenSource();
        _activeLookupCts = cts;

        try
        {
            using var fullCapture = _captureService.CaptureFullTarget();
            var fullWords = await _ocrAdapter.RecognizeWordsAsync(fullCapture.Image, cts.Token);
            if (cts.IsCancellationRequested)
            {
                return;
            }

            var plan = await _lookupService.PlanScreenLookupAsync(fullWords, fullCapture.BandBounds.Width, cts.Token);
            if (cts.IsCancellationRequested)
            {
                return;
            }

            if (plan is { Mode: ScreenLayoutMode.InventoryGrid })
            {
                await RunInventoryGridLookupAsync(fullCapture, plan.Slots, cts.Token);
                return;
            }

            await RunRelicRewardLookupAsync(fullCapture, plan, cts.Token);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _overlayForm.HideOverlay();
            ShowWarning($"Lookup failed: {ex.Message}");
        }
        finally
        {
            if (ReferenceEquals(_activeLookupCts, cts))
            {
                _activeLookupCts = null;
            }
        }
    }

    private async Task RunInventoryGridLookupAsync(
        BandCapture fullCapture,
        IReadOnlyList<DetectedRewardSlot> initialSlots,
        CancellationToken cancellationToken)
    {
        _hotkeyManager.SetDismissHotkeyEnabled(true);
        var rescuedSlots = await RescueUnmatchedSlotsAsync(fullCapture.Image, initialSlots, cancellationToken);
        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        var displayBand = ComputeScreenRowBand(fullCapture.BandBounds, rescuedSlots);
        var rebasedSlots = RebaseSlots(fullCapture.BandBounds, displayBand, rescuedSlots);
        _overlayForm.ShowLoading(displayBand, rebasedSlots, _config.OverlayTimeoutSeconds);

        var texts = rebasedSlots.Select(slot => (string?)slot.RawOcrText).ToArray();
        var results = await _lookupService.LookupSlotsAsync(
            texts,
            _config.Platform,
            result => UpdateBadgeOnUiThread(result, cancellationToken),
            cancellationToken,
            _config.Crossplay);

        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        _overlayForm.UpdateResults(displayBand, rebasedSlots, results, _config.OverlayTimeoutSeconds);
    }

    private async Task RunRelicRewardLookupAsync(
        BandCapture fullCapture,
        ScreenSlotPlan? plan,
        CancellationToken cancellationToken)
    {
        var rewardBand = ClampToViewport(
            RelicRewardBandCalculator.CalculateBand(fullCapture.BandBounds),
            fullCapture.BandBounds);
        var displayBand = rewardBand;
        IReadOnlyList<DetectedRewardSlot> slots = [];
        IReadOnlyList<RelicSlotResult> results = [];

        var cropRect = new Rectangle(
            rewardBand.X - fullCapture.BandBounds.X,
            rewardBand.Y - fullCapture.BandBounds.Y,
            rewardBand.Width,
            rewardBand.Height);

        if (cropRect.Width > 0 && cropRect.Height > 0)
        {
            using var bandBitmap = fullCapture.Image.Clone(cropRect, fullCapture.Image.PixelFormat);
            slots = await _ocrAdapter.RecognizeRewardSlotsAsync(bandBitmap, cancellationToken);
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            _hotkeyManager.SetDismissHotkeyEnabled(true);

            if (slots.Count > 0)
            {
                _overlayForm.ShowLoading(displayBand, slots, _config.OverlayTimeoutSeconds);
                results = await LookupSlotListAsync(slots, cancellationToken);
            }

            if (NeedsHighContrastRetry(slots, results) && !cancellationToken.IsCancellationRequested)
            {
                var retrySlots = await _ocrAdapter.RecognizeRewardSlotsHighContrastAsync(bandBitmap, cancellationToken);
                if (retrySlots.Count > 0 && !cancellationToken.IsCancellationRequested)
                {
                    var retryResults = await LookupSlotListAsync(retrySlots, cancellationToken);
                    if (CountResolvedSlots(retryResults) > CountResolvedSlots(results))
                    {
                        slots = retrySlots;
                        results = retryResults;
                    }
                }
            }
        }
        else
        {
            _hotkeyManager.SetDismissHotkeyEnabled(true);
        }

        if (CountResolvedSlots(results) == 0 &&
            !cancellationToken.IsCancellationRequested &&
            plan is { Mode: ScreenLayoutMode.RelicReward })
        {
            var fallbackResult = await TryResolvePlannedRelicRowAsync(fullCapture, plan.Slots, cancellationToken);
            if (fallbackResult is not null)
            {
                displayBand = fallbackResult.Value.Band;
                slots = fallbackResult.Value.Slots;
                results = fallbackResult.Value.Results;
            }
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        if (slots.Count == 0)
        {
            _overlayForm.ShowNotice(displayBand, "No rewards detected", _config.OverlayTimeoutSeconds);
            return;
        }

        _overlayForm.UpdateResults(displayBand, slots, results, _config.OverlayTimeoutSeconds);
    }

    private async Task<IReadOnlyList<DetectedRewardSlot>> RescueUnmatchedSlotsAsync(
        Bitmap fullImage,
        IReadOnlyList<DetectedRewardSlot> slots,
        CancellationToken cancellationToken)
    {
        var rescued = new DetectedRewardSlot[slots.Count];

        for (var index = 0; index < slots.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var slot = slots[index];
            var initialMatch = await _lookupService.MatchTextAsync(slot.RawOcrText, cancellationToken);
            if (initialMatch.Status is MatchStatus.Matched or MatchStatus.Untradeable)
            {
                rescued[index] = slot;
                continue;
            }

            var bestText = await TryRescueSingleSlotTextAsync(fullImage, slot.RelativeBounds, cancellationToken);
            rescued[index] = bestText is null
                ? slot
                : new DetectedRewardSlot(slot.SlotIndex, bestText, slot.RelativeBounds);
        }

        return rescued;
    }

    private async Task<string?> TryRescueSingleSlotTextAsync(
        Bitmap fullImage,
        ScreenRect slotRect,
        CancellationToken cancellationToken)
    {
        var padX = Math.Clamp(slotRect.Width / 2, 50, 90);
        var padTop = Math.Clamp(slotRect.Height * 2, 48, 90);
        var padBottom = Math.Clamp(slotRect.Height / 4, 14, 30);

        var left = Math.Max(0, slotRect.X - padX);
        var top = Math.Max(0, slotRect.Y - padTop);
        var right = Math.Min(fullImage.Width, slotRect.X + slotRect.Width + padX);
        var bottom = Math.Min(fullImage.Height, slotRect.Y + slotRect.Height + padBottom);
        var width = right - left;
        var height = bottom - top;

        if (width <= 0 || height <= 0)
        {
            return null;
        }

        using var slotBitmap = fullImage.Clone(new Rectangle(left, top, width, height), fullImage.PixelFormat);
        var candidates = await _ocrAdapter.RecognizeSlotTextHighContrastCandidatesAsync(slotBitmap, cancellationToken);

        string? bestCandidate = null;
        var bestConfidence = -1.0;

        foreach (var candidate in candidates)
        {
            var match = await _lookupService.MatchTextAsync(candidate, cancellationToken);
            if (match.Status is MatchStatus.Matched or MatchStatus.Untradeable &&
                match.Confidence > bestConfidence)
            {
                bestCandidate = candidate;
                bestConfidence = match.Confidence;
            }
        }

        return bestCandidate;
    }

    private void UpdateBadgeOnUiThread(RelicSlotResult result, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested || _overlayForm.IsDisposed || !_overlayForm.IsHandleCreated)
        {
            return;
        }

        try
        {
            _overlayForm.BeginInvoke(() =>
            {
                if (cancellationToken.IsCancellationRequested || _overlayForm.IsDisposed || !_overlayForm.Visible)
                {
                    return;
                }

                _overlayForm.UpdateSingleBadge(result.SlotIndex, result, _config.OverlayTimeoutSeconds);
            });
        }
        catch (InvalidOperationException)
        {
        }
    }

    private async Task<(ScreenRect Band, IReadOnlyList<DetectedRewardSlot> Slots, IReadOnlyList<RelicSlotResult> Results)?>
        TryResolvePlannedRelicRowAsync(
            BandCapture fullCapture,
            IReadOnlyList<DetectedRewardSlot> winningSlots,
            CancellationToken cancellationToken)
    {
        var rowBand = ComputeScreenRowBand(fullCapture.BandBounds, winningSlots);
        var rebasedSlots = RebaseSlots(fullCapture.BandBounds, rowBand, winningSlots);
        var results = await LookupSlotListAsync(rebasedSlots, cancellationToken);

        if (CountResolvedSlots(results) == 0)
        {
            return null;
        }

        if (NeedsHighContrastRetry(rebasedSlots, results) && !cancellationToken.IsCancellationRequested)
        {
            var cropRect = new Rectangle(
                rowBand.X - fullCapture.BandBounds.X,
                rowBand.Y - fullCapture.BandBounds.Y,
                rowBand.Width,
                rowBand.Height);

            if (cropRect.Width > 0 && cropRect.Height > 0)
            {
                using var rowBitmap = fullCapture.Image.Clone(cropRect, fullCapture.Image.PixelFormat);
                var retrySlots = await _ocrAdapter.RecognizeRewardSlotsHighContrastAsync(rowBitmap, cancellationToken);
                if (retrySlots.Count > 0 && !cancellationToken.IsCancellationRequested)
                {
                    var retryResults = await LookupSlotListAsync(retrySlots, cancellationToken);
                    if (CountResolvedSlots(retryResults) > CountResolvedSlots(results))
                    {
                        rebasedSlots = retrySlots;
                        results = retryResults;
                    }
                }
            }
        }

        return (rowBand, rebasedSlots, results);
    }

    private static ScreenRect ClampToViewport(ScreenRect band, ScreenRect viewport)
    {
        var left = Math.Max(viewport.X, band.X);
        var top = Math.Max(viewport.Y, band.Y);
        var right = Math.Min(viewport.X + viewport.Width, band.X + band.Width);
        var bottom = Math.Min(viewport.Y + viewport.Height, band.Y + band.Height);

        return new ScreenRect(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
    }

    private static ScreenRect ComputeScreenRowBand(ScreenRect viewport, IReadOnlyList<DetectedRewardSlot> slots)
    {
        const int verticalPadding = 8;
        var minTop = slots.Min(slot => slot.RelativeBounds.Y);
        var maxBottom = slots.Max(slot => slot.RelativeBounds.Y + slot.RelativeBounds.Height);
        var bandTop = Math.Max(0, minTop - verticalPadding);
        var bandBottom = Math.Min(viewport.Height, maxBottom + verticalPadding);

        return new ScreenRect(
            viewport.X,
            viewport.Y + bandTop,
            viewport.Width,
            Math.Max(1, bandBottom - bandTop));
    }

    private static IReadOnlyList<DetectedRewardSlot> RebaseSlots(
        ScreenRect viewport,
        ScreenRect rowBand,
        IReadOnlyList<DetectedRewardSlot> slots)
    {
        var offsetX = rowBand.X - viewport.X;
        var offsetY = rowBand.Y - viewport.Y;

        return slots
            .Select(slot => new DetectedRewardSlot(
                slot.SlotIndex,
                slot.RawOcrText,
                new ScreenRect(
                    slot.RelativeBounds.X - offsetX,
                    slot.RelativeBounds.Y - offsetY,
                    slot.RelativeBounds.Width,
                    slot.RelativeBounds.Height)))
            .ToArray();
    }

    private Task<IReadOnlyList<RelicSlotResult>> LookupSlotListAsync(
        IReadOnlyList<DetectedRewardSlot> slots,
        CancellationToken cancellationToken)
    {
        var texts = slots.Select(slot => (string?)slot.RawOcrText).ToArray();
        return _lookupService.LookupSlotsAsync(texts, _config.Platform, cancellationToken, _config.Crossplay);
    }

    private static bool NeedsHighContrastRetry(
        IReadOnlyList<DetectedRewardSlot> slots,
        IReadOnlyList<RelicSlotResult> results) =>
        slots.Count == 0 || results.Any(result => result.Status == SlotDisplayStatus.Unmatched);

    private static int CountResolvedSlots(IReadOnlyList<RelicSlotResult> results) =>
        results.Count(result =>
            result.Status is SlotDisplayStatus.Priced or SlotDisplayStatus.Untradeable or SlotDisplayStatus.NoSellers);

    private void HandleDismissRequested(object? sender, EventArgs e)
    {
        DismissActiveLookup();
    }

    private void HandleOverlayHidden(object? sender, EventArgs e)
    {
        _hotkeyManager.SetDismissHotkeyEnabled(false);
    }

    private async void HandleSettingsClicked(object? sender, EventArgs e)
    {
        using var dialog = new SettingsDialog(_config);
        if (dialog.ShowDialog() != DialogResult.OK)
        {
            return;
        }

        _config = dialog.UpdatedConfig;
        try
        {
            await _configStore.SaveAsync(_config);
        }
        catch (Exception ex)
        {
            ShowWarning($"Could not save settings: {ex.Message}");
        }

        RegisterConfiguredHotkey(notifySuccess: true);
    }

    private async void HandleClearCacheClicked(object? sender, EventArgs e)
    {
        try
        {
            await _lookupService.ClearAllCachesAsync();
            ShowInfo("Caches cleared. Next lookup will refresh prices and item catalog.");
        }
        catch (Exception ex)
        {
            ShowWarning($"Failed to clear cache: {ex.Message}");
        }
    }

    private void RegisterConfiguredHotkey(bool notifySuccess)
    {
        if (!HotkeyParser.TryParse(_config.Hotkey, out var spec) || spec is null)
        {
            HotkeyParser.TryParse(AppConfig.DefaultHotkey, out spec);
        }

        if (spec is null || !_hotkeyManager.TryRegisterLookupHotkey(spec))
        {
            ShowWarning($"Could not register hotkey '{_config.Hotkey}'. It may be in use by another app.");
            return;
        }

        if (notifySuccess)
        {
            ShowInfo($"Ready. Press {HotkeyParser.Format(spec)} on a relic reward or Prime parts inventory screen.");
        }
    }

    private void DismissActiveLookup()
    {
        CancelActiveLookup();
        _overlayForm.HideOverlay();
    }

    private void CancelActiveLookup()
    {
        var current = Interlocked.Exchange(ref _activeLookupCts, null);
        current?.Cancel();
    }

    private void ShowInfo(string message)
    {
        _notifyIcon.ShowBalloonTip(3000, AppTitle, message, ToolTipIcon.Info);
    }

    private void ShowWarning(string message)
    {
        _notifyIcon.ShowBalloonTip(4000, AppTitle, message, ToolTipIcon.Warning);
    }

    private static Icon CreateTrayIcon()
    {
        using var bitmap = new Bitmap(16, 16);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.Clear(Color.Transparent);
            using var outerBrush = new SolidBrush(Color.FromArgb(248, 222, 126));
            using var innerBrush = new SolidBrush(Color.FromArgb(24, 28, 36));
            graphics.FillEllipse(outerBrush, 1, 1, 14, 14);
            graphics.FillEllipse(innerBrush, 5, 5, 6, 6);
        }

        var iconHandle = bitmap.GetHicon();
        try
        {
            using var tempIcon = Icon.FromHandle(iconHandle);
            return (Icon)tempIcon.Clone();
        }
        finally
        {
            DestroyIcon(iconHandle);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            CancelActiveLookup();
            _hotkeyManager.LookupHotkeyPressed -= HandleLookupHotkeyPressed;
            _hotkeyManager.DismissHotkeyPressed -= HandleDismissRequested;
            _overlayForm.OverlayHidden -= HandleOverlayHidden;
            _notifyIcon.Visible = false;
            _notifyIcon.ContextMenuStrip?.Dispose();
            _notifyIcon.Dispose();
            _trayIcon.Dispose();
            _overlayForm.Dispose();
            _hotkeyManager.Dispose();
        }

        base.Dispose(disposing);
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
