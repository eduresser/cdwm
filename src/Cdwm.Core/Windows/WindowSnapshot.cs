using Cdwm.Core.Geometry;

namespace Cdwm.Core.Windows;

// Max is default (0x0) when the maximum is unknown.
public readonly record struct SizeLimits(Size Min, Size Max);

// The window's DWM corner preference (Windows 11); values match DWM_WINDOW_CORNER_PREFERENCE.
public enum CornerStyle
{
    Default = 0,
    DoNotRound = 1,
    Round = 2,
    RoundSmall = 3,
}

public sealed record WindowSnapshot(
    WindowId Id,
    string ClassName,
    string ProcessName,
    string? HostedProcessName,
    string Title,
    WindowStyles Style,
    WindowExStyles ExStyle,
    WindowId? Owner,
    bool IsTopLevel,
    CloakState Cloak,
    bool IsMinimized,
    bool IsMaximized,
    Rect VisibleFrame,
    Rect MonitorBounds,
    SizeLimits? DeclaredLimits,
    bool? IsElevated,
    bool IsOwnProcess,
    CornerStyle Corner = CornerStyle.Default)
{
    // Store apps run inside ApplicationFrameHost; rules must see the hosted app instead.
    public string RuleProcessName =>
        HostedProcessName is { Length: > 0 } hosted
        && string.Equals(ClassName, "ApplicationFrameWindow", StringComparison.Ordinal)
        && string.Equals(ProcessName, "ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase)
            ? hosted
            : ProcessName;
}
