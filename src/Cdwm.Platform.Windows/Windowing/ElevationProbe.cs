using Cdwm.Platform.Windows.Interop;

namespace Cdwm.Platform.Windows.Windowing;

public static class ElevationProbe
{
    private static readonly Lazy<bool> Self = new(() => IsElevated(Native.GetCurrentProcess()) ?? false);

    // Unknown counts as not elevated: elevated windows then stay ignored, which is the safe side.
    public static bool IsCdwmElevated => Self.Value;

    public static bool? IsProcessElevated(uint processId)
    {
        var process = Native.OpenProcess(Native.PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
        if (process == 0)
            return null;
        try
        {
            return IsElevated(process);
        }
        finally
        {
            Native.CloseHandle(process);
        }
    }

    internal static bool? IsElevated(nint processHandle)
    {
        if (!Native.OpenProcessToken(processHandle, Native.TOKEN_QUERY, out var token))
            return null;
        try
        {
            if (!Native.GetTokenInformation(
                    token, Native.TokenElevation, out var elevation,
                    (uint)sizeof(uint), out _))
                return null;
            return elevation.TokenIsElevated != 0;
        }
        finally
        {
            Native.CloseHandle(token);
        }
    }
}
