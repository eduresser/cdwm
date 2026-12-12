using Cdwm.Core.Geometry;
using Cdwm.Core.Overlays;

namespace Cdwm.Core.Tests.Overlays;

public class RingRasterizerTests
{
    private const uint Blue = 0xFF0078D4;

    private static uint[] Ring(int w, int h, int stroke, int radius, bool squareTop = false, uint argb = Blue)
    {
        var pixels = new uint[w * h];
        Array.Fill(pixels, 0xDEADBEEF);
        RingRasterizer.Rasterize(w, h, stroke, radius, squareTop, argb, pixels);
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
    public void Rounded_ring_is_transparent_outside_and_inside_and_opaque_on_the_stroke()
    {
        var px = Ring(100, 60, 4, 12);

        Assert.Equal(0u, At(px, 100, 0, 0));
        Assert.Equal(Blue, At(px, 100, 50, 1));
        Assert.Equal(0u, At(px, 100, 50, 30));
        Assert.Equal(Blue, At(px, 100, 1, 30));
        Assert.Equal(Blue, At(px, 100, 98, 30));
        Assert.Equal(0u, At(px, 100, 4, 30));
        Assert.Equal(0u, At(px, 100, 99, 59));
        Assert.DoesNotContain(0xDEADBEEFu, px);
    }

    [Fact]
    public void Rounded_corner_is_anti_aliased_with_premultiplied_colour_and_never_leaves_dirty_transparent_pixels()
    {
        var px = Ring(100, 60, 4, 12);

        var corner = Enumerable.Range(0, 12).SelectMany(y => Enumerable.Range(0, 12).Select(x => At(px, 100, x, y))).ToList();
        Assert.Contains(corner, p => IsPremultipliedPartial(p, Blue));
        Assert.All(px, p => Assert.True(p >> 24 != 0 || p == 0, $"pixel {p:X8} has alpha 0 but colour bits"));
        Assert.All(px, p => Assert.True(p >> 24 == 0 || IsPremultipliedPartial(p, Blue) || p == Blue, $"pixel {p:X8} not premultiplied"));
    }

    [Fact]
    public void Translucent_colour_is_scaled_into_the_alpha_and_channels()
    {
        var px = Ring(40, 40, 2, 0, argb: 0x800078D4);

        Assert.Equal(0x80003C6Au, At(px, 40, 20, 0));
    }

    [Fact]
    public void Square_top_keeps_top_corners_sharp_and_bottom_corners_round()
    {
        var px = Ring(100, 60, 4, 12, squareTop: true);

        Assert.Equal(Blue, At(px, 100, 0, 0));
        Assert.Equal(Blue, At(px, 100, 99, 0));
        Assert.Equal(0u, At(px, 100, 0, 59));
        Assert.Equal(0u, At(px, 100, 99, 59));
    }

    [Fact]
    public void Ring_thicker_than_half_the_bitmap_is_solid_and_short_buffer_is_rejected()
    {
        var px = Ring(6, 6, 4, 0);
        Assert.All(px, p => Assert.Equal(Blue, p));

        Assert.Throws<ArgumentException>(() => RingRasterizer.Rasterize(10, 10, 2, 0, false, Blue, new uint[99]));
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

    [Fact]
    public void Moving_a_ring_keeps_its_bitmap_key_while_any_visual_change_alters_it()
    {
        var ring = new Ring(new Rect(98, 98, 804, 604), 2, 10, false, Blue, new WindowId(1));
        var moved = ring with { Outer = new Rect(300, 50, 804, 604), Anchor = new WindowId(2) };

        Assert.Equal(RingBitmapKey.From(ring), RingBitmapKey.From(moved));
        Assert.NotEqual(RingBitmapKey.From(ring), RingBitmapKey.From(ring with { SquareTop = true }));
        Assert.NotEqual(RingBitmapKey.From(ring), RingBitmapKey.From(ring with { Outer = new Rect(98, 98, 805, 604) }));
        Assert.NotEqual(RingBitmapKey.From(ring), RingBitmapKey.From(ring with { Argb = 0xFFFF0000 }));
    }
}
