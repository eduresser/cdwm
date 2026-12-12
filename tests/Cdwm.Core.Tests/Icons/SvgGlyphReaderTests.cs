using System.Text;
using Cdwm.Core.Icons;
using Cdwm.Core.Tests.Distribution;

namespace Cdwm.Core.Tests.Icons;

public class SvgGlyphReaderTests
{
    private const double Tolerance = 0.01;

    [Fact]
    public void Tiling_on_icon_is_three_rounded_rectangles()
    {
        var glyph = ReadAsset("com.system76.CosmicAppletTiling.On.svg");

        Assert.Equal(16.031464, glyph.Width, 6);
        Assert.Equal(16, glyph.Height, 6);
        Assert.Collection(
            glyph.Shapes,
            s => AssertRect(s, 0, 4, 7, 8.95, 0.65),
            s => AssertRect(s, 8, 4, 8, 4.07, 0.65),
            s => AssertRect(s, 8, 8.88, 8, 4.07, 0.65));
    }

    [Fact]
    public void Tiling_off_icon_is_two_paths_and_one_rounded_rectangle()
    {
        var glyph = ReadAsset("com.system76.CosmicAppletTiling.Off.svg");

        Assert.Equal(16, glyph.Height, 6);
        Assert.Equal(3, glyph.Shapes.Count);
        var first = Assert.IsType<GlyphPath>(glyph.Shapes[0]);
        var second = Assert.IsType<GlyphPath>(glyph.Shapes[1]);
        Assert.StartsWith("m 11,9.5512818 v 1.1992192", first.Data);
        Assert.StartsWith("M 6.8007812,1.5512818", second.Data);
        Assert.All([first, second], p =>
        {
            Assert.Equal((0d, 0d, 1d, false), (p.OffsetX, p.OffsetY, p.Scale, p.EvenOdd));
        });
        AssertRect(glyph.Shapes[2], 0, 4.55, 10, 7, 0.8);
    }

    [Fact]
    public void Window_stack_icon_is_two_even_odd_paths_without_the_clip_rectangle()
    {
        var glyph = ReadAsset("window-stack-symbolic.svg");

        Assert.Equal((16d, 16d), (glyph.Width, glyph.Height));
        Assert.Equal(2, glyph.Shapes.Count);
        Assert.All(glyph.Shapes, s =>
        {
            var path = Assert.IsType<GlyphPath>(s);
            Assert.True(path.EvenOdd);
            Assert.Equal((0d, 0d, 1d), (path.OffsetX, path.OffsetY, path.Scale));
        });
        Assert.StartsWith("M8.55 15.85C8.41014", ((GlyphPath)glyph.Shapes[0]).Data);
        Assert.StartsWith("M8 9.99998C7.79879", ((GlyphPath)glyph.Shapes[1]).Data);
    }

    [Fact]
    public void Nested_group_transforms_and_view_box_origin_are_accumulated()
    {
        var glyph = Read("""
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="10 20 32 32">
              <g transform="translate(4,2) scale(2)">
                <g transform="matrix(1,0,0,1,1,1)">
                  <rect x="10" y="20" width="3" height="2" rx="0.5"/>
                  <path d="M0 0h1v1z" fill-rule="evenodd"/>
                </g>
                <rect width="1" height="1" style="display:none"/>
                <rect width="1" height="1" fill="none"/>
              </g>
            </svg>
            """);

        Assert.Equal((32d, 32d), (glyph.Width, glyph.Height));
        Assert.Collection(
            glyph.Shapes,
            s => Assert.Equal(new GlyphRect(16, 24, 6, 4, 1, 1), s),
            s => Assert.Equal(new GlyphPath("M0 0h1v1z", -4, -16, EvenOdd: true, Scale: 2), s));
    }

    [Theory]
    [InlineData("<circle cx='1' cy='1' r='1'/>", "<circle>")]
    [InlineData("<rect width='1' height='1' transform='rotate(45)'/>", "rotate(45)")]
    public void Unsupported_content_fails_naming_it(string body, string named)
    {
        var ex = Assert.Throws<FormatException>(() =>
            Read($"<svg xmlns='http://www.w3.org/2000/svg' width='16' height='16'>{body}</svg>"));

        Assert.Contains(named, ex.Message);
    }

    [Fact]
    public void Document_type_definitions_are_refused()
    {
        var ex = Assert.Throws<FormatException>(() => Read("""
            <?xml version="1.0"?>
            <!DOCTYPE svg [<!ENTITY x SYSTEM "file:///etc/passwd">]>
            <svg xmlns="http://www.w3.org/2000/svg" width="16" height="16"><path d="&x;"/></svg>
            """));

        Assert.IsType<System.Xml.XmlException>(ex.InnerException);
    }

    private static Glyph ReadAsset(string name)
    {
        using var stream = File.OpenRead(RepoFiles.PathOf($"assets/icons/{name}"));
        return SvgGlyphReader.Read(stream);
    }

    private static Glyph Read(string svg) => SvgGlyphReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(svg)));

    private static void AssertRect(GlyphShape shape, double x, double y, double w, double h, double radius)
    {
        var rect = Assert.IsType<GlyphRect>(shape);
        Assert.Equal(x, rect.X, Tolerance);
        Assert.Equal(y, rect.Y, Tolerance);
        Assert.Equal(w, rect.Width, Tolerance);
        Assert.Equal(h, rect.Height, Tolerance);
        Assert.Equal(radius, rect.Rx, Tolerance);
        Assert.Equal(radius, rect.Ry, Tolerance);
    }
}
