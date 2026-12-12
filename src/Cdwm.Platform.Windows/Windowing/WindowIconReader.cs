using Cdwm.Core.Geometry;
using Cdwm.Core.Manager;
using Cdwm.Platform.Windows.Interop;

namespace Cdwm.Platform.Windows.Windowing;

public sealed class WindowIconReader
{
    private const string Area = "icons";
    private const uint TimeoutMs = 50;

    private readonly ILog _log;

    public WindowIconReader(ILog log)
    {
        ArgumentNullException.ThrowIfNull(log);
        _log = log;
    }

    // The HICON belongs to the window: copy it right away and never destroy it. 0 when the window has none.
    public nint SmallIcon(WindowId window)
    {
        var hwnd = (nint)window.Value;
        try
        {
            if (!Native.IsWindow(hwnd))
                return 0;

            foreach (var kind in (ReadOnlySpan<nint>)[Native.ICON_SMALL2, Native.ICON_SMALL, Native.ICON_BIG])
            {
                if (Native.SendMessageTimeoutW(hwnd, Native.WM_GETICON, kind, 0, Native.SMTO_ABORTIFHUNG, TimeoutMs, out var icon) != 0
                    && icon != 0)
                    return icon;
            }

            var classIcon = Native.GetClassLongPtrW(hwnd, Native.GCLP_HICONSM);
            return classIcon != 0 ? classIcon : Native.GetClassLongPtrW(hwnd, Native.GCLP_HICON);
        }
        catch (Exception ex)
        {
            _log.Error(Area, $"reading the icon of window {window} failed", ex);
            return 0;
        }
    }
}
