using System.Windows.Media;

namespace SuperGrouper.Views;

/// <summary>
/// Utilities for handling colors in string format.
/// Accepted formats: "#RGB", "#RRGGBB", "#AARRGGBB".
/// </summary>
public static class ColorUtils
{
    /// <summary>Converts a string into a <see cref="Color"/>; returns the fallback if empty or invalid.</summary>
    public static Color Parse(string? input, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(input)) return fallback;
        try
        {
            return (Color)ColorConverter.ConvertFromString(input.Trim());
        }
        catch
        {
            return fallback;
        }
    }

    /// <summary>Canonical "#AARRGGBB" format.</summary>
    public static string ToHex(Color c) => $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";

    /// <summary>"#RRGGBB" format: the alpha channel is handled separately (opacity).</summary>
    public static string ToRgbHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    /// <summary>Applies the opacity (0-1) to the color's alpha channel.</summary>
    public static Color WithAlpha(Color c, double opacity)
    {
        byte a = (byte)Math.Round(Math.Clamp(opacity, 0, 1) * 255);
        return Color.FromArgb(a, c.R, c.G, c.B);
    }

    /// <summary>
    /// Shade of the background color for the bars (title, navigation, search):
    /// lighter on dark backgrounds, darker on light ones, so the bars stay
    /// visible on any background.
    /// </summary>
    public static Color BarShade(Color background, double amount = 0.12)
    {
        double lum = (0.299 * background.R + 0.587 * background.G + 0.114 * background.B) / 255.0;
        int delta = (int)Math.Round(255 * Math.Clamp(amount, 0, 1));
        return lum < 0.5
            ? Color.FromRgb(
                (byte)Math.Min(255, background.R + delta),
                (byte)Math.Min(255, background.G + delta),
                (byte)Math.Min(255, background.B + delta))
            : Color.FromRgb(
                (byte)Math.Max(0, background.R - delta),
                (byte)Math.Max(0, background.G - delta),
                (byte)Math.Max(0, background.B - delta));
    }
}