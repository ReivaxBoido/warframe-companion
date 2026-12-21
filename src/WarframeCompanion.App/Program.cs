using WarframeCompanion.App.Capture;
using WarframeCompanion.App.Hotkey;
using WarframeCompanion.App.Ocr;
using WarframeCompanion.App.Ui;
using WarframeCompanion.Core.Config;
using WarframeCompanion.Core.Services;
using WarframeCompanion.Providers.WarframeMarket;

namespace WarframeCompanion.App;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var singleInstanceMutex = new Mutex(true, "Local\\WarframeCompanion.SingleInstance", out var isPrimaryInstance);
        if (!isPrimaryInstance)
        {
            return;
        }

        ApplicationConfiguration.Initialize();

        var configStore = new ConfigStore();
        var initialConfig = configStore.LoadAsync().GetAwaiter().GetResult();

        using var priceProvider = new WarframeMarketV2Provider();
        using var lookupService = new RelicPriceLookupService(priceProvider);
        var captureService = new ScreenCaptureService();
        var ocrAdapter = new WindowsOcrAdapter();
        var hotkeyManager = new GlobalHotkeyManager();
        var overlayForm = new OverlayForm();

        using var trayContext = new TrayApplicationContext(
            initialConfig,
            configStore,
            lookupService,
            captureService,
            ocrAdapter,
            hotkeyManager,
            overlayForm);

        Application.Run(trayContext);
    }
}
