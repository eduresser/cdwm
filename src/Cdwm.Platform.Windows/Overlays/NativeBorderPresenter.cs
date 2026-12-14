using Cdwm.Core.Geometry;
using Cdwm.Core.Manager;
using Cdwm.Core.Overlays;
using Cdwm.Platform.Windows.Interop;

namespace Cdwm.Platform.Windows.Overlays;

// Windows 11 only. Colours the 1 px border DWM draws on each window, so the hint is part of the window itself.
// A window that closed or that DWM gives no border to just ignores the call. UI thread only.
public sealed class NativeBorderPresenter : IDisposable
{
    private const string Area = "overlays";

    private readonly ILog _log;
    private readonly HashSet<WindowId> _refused = [];
    private BorderPlan _shown = BorderPlan.Hidden;

    public NativeBorderPresenter(ILog log)
    {
        ArgumentNullException.ThrowIfNull(log);
        _log = log;
    }

    public void Apply(in BorderPlan plan)
    {
        if (_shown == plan)
            return;

        foreach (var window in _shown.Windows)
        {
            if (!plan.Windows.Contains(window))
                Paint(window, Native.DWMWA_COLOR_DEFAULT);
        }

        var color = ToColorRef(plan.Argb);
        foreach (var window in plan.Windows)
        {
            if (_shown.Argb != plan.Argb || !_shown.Windows.Contains(window))
                Paint(window, color);
        }

        _shown = plan;
    }

    // Borders left coloured would outlive CDWM until each window closes.
    public void Hide() => Apply(BorderPlan.Hidden);

    public void Dispose() => Hide();

    private unsafe void Paint(WindowId window, uint colorRef)
    {
        var hr = Native.DwmSetWindowAttribute(
            (nint)window.Value, Native.DWMWA_BORDER_COLOR, &colorRef, sizeof(uint));
        if (hr < 0 && _refused.Add(window))
            _log.Info(Area, $"border colour refused for {window} (0x{hr:X8})");
    }

    // COLORREF is 0x00BBGGRR.
    private static uint ToColorRef(uint argb) =>
        ((argb & 0xFF) << 16) | (argb & 0xFF00) | ((argb >> 16) & 0xFF);
}
