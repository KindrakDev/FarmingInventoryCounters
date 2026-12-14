using System;
using System.Globalization;
using Godot;

namespace FarmingInventoryCounters;

/// <summary>Reads and writes colour codes like #00DB00 (also 00DB00 and the short form #0D0).</summary>
internal static class ColorUtil
{
    public static bool TryParse(string? text, out Color color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        string code = text.Trim().TrimStart('#');

        // Short form: #RGB -> #RRGGBB
        if (code.Length == 3)
            code = string.Concat(code[0], code[0], code[1], code[1], code[2], code[2]);

        if (code.Length != 6)
            return false;

        if (!int.TryParse(code.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int r)
            || !int.TryParse(code.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int g)
            || !int.TryParse(code.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int b))
            return false;

        color = new Color(r / 255f, g / 255f, b / 255f);
        return true;
    }

    public static string ToHex(Color color)
    {
        int r = (int)Math.Round(color.R * 255f);
        int g = (int)Math.Round(color.G * 255f);
        int b = (int)Math.Round(color.B * 255f);
        return $"#{r:X2}{g:X2}{b:X2}";
    }

    /// <summary>The colour of a code, or a fallback when the code is not valid.</summary>
    public static Color ParseOr(string? text, Color fallback)
    {
        return TryParse(text, out var color) ? color : fallback;
    }
}
