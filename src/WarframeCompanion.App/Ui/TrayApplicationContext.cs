using System.Runtime.InteropServices;
using WarframeCompanion.App.Capture;
using WarframeCompanion.App.Hotkey;
using WarframeCompanion.App.Ocr;
using WarframeCompanion.Core.Capture;
using WarframeCompanion.Core.Config;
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
            using var capture = _captureService.CaptureRewardBand();
            var displayBand = capture.BandBounds;
            var slots = await _ocrAdapter.RecognizeRewardSlotsAsync(capture.Image, cts.Token);
            if (cts.IsCancellationRequested)
            {
                return;
            }

            _hotkeyManager.SetDismissHotkeyEnabled(true);
            IReadOnlyList<RelicSlotResult> results = [];

            if (slots.Count > 0)
            {
                _overlayForm.ShowLoading(displayBand, slots, _config.OverlayTimeoutSeconds);
                results = await LookupSlotListAsync(slots, cts.Token);
            }

            if (NeedsHighContrastRetry(slots, results) && !cts.IsCancellationRequested)
            {
                var retrySlots = await _ocrAdapter.RecognizeRewardSlotsHighContrastAsync(capture.Image, cts.Token);
                if (retrySlots.Count > 0 && !cts.IsCancellationRequested)
                {
                    var retryResults = await LookupSlotListAsync(retrySlots, cts.Token);
                    if (CountResolvedSlots(retryResults) > CountResolvedSlots(results))
                    {
                        slots = retrySlots;
                        results = retryResults;
                    }
                }
            }

            if (CountResolvedSlots(results) == 0 && !cts.IsCancellationRequested)
            {
                var fullResult = await TryFullViewportFallbackAsync(cts.Token);
                if (fullResult is not null)
                {
                    displayBand = fullResult.Value.Band;
                    slots = fullResult.Value.Slots;
                    results = fullResult.Value.Results;
                }
            }

            if (cts.IsCancellationRequested)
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

    private async Task<(ScreenRect Band, IReadOnlyList<DetectedRewardSlot> Slots, IReadOnlyList<RelicSlotResult> Results)?>
        TryFullViewportFallbackAsync(CancellationToken cancellationToken)
    {
        using var fullCapture = _captureService.CaptureFullTarget();
        var candidateRows = await _ocrAdapter.RecognizeCandidateRowsAsync(fullCapture.Image, cancellationToken);
        var rowLookup = await _lookupService.LookupBestRowAsync(candidateRows, _config.Platform, cancellationToken);

        if (rowLookup is null || CountResolvedSlots(rowLookup.Results) == 0)
        {
            return null;
        }

        var rowBand = ComputeScreenRowBand(fullCapture.BandBounds, rowLookup.WinningSlots);
        var rebasedSlots = RebaseSlots(fullCapture.BandBounds, rowBand, rowLookup.WinningSlots);
        var results = rowLookup.Results;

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
        return _lookupService.LookupSlotsAsync(texts, _config.Platform, cancellationToken);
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
            ShowInfo($"Ready. Press {HotkeyParser.Format(spec)} on a relic reward screen.");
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
