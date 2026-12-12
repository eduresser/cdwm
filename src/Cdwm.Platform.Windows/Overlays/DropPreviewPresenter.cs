using Cdwm.Core.Geometry;
using Cdwm.Core.Manager;
using Cdwm.Core.Overlays;

namespace Cdwm.Platform.Windows.Overlays;

// The drag drop preview: a 20 % fill with a solid border, kept just below the dragged window. UI thread only.
public sealed class DropPreviewPresenter : IDisposable
{
    private const string Area = "overlays";
    private const int BaseBorder = 2;

    private readonly ILog _log;
    private readonly LayeredOverlayWindow _window;
    private PreviewKey? _painted;
    private (Rect Rect, WindowId Anchor, PreviewKey Key)? _shown;

    public DropPreviewPresenter(ILog log)
    {
        ArgumentNullException.ThrowIfNull(log);
        _log = log;
        _window = new LayeredOverlayWindow(log, "drop preview");
    }

    public WindowId Handle => _window.Handle;

    public static int BorderFor(double scale) =>
        Math.Max(1, (int)Math.Round(BaseBorder * scale, MidpointRounding.AwayFromZero));

    // radius is already scaled (0 on Windows 10); argb is straight 0xAARRGGBB.
    public void Show(Rect rect, WindowId dragged, int radius, double scale, uint argb)
    {
        try
        {
            var key = new PreviewKey(rect.Width, rect.Height, radius, BorderFor(scale), argb);
            if (_shown == (rect, dragged, key))
                return;

            OverlayPainter? painter = _painted == key
                ? null
                : pixels => RingRasterizer.RasterizePreview(key.Width, key.Height, key.Radius, key.Argb, pixels, key.Border);

            if (_window.Show(rect, dragged, painter))
            {
                _painted = key;
                _shown = (rect, dragged, key);
            }
            else
            {
                _painted = null;
                _shown = null;
            }
        }
        catch (Exception ex)
        {
            _log.Error(Area, "drop preview update failed; hidden", ex);
            Hide();
        }
    }

    public void Hide()
    {
        _window.Hide();
        _shown = null;
    }

    public void MoveToDesktop(Guid desktopId)
    {
        _window.MoveToDesktop(desktopId);
        _shown = null;
    }

    public void Dispose() => _window.Dispose();

    private readonly record struct PreviewKey(int Width, int Height, int Radius, int Border, uint Argb);
}
