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
}