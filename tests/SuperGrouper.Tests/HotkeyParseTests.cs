using SuperGrouper.Services;
using Xunit;

namespace SuperGrouper.Tests;

/// <summary>
/// Automated tests for the hotkey parser (pure logic, no GUI — §19).
/// </summary>
public sealed class HotkeyParseTests
{
    [Theory]
    [InlineData("Ctrl+Alt+G")]
    [InlineData("ctrl+alt+g")]
    [InlineData("Ctrl + Alt + G")]
    public void TryParseCombo_ValidLetterCombo(string combo)
    {
        Assert.True(HotkeyService.TryParseCombo(combo, out uint modifiers, out uint vk));
        Assert.Equal((uint)'G', vk);
        Assert.Equal(ShellInterop.MOD_CONTROL | ShellInterop.MOD_ALT, modifiers);
    }

    [Theory]
    [InlineData("Ctrl+Shift+1", (uint)'1')]
    [InlineData("Ctrl+Alt+0", (uint)'0')]
    [InlineData("Win+F5", 0x74)]
    [InlineData("Ctrl+Alt+F12", 0x7B)]
    [InlineData("Ctrl+Space", 0x20)]
    [InlineData("Ctrl+Tab", 0x09)]
    public void TryParseCombo_ValidSpecialKeys(string combo, uint expectedVk)
    {
        Assert.True(HotkeyService.TryParseCombo(combo, out _, out uint vk));
        Assert.Equal(expectedVk, vk);
    }

    [Theory]
    [InlineData("")]
    [InlineData("G")]              // missing modifier
    [InlineData("Ctrl")]           // missing key
    [InlineData("Ctrl+Foo")]       // unrecognized key
    [InlineData("Ctrl+Alt+")]      // empty key
    [InlineData("Ctrl+@")]         // non-alphanumeric character
    [InlineData("F5")]             // key without modifier
    public void TryParseCombo_InvalidCombos(string combo)
    {
        Assert.False(HotkeyService.TryParseCombo(combo, out _, out _));
    }

    [Fact]
    public void TryParseCombo_ModifiersAreCombined()
    {
        HotkeyService.TryParseCombo("Ctrl+Shift+Win+A", out uint modifiers, out uint vk);

        Assert.Equal((uint)'A', vk);
        Assert.True((modifiers & ShellInterop.MOD_CONTROL) != 0);
        Assert.True((modifiers & ShellInterop.MOD_SHIFT) != 0);
        Assert.True((modifiers & ShellInterop.MOD_WIN) != 0);
    }
}