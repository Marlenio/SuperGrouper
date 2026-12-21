using System.Windows.Media;
using SuperGrouper.Views;
using Xunit;

namespace SuperGrouper.Tests;

/// <summary>
/// Tests for the color utilities: bar shading (lighter on dark
/// backgrounds, darker on light ones) used by the pane bars.
/// </summary>
public sealed class ColorUtilsTests
{
    [Fact]
    public void BarShade_DarkBackground_ReturnsLighter()
    {
        var dark = Color.FromRgb(0x20, 0x23, 0x26);
        var shade = ColorUtils.BarShade(dark);

        Assert.True(shade.R > dark.R);
        Assert.True(shade.G > dark.G);
        Assert.True(shade.B > dark.B);
    }

    [Fact]
    public void BarShade_LightBackground_ReturnsDarker()
    {
        var light = Color.FromRgb(0xF5, 0xF5, 0xF5);
        var shade = ColorUtils.BarShade(light);

        Assert.True(shade.R < light.R);
        Assert.True(shade.G < light.G);
        Assert.True(shade.B < light.B);
    }

    [Fact]
    public void BarShade_ClampsAtExtremes()
    {
        int delta = (int)Math.Round(255 * 0.12);

        var white = ColorUtils.BarShade(Color.FromRgb(255, 255, 255), 0.12);
        Assert.Equal(255 - delta, white.R);

        var black = ColorUtils.BarShade(Color.FromRgb(0, 0, 0), 0.12);
        Assert.Equal(delta, black.R);
    }

    [Fact]
    public void BarShade_AmountZero_ReturnsSameColor()
    {
        var c = Color.FromRgb(0x81, 0xC7, 0x84);
        var shade = ColorUtils.BarShade(c, 0);

        Assert.Equal(c, shade);
    }
}