using Cdwm.Core.Geometry;
using Cdwm.Core.Manager;
using Cdwm.Core.Overlays;

namespace Cdwm.Platform.Windows.Overlays;

// Two ring windows because swap mode marks two nodes. UI thread only.
public sealed class OutlinePresenter : IDisposable
{
    private const string Area = "overlays";

    private readonly ILog _log;
    private readonly LayeredOverlayWindow[] _windows;
    private readonly RingBitmapKey?[] _painted = new RingBitmapKey?[2];
    private OutlinePlan? _shown;

    public OutlinePresenter(ILog log)
    {
        ArgumentNullException.ThrowIfNull(log);
        _log = log;
        _windows = [new LayeredOverlayWindow(log, "outline ring 1", aboveAnchor: true), new LayeredOverlayWindow(log, "outline ring 2", aboveAnchor: true)];
    }

    public IReadOnlyList<WindowId> Handles => [_windows[0].Handle, _windows[1].Handle];

    public void Apply(in OutlinePlan plan)
    {
        if (_shown == plan)
            return;

        try
        {
            var ok = Apply(0, plan.First) & Apply(1, plan.Second);
            _shown = ok ? plan : null;
        }
        catch (Exception ex)
        {
            _log.Error(Area, "outline update failed; hidden", ex);
            Hide();
        }
    }

    public void Hide()
    {
        for (var i = 0; i < _windows.Length; i++)
            _windows[i].Hide();
        _shown = OutlinePlan.Hidden;
    }

    public void MoveToDesktop(Guid desktopId)
    {
        foreach (var window in _windows)
            window.MoveToDesktop(desktopId);
        // A moved window may come back on the new desktop at a different z position.
        _shown = null;
    }

    public void Dispose()
    {
        foreach (var window in _windows)
            window.Dispose();
    }

    private bool Apply(int index, Ring? ring)
    {
        var window = _windows[index];
        if (ring is not { } r)
        {
            window.Hide();
            return true;
        }

        var key = RingBitmapKey.From(r);
        OverlayPainter? painter = _painted[index] == key
            ? null
            : pixels => RingRasterizer.Rasterize(
                r.Outer.Width, r.Outer.Height, r.Stroke, r.OuterRadius, r.SquareTop, r.Argb, pixels);

        if (window.Show(r.Outer, r.Anchor, painter))
        {
            _painted[index] = key;
            return true;
        }

        _painted[index] = null;
        return false;
    }
}
