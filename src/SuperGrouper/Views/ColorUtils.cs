using System.Windows.Media;

namespace SuperGrouper.Views;

/// <summary>
/// Utility per la gestione dei colori in formato stringa.
/// Formati accettati: "#RGB", "#RRGGBB", "#AARRGGBB".
/// </summary>
public static class ColorUtils
{
    /// <summary>Converte una stringa in <see cref="Color"/>; se vuota o non valida restituisce il fallback.</summary>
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

    /// <summary>Formato canonico "#AARRGGBB".</summary>
    public static string ToHex(Color c) => $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";

    /// <summary>Formato "#RRGGBB": il canale alfa è gestito separatamente (opacità).</summary>
    public static string ToRgbHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    /// <summary>Applica l'opacità (0-1) al canale alfa del colore.</summary>
    public static Color WithAlpha(Color c, double opacity)
    {
        byte a = (byte)Math.Round(Math.Clamp(opacity, 0, 1) * 255);
        return Color.FromArgb(a, c.R, c.G, c.B);
    }
}