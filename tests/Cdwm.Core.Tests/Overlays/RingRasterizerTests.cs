using Cdwm.Core.Overlays;

namespace Cdwm.Core.Tests.Overlays;

public class RingRasterizerTests
{
    private const uint Blue = 0xFF0078D4;

    private static uint[] Preview(int w, int h, int radius, int border = 2)
    {
        var pixels = new uint[w * h];
        Array.Fill(pixels, 0xDEADBEEF);
        RingRasterizer.RasterizePreview(w, h, radius, Blue, pixels, border);
        return pixels;
    }

    private static uint At(uint[] pixels, int w, int x, int y) => pixels[y * w + x];

    private static bool IsPremultipliedPartial(uint pixel, uint straight)
    {
        var a = pixel >> 24;
        if (a is 0 or 255)
            return false;
        uint Expected(int shift) => (uint)Math.Round(((straight >> shift) & 0xFF) * a / 255.0, MidpointRounding.AwayFromZero);
        return ((pixel >> 16) & 0xFF) == Expected(16) && ((pixel >> 8) & 0xFF) == Expected(8) && (pixel & 0xFF) == Expected(0);
    }

    [Fact]
    public void Rounded_corner_is_anti_aliased_with_premultiplied_colour_and_never_leaves_dirty_transparent_pixels()
    {
        var px = Preview(100, 60, 12, border: 4);

        var corner = Enumerable.Range(0, 12).SelectMany(y => Enumerable.Range(0, 12).Select(x => At(px, 100, x, y))).ToList();
        Assert.Contains(corner, p => IsPremultipliedPartial(p, Blue));
        Assert.DoesNotContain(0xDEADBEEFu, px);
        Assert.All(px, p => Assert.True(p >> 24 != 0 || p == 0, $"pixel {p:X8} has alpha 0 but colour bits"));
    }

    [Fact]
    public void Short_buffer_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => RingRasterizer.RasterizePreview(10, 10, 0, Blue, new uint[99]));
    }

    [Fact]
    public void Preview_is_a_20_percent_fill_with_a_2px_full_colour_border()
    {
        var px = new uint[100 * 60];
        RingRasterizer.RasterizePreview(100, 60, 0, Blue, px);

        Assert.Equal(Blue, At(px, 100, 0, 0));
        Assert.Equal(Blue, At(px, 100, 1, 30));
        Assert.Equal(Blue, At(px, 100, 50, 58));
        Assert.Equal(0x3300182Au, At(px, 100, 2, 30));
        Assert.Equal(0x3300182Au, At(px, 100, 50, 30));
    }

    [Fact]
    public void Preview_border_scales_and_rounded_preview_corner_is_transparent()
    {
        var px = new uint[100 * 60];
        RingRasterizer.RasterizePreview(100, 60, 12, Blue, px, border: 3);

        Assert.Equal(0u, At(px, 100, 0, 0));
        Assert.Equal(Blue, At(px, 100, 2, 30));
        Assert.Equal(0x3300182Au, At(px, 100, 3, 30));
    }
}
