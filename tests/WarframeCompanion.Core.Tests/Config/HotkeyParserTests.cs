using WarframeCompanion.Core.Config;

namespace WarframeCompanion.Core.Tests.Config;

public sealed class HotkeyParserTests
{
    [Theory]
    [InlineData("F9", HotkeyModifiers.None, "F9", 0x78)]
    [InlineData("  f12  ", HotkeyModifiers.None, "F12", 0x7B)]
    [InlineData("Alt+P", HotkeyModifiers.Alt, "P", 0x50)]
    [InlineData("Ctrl+Shift+R", HotkeyModifiers.Control | HotkeyModifiers.Shift, "R", 0x52)]
    [InlineData("Control + F9", HotkeyModifiers.Control, "F9", 0x78)]
    [InlineData("Alt+1", HotkeyModifiers.Alt, "1", 0x31)]
    [InlineData("Insert", HotkeyModifiers.None, "Insert", 0x2D)]
    [InlineData("Home", HotkeyModifiers.None, "Home", 0x24)]
    [InlineData("PageUp", HotkeyModifiers.None, "PageUp", 0x21)]
    [InlineData("PageDown", HotkeyModifiers.None, "PageDown", 0x22)]
    [InlineData("Pause", HotkeyModifiers.None, "Pause", 0x13)]
    [InlineData("PrintScreen", HotkeyModifiers.None, "PrintScreen", 0x2C)]
    public void TryParse_WithValidHotkeys_ParsesExpectedModifiersAndVirtualKey(
        string input,
        HotkeyModifiers expectedModifiers,
        string expectedKeyName,
        int expectedVirtualKey)
    {
        var ok = HotkeyParser.TryParse(input, out var spec);

        Assert.True(ok);
        Assert.NotNull(spec);
        Assert.Equal(expectedModifiers, spec.Modifiers);
        Assert.Equal(expectedKeyName, spec.KeyName);
        Assert.Equal(expectedVirtualKey, spec.VirtualKeyCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("A")]
    [InlineData("W")]
    [InlineData("5")]
    [InlineData("Ctrl+Alt")]
    [InlineData("Shift")]
    [InlineData("Ctrl+UnknownKey")]
    [InlineData("Escape")]
    public void TryParse_WithInvalidOrBareTypingKeys_ReturnsFalse(string? input)
    {
        var ok = HotkeyParser.TryParse(input, out var spec);

        Assert.False(ok);
        Assert.Null(spec);
    }

    [Fact]
    public void TryFormatAndFormat_RoundTripValidHotkeysAndRejectBareTypingKey()
    {
        var okValid = HotkeyParser.TryFormat(HotkeyModifiers.Control | HotkeyModifiers.Shift, 0x52, out var formatted);
        var okBare = HotkeyParser.TryFormat(HotkeyModifiers.None, 0x57, out var bareFormatted);
        var roundTrip = HotkeyParser.TryParse(formatted, out var parsed);

        Assert.True(okValid);
        Assert.Equal("Ctrl+Shift+R", formatted);
        Assert.True(roundTrip);
        Assert.NotNull(parsed);
        Assert.Equal("Ctrl+Shift+R", HotkeyParser.Format(parsed));
        Assert.False(okBare);
        Assert.Equal(string.Empty, bareFormatted);
    }
}
