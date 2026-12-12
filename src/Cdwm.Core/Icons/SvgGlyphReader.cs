using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Cdwm.Core.Icons;

public static partial class SvgGlyphReader
{
    private const string SvgNamespace = "http://www.w3.org/2000/svg";
    private const double Epsilon = 1e-9;

    private static readonly HashSet<string> SkippedElements = new(StringComparer.Ordinal)
    {
        "defs", "clipPath", "mask", "filter", "linearGradient", "radialGradient", "metadata",
        "title", "desc", "pattern", "symbol", "marker",
    };

    public static Glyph Read(Stream svg)
    {
        ArgumentNullException.ThrowIfNull(svg);

        var root = Load(svg).Root ?? throw Fail("the document has no root element");
        if (!IsSvg(root.Name) || root.Name.LocalName != "svg")
            throw Fail($"the root element is <{root.Name.LocalName}>, expected <svg>");

        var (width, height, origin) = IconBox(root);
        var shapes = new List<GlyphShape>();
        Walk(root, new Inherited(new Transform(1, -origin.X, -origin.Y), Fill: true, EvenOdd: false, Visible: true), shapes);
        return new Glyph(width, height, shapes);
    }

    private static XDocument Load(Stream svg)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
        };

        try
        {
            using var reader = XmlReader.Create(svg, settings);
            return XDocument.Load(reader);
        }
        catch (XmlException ex)
        {
            throw new FormatException($"SVG glyph: the file is not valid XML ({ex.Message}).", ex);
        }
    }

    private static (double Width, double Height, (double X, double Y) Origin) IconBox(XElement root)
    {
        var viewBox = (string?)root.Attribute("viewBox");
        if (!string.IsNullOrWhiteSpace(viewBox))
        {
            var v = Numbers(viewBox, "viewBox");
            if (v.Count != 4 || v[2] <= 0 || v[3] <= 0)
                throw Fail($"viewBox \"{viewBox}\" must be four numbers with a positive width and height");
            return (v[2], v[3], (v[0], v[1]));
        }

        var width = Length(root, "width", fallback: null);
        var height = Length(root, "height", fallback: null);
        if (width is not > 0 || height is not > 0)
            throw Fail("<svg> needs a viewBox or a positive width and height");
        return (width.Value, height.Value, (0, 0));
    }

    private static void Walk(XElement element, Inherited parent, List<GlyphShape> shapes)
    {
        var style = Style(element);
        if (Property(element, style, "display") == "none")
            return;

        var state = parent with
        {
            Transform = parent.Transform.Then(ParseTransform(element)),
            Fill = Property(element, style, "fill") is { } fill ? fill != "none" : parent.Fill,
            EvenOdd = Property(element, style, "fill-rule") is { } rule ? rule == "evenodd" : parent.EvenOdd,
            Visible = Property(element, style, "visibility") is { } visibility
                ? visibility is not ("hidden" or "collapse")
                : parent.Visible,
        };

        switch (element.Name.LocalName)
        {
            case "svg" when element.Parent is null:
            case "g":
                foreach (var child in element.Elements())
                {
                    if (!IsSvg(child.Name) || SkippedElements.Contains(child.Name.LocalName))
                        continue;
                    Walk(child, state, shapes);
                }
                break;
            case "rect":
                if (state.Drawn && ReadRect(element, state.Transform) is { } rect)
                    shapes.Add(rect);
                break;
            case "path":
                if (state.Drawn && ReadPath(element, state) is { } path)
                    shapes.Add(path);
                break;
            default:
                throw Fail($"unsupported element <{element.Name.LocalName}>");
        }
    }

    private static GlyphRect? ReadRect(XElement element, Transform t)
    {
        var width = Length(element, "width", fallback: 0)!.Value;
        var height = Length(element, "height", fallback: 0)!.Value;
        if (width <= 0 || height <= 0)
            return null;

        var x = Length(element, "x", fallback: 0)!.Value;
        var y = Length(element, "y", fallback: 0)!.Value;
        var rx = Length(element, "rx", fallback: null);
        var ry = Length(element, "ry", fallback: null);
        rx ??= ry ?? 0;
        ry ??= rx;

        return new GlyphRect(
            t.Scale * x + t.X,
            t.Scale * y + t.Y,
            t.Scale * width,
            t.Scale * height,
            t.Scale * Math.Min(Math.Max(rx.Value, 0), width / 2),
            t.Scale * Math.Min(Math.Max(ry.Value, 0), height / 2));
    }

    private static GlyphPath? ReadPath(XElement element, Inherited state)
    {
        var data = ((string?)element.Attribute("d"))?.Trim();
        if (string.IsNullOrEmpty(data))
            return null;

        var t = state.Transform;
        return new GlyphPath(data, t.X, t.Y, state.EvenOdd, t.Scale);
    }

    private static Transform ParseTransform(XElement element)
    {
        var text = (string?)element.Attribute("transform");
        if (string.IsNullOrWhiteSpace(text))
            return Transform.Identity;

        var result = Transform.Identity;
        var consumed = 0;
        foreach (Match m in TransformFunction().Matches(text))
        {
            if (!string.IsNullOrWhiteSpace(text[consumed..m.Index].Replace(',', ' ')))
                throw Fail($"unsupported transform \"{text}\" on <{element.Name.LocalName}>");
            consumed = m.Index + m.Length;

            var name = m.Groups["name"].Value;
            var args = Numbers(m.Groups["args"].Value, "transform");
            result = result.Then(ToTransform(name, args)
                ?? throw Fail($"unsupported transform \"{m.Value.Trim()}\" on <{element.Name.LocalName}>"));
        }

        if (!string.IsNullOrWhiteSpace(text[consumed..].Replace(',', ' ')))
            throw Fail($"unsupported transform \"{text}\" on <{element.Name.LocalName}>");
        return result;
    }

    private static Transform? ToTransform(string name, List<double> a) => name switch
    {
        "translate" when a.Count is 1 or 2 => new Transform(1, a[0], a.Count == 2 ? a[1] : 0),
        "scale" when a.Count == 1 && a[0] > 0 => new Transform(a[0], 0, 0),
        "scale" when a.Count == 2 && a[0] > 0 && Math.Abs(a[0] - a[1]) < Epsilon => new Transform(a[0], 0, 0),
        "matrix" when a.Count == 6 && a[0] > 0 && Math.Abs(a[1]) < Epsilon && Math.Abs(a[2]) < Epsilon
                      && Math.Abs(a[0] - a[3]) < Epsilon => new Transform(a[0], a[4], a[5]),
        _ => null,
    };

    private static Dictionary<string, string> Style(XElement element)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        var style = (string?)element.Attribute("style");
        if (style is null)
            return map;

        foreach (var declaration in style.Split(';'))
        {
            var colon = declaration.IndexOf(':');
            if (colon <= 0)
                continue;
            map[declaration[..colon].Trim()] = declaration[(colon + 1)..].Trim();
        }
        return map;
    }

    private static string? Property(XElement element, Dictionary<string, string> style, string name)
    {
        var value = style.TryGetValue(name, out var fromStyle) ? fromStyle : (string?)element.Attribute(name);
        value = value?.Trim();
        return string.IsNullOrEmpty(value) || value == "inherit" ? null : value;
    }

    private static double? Length(XElement element, string attribute, double? fallback)
    {
        var raw = ((string?)element.Attribute(attribute))?.Trim();
        if (string.IsNullOrEmpty(raw) || (attribute is "rx" or "ry" && raw == "auto"))
            return fallback;

        var number = raw.EndsWith("px", StringComparison.Ordinal) ? raw[..^2].TrimEnd() : raw;
        if (!double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            || !double.IsFinite(value))
        {
            throw Fail($"{attribute}=\"{raw}\" on <{element.Name.LocalName}> is not a unitless or px length");
        }
        return value;
    }

    private static List<double> Numbers(string text, string context)
    {
        var values = new List<double>();
        var rest = NumberToken().Replace(text, m =>
        {
            values.Add(double.Parse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture));
            return " ";
        });

        if (rest.Any(c => !char.IsWhiteSpace(c) && c != ','))
            throw Fail($"{context} \"{text}\" is not a number list");
        return values;
    }

    private static bool IsSvg(XName name) => name.NamespaceName is SvgNamespace or "";

    private static FormatException Fail(string reason) => new($"SVG glyph: {reason}.");

    [GeneratedRegex(@"(?<name>[A-Za-z]+)\s*\((?<args>[^)]*)\)")]
    private static partial Regex TransformFunction();

    [GeneratedRegex(@"[-+]?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?")]
    private static partial Regex NumberToken();

    private readonly record struct Transform(double Scale, double X, double Y)
    {
        public static Transform Identity => new(1, 0, 0);

        public Transform Then(Transform inner) =>
            new(Scale * inner.Scale, Scale * inner.X + X, Scale * inner.Y + Y);
    }

    private readonly record struct Inherited(Transform Transform, bool Fill, bool EvenOdd, bool Visible)
    {
        public bool Drawn => Fill && Visible;
    }
}
