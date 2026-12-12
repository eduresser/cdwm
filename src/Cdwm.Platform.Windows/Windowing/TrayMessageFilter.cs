using System.Runtime.InteropServices;
using Cdwm.Platform.Windows.Interop;

namespace Cdwm.Platform.Windows.Windowing;

public static class TrayMessageFilter
{
    public const string TaskbarCreatedMessageName = "TaskbarCreated";

    // An elevated process does not receive messages from the non-elevated Explorer unless UIPI lets them through.
    public static bool AllowTrayMessages(nint messageWindow, uint callbackMessage, Action<string>? log = null)
    {
        try
        {
            var taskbarCreated = Native.RegisterWindowMessageW(TaskbarCreatedMessageName);
            if (taskbarCreated == 0)
            {
                log?.Invoke($"tray: RegisterWindowMessage(TaskbarCreated) failed, error {Marshal.GetLastPInvokeError()}");
                return false;
            }

            return Allow(messageWindow, callbackMessage, log) & Allow(messageWindow, taskbarCreated, log);
        }
        catch (Exception ex)
        {
            log?.Invoke($"tray: message filter setup failed: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    private static bool Allow(nint hwnd, uint message, Action<string>? log)
    {
        var filter = new Native.CHANGEFILTERSTRUCT { cbSize = (uint)Marshal.SizeOf<Native.CHANGEFILTERSTRUCT>() };
        if (Native.ChangeWindowMessageFilterEx(hwnd, message, Native.MSGFLT_ALLOW, ref filter))
            return true;

        log?.Invoke($"tray: ChangeWindowMessageFilterEx(0x{message:X}) failed, error {Marshal.GetLastPInvokeError()}");
        return false;
    }
}
