namespace Cdwm.Core.Windows;

// Values mirror Win32 WS_* so the platform reader can cast the raw style bits.
[Flags]
public enum WindowStyles : uint
{
    None = 0,
    Child = 0x40000000,
    Visible = 0x10000000,
    Caption = 0x00C00000,
    ThickFrame = 0x00040000,
    Popup = 0x80000000,
    SysMenu = 0x00080000,
    MinimizeBox = 0x00020000,
    MaximizeBox = 0x00010000,
}

// Values mirror Win32 WS_EX_*.
[Flags]
public enum WindowExStyles : uint
{
    None = 0,
    ToolWindow = 0x80,
    NoActivate = 0x08000000,
    Layered = 0x80000,
    DlgModalFrame = 0x1,
    AppWindow = 0x40000,
    Topmost = 0x8,
    WindowEdge = 0x100,
    Transparent = 0x20,
}

// Values mirror DWM_CLOAKED_*.
[Flags]
public enum CloakState
{
    None = 0,
    App = 0x1,
    Shell = 0x2,
    Inherited = 0x4,
}
