using System.Text.Json;
using WarframeCompanion.Core.Config;

namespace WarframeCompanion.Core.Tests.Config;

public sealed class ConfigStoreTests : IDisposable
{
    private readonly string _tempDirectory;
    private readonly ConfigStore _store;

    public ConfigStoreTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), $"wfm-config-tests-{Guid.NewGuid():N}");
        _store = new ConfigStore(_tempDirectory);
    }

    [Fact]
    public async Task LoadAsync_WhenFileIsMissing_ReturnsDefaultConfig()
    {
        var config = await _store.LoadAsync();

        Assert.Equal(AppConfig.Default, config);
    }

    [Fact]
    public async Task SaveAsyncAndLoadAsync_RoundTripsValidSettingsAndWritesExpectedKeys()
    {
        var input = new AppConfig("F10", "xbox", 25, Crossplay: false);

        await _store.SaveAsync(input);
        var loaded = await _store.LoadAsync();
        var rawJson = await File.ReadAllTextAsync(Path.Combine(_tempDirectory, ConfigStore.FileName));
        using var document = JsonDocument.Parse(rawJson);
        var propertyNames = document.RootElement.EnumerateObject().Select(p => p.Name).OrderBy(n => n).ToArray();

        Assert.Equal(input, loaded);
        Assert.Equal(["crossplay", "hotkey", "overlayTimeoutSeconds", "platform"], propertyNames);
    }

    [Fact]
    public async Task SaveAsync_WhenOverwriting_ReplacesAtomicallyWithNoTempFilesLeft()
    {
        await _store.SaveAsync(new AppConfig("F9", "pc", 15));
        await _store.SaveAsync(new AppConfig("F8", "switch", 30));

        var loaded = await _store.LoadAsync();
        var files = Directory.GetFiles(_tempDirectory);

        Assert.Equal(new AppConfig("F8", "switch", 30), loaded);
        Assert.Single(files);
        Assert.Equal(ConfigStore.FileName, Path.GetFileName(files[0]));
    }

    [Fact]
    public async Task LoadAsync_WhenJsonIsCorrupt_ReturnsDefaultWithoutThrowing()
    {
        Directory.CreateDirectory(_tempDirectory);
        await File.WriteAllTextAsync(Path.Combine(_tempDirectory, ConfigStore.FileName), "{ corrupt");

        var loaded = await _store.LoadAsync();

        Assert.Equal(AppConfig.Default, loaded);
    }

    [Fact]
    public async Task LoadAsync_NormalizesBlankHotkeyInvalidPlatformAndOutOfRangeTimeout()
    {
        Directory.CreateDirectory(_tempDirectory);
        await File.WriteAllTextAsync(
            Path.Combine(_tempDirectory, ConfigStore.FileName),
            """{ "hotkey": "   ", "platform": "GameCube", "overlayTimeoutSeconds": 999 }""");

        var high = await _store.LoadAsync();
        await File.WriteAllTextAsync(
            Path.Combine(_tempDirectory, ConfigStore.FileName),
            """{ "hotkey": " F7 ", "platform": "PlayStation", "overlayTimeoutSeconds": 1 }""");
        var low = await _store.LoadAsync();

        Assert.Equal(new AppConfig("F9", "pc", 60), high);
        Assert.Equal(new AppConfig("F7", "playstation", 3), low);
    }

    [Fact]
    public async Task LoadAsync_WhenTimeoutMissingFromJson_DefaultsToFifteenSeconds()
    {
        Directory.CreateDirectory(_tempDirectory);
        await File.WriteAllTextAsync(
            Path.Combine(_tempDirectory, ConfigStore.FileName),
            """{ "hotkey": "F11", "platform": "pc" }""");

        var loaded = await _store.LoadAsync();

        Assert.Equal(new AppConfig("F11", "pc", 15), loaded);
    }

    [Fact]
    public async Task LoadAsync_WhenCrossplayMissingFromLegacyJson_DefaultsCrossplayToTrue()
    {
        Directory.CreateDirectory(_tempDirectory);
        await File.WriteAllTextAsync(
            Path.Combine(_tempDirectory, ConfigStore.FileName),
            """{ "hotkey": "F11", "platform": "pc", "overlayTimeoutSeconds": 20 }""");

        var loaded = await _store.LoadAsync();

        Assert.True(AppConfig.Default.Crossplay);
        Assert.True(loaded.Crossplay);
        Assert.Equal(new AppConfig("F11", "pc", 20, Crossplay: true), loaded);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDirectory))
        {
            Directory.Delete(_tempDirectory, recursive: true);
        }
    }
}
