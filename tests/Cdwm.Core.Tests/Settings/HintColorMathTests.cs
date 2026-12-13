using Cdwm.Core.Settings;

namespace Cdwm.Core.Tests.Settings;

public class HintColorMathTests
{
    [Theory]
    [InlineData("#0078D7", 0xFF0078D7u)]
    [InlineData("  #ff00aa ", 0xFFFF00AAu)]
    public void Hex_text_is_read_as_an_opaque_colour(string text, uint argb)
    {
        Assert.True(HintColorMath.TryParseHex(text, out var parsed));
        Assert.Equal(argb, parsed);
        Assert.Equal(text.Trim().ToUpperInvariant(), HintColorMath.ToHex(parsed));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0078D7")]
    [InlineData("#0078D")]
    [InlineData("#0078D7FF")]
    [InlineData("#+078D7")]
    [InlineData("#0078DG")]
    [InlineData("blue")]
    public void Anything_but_hash_and_six_hex_digits_is_rejected(string? text)
    {
        Assert.False(HintColorMath.TryParseHex(text, out _));
    }

    [Theory]
    [InlineData(0xFFFF0000u, 0, 1, 1)]
    [InlineData(0xFF00FF00u, 120, 1, 1)]
    [InlineData(0xFF0000FFu, 240, 1, 1)]
    [InlineData(0xFFFF00FFu, 300, 1, 1)]
    [InlineData(0xFF000000u, 0, 0, 0)]
    [InlineData(0xFFFFFFFFu, 0, 0, 1)]
    public void Primary_colours_map_to_their_hue_saturation_and_value(uint argb, double hue, double saturation, double value)
    {
        var hsv = HintColorMath.ToHsv(argb);

        Assert.Equal(hue, hsv.Hue, 6);
        Assert.Equal(saturation, hsv.Saturation, 6);
        Assert.Equal(value, hsv.Value, 6);
        Assert.Equal(argb, HintColorMath.ToArgb(hsv));
    }

    [Fact]
    public void Every_colour_survives_a_round_trip_through_hue_saturation_and_value()
    {
        for (uint rgb = 0; rgb <= 0xFFFFFF; rgb += 0x010307)
        {
            var argb = 0xFF000000u | rgb;
            Assert.Equal(argb, HintColorMath.ToArgb(HintColorMath.ToHsv(argb)));
        }
    }

    [Fact]
    public void Out_of_range_inputs_are_wrapped_or_clamped()
    {
        Assert.Equal(0xFFFF0000u, HintColorMath.ToArgb(new Hsv(360, 1, 1)));
        Assert.Equal(0xFF0000FFu, HintColorMath.ToArgb(new Hsv(-120, 2, 1.5)));
    }
}
