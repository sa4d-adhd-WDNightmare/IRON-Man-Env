using IronManEnv.Runtime;
using Xunit;

namespace IronManEnv.Tests.Hotkeys;

public sealed class HotkeyParserTests
{
    [Theory]
    [InlineData("Ctrl+Alt+Space", "Ctrl+Alt+Space", 0x20u)]
    [InlineData("ctrl + shift + a", "Ctrl+Shift+A", 0x41u)]
    [InlineData("Win+Alt+F9", "Alt+Win+F9", 0x78u)]
    [InlineData("F10", "F10", 0x79u)]
    [InlineData("Ctrl+Alt+Delete", "Ctrl+Alt+Delete", 0x2Eu)]
    public void Parses_valid_shortcuts(string input, string canonical, uint virtualKey)
    {
        Assert.True(HotkeyParser.TryParse(input, out var parsed, out var error), error);
        Assert.Equal(canonical, parsed.Canonical);
        Assert.Equal(virtualKey, parsed.VirtualKey);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Space")]
    [InlineData("Ctrl+NotAKey")]
    [InlineData("Hyper+Space")]
    [InlineData("Ctrl+Alt")]
    public void Rejects_invalid_shortcuts(string input)
    {
        Assert.False(HotkeyParser.TryParse(input, out _, out var error));
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void Ctrl_alt_space_includes_norepeat_when_registered_flags_are_composed()
    {
        Assert.True(HotkeyParser.TryParse("Ctrl+Alt+Space", out var parsed, out _));
        Assert.Equal(HotkeyParser.ModControl | HotkeyParser.ModAlt, parsed.Modifiers);
        Assert.Equal(0x4000u, HotkeyParser.ModNoRepeat);
    }
}
