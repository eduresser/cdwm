using System.Runtime.InteropServices;
using Cdwm.Core.Geometry;
using Cdwm.Core.Manager;
using Cdwm.Platform.Windows.Interop;

namespace Cdwm.Platform.Windows.Windowing;

// komorebi's route past the foreground lock. Success here only means the request was made: the next foreground
// event is the confirmation.
public sealed class Focuser
{
    private const string Area = "focus";

    private const uint RaiseFlags = Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_ASYNCWINDOWPOS;

    private readonly ILog _log;

    public Focuser(ILog log)
    {
        ArgumentNullException.ThrowIfNull(log);
        _log = log;
    }

    // A second launch holds the foreground right the running instance needs to show its panel focused.
    public static bool LendForegroundToAnyProcess() => Native.AllowSetForegroundWindow(Native.ASFW_ANY);

    public bool Focus(WindowId window)
    {
        var hwnd = (nint)window.Value;
        try
        {
            if (!Native.IsWindow(hwnd))
                return false;

            if (Native.IsIconic(hwnd))
                Native.ShowWindowAsync(hwnd, Native.SW_RESTORE);

            if (!SendEmptyMouseInput())
                _log.Warn(Area, $"empty input before focusing window {window} was blocked (error {Marshal.GetLastPInvokeError()})");

            Native.SetWindowPos(hwnd, Native.HWND_TOP, 0, 0, 0, 0, RaiseFlags | Native.SWP_SHOWWINDOW);
            if (Native.SetForegroundWindow(hwnd))
                return true;

            if (Native.IsWindow(hwnd))
                _log.Warn(Area, $"foreground request for window {window} was refused");
            return false;
        }
        catch (Exception ex)
        {
            _log.Error(Area, $"focusing window {window} failed", ex);
            return false;
        }
    }

    public bool Raise(WindowId window)
    {
        var hwnd = (nint)window.Value;
        try
        {
            return Native.IsWindow(hwnd)
                && Native.SetWindowPos(hwnd, Native.HWND_TOP, 0, 0, 0, 0, RaiseFlags | Native.SWP_NOACTIVATE);
        }
        catch (Exception ex)
        {
            _log.Error(Area, $"raising window {window} failed", ex);
            return false;
        }
    }

    // Windows lets the process that received the last input event take the foreground.
    private static unsafe bool SendEmptyMouseInput()
    {
        var input = new Native.INPUT { type = Native.INPUT_MOUSE };
        return Native.SendInput(1, &input, sizeof(Native.INPUT)) == 1;
    }
}
