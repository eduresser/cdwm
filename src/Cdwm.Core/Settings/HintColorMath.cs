using System.Globalization;

namespace Cdwm.Core.Settings;

// Hue in degrees [0, 360), saturation and value in [0, 1].
public readonly record struct Hsv(double Hue, double Saturation, double Value);

// Colours are 0xFFRRGGBB, as the hint colour setting stores them.
public static class HintColorMath
{
    // "#RRGGBB" only, any case, surrounding spaces ignored.
    public static bool TryParseHex(string? text, out uint argb)
    {
        argb = 0;
        var value = text?.Trim();
        if (value is not { Length: 7 } || value[0] != '#')
            return false;

        foreach (var c in value.AsSpan(1))
        {
            if (!char.IsAsciiHexDigit(c))
                return false;
        }

        argb = 0xFF000000u | uint.Parse(value.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        return true;
    }

    public static string ToHex(uint argb) => string.Create(CultureInfo.InvariantCulture, $"#{argb & 0xFFFFFF:X6}");

    public static Hsv ToHsv(uint argb)
    {
        var r = ((argb >> 16) & 0xFF) / 255.0;
        var g = ((argb >> 8) & 0xFF) / 255.0;
        var b = (argb & 0xFF) / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var delta = max - Math.Min(r, Math.Min(g, b));

        double hue = 0;
        if (delta > 0)
        {
            if (max == r)
                hue = 60 * (((g - b) / delta) % 6);
            else if (max == g)
                hue = 60 * (((b - r) / delta) + 2);
            else
                hue = 60 * (((r - g) / delta) + 4);
        }

        if (hue < 0)
            hue += 360;
        return new Hsv(hue, max == 0 ? 0 : delta / max, max);
    }

    public static uint ToArgb(Hsv hsv)
    {
        var hue = ((hsv.Hue % 360) + 360) % 360;
        var s = Math.Clamp(hsv.Saturation, 0, 1);
        var v = Math.Clamp(hsv.Value, 0, 1);
        var chroma = v * s;
        var x = chroma * (1 - Math.Abs(((hue / 60) % 2) - 1));
        var m = v - chroma;
        var (r, g, b) = (int)(hue / 60) switch
        {
            0 => (chroma, x, 0.0),
            1 => (x, chroma, 0.0),
            2 => (0.0, chroma, x),
            3 => (0.0, x, chroma),
            4 => (x, 0.0, chroma),
            _ => (chroma, 0.0, x),
        };

        return 0xFF000000u | (Channel(r + m) << 16) | (Channel(g + m) << 8) | Channel(b + m);
    }

    private static uint Channel(double unit) => (uint)Math.Round(Math.Clamp(unit, 0, 1) * 255, MidpointRounding.AwayFromZero);
}
