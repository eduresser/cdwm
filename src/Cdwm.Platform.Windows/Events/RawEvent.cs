using Cdwm.Core.Geometry;
using Cdwm.Platform.Windows.Interop;

namespace Cdwm.Platform.Windows.Events;

public enum RawEventKind : byte
{
    Foreground,
    MoveSizeStart,
    MoveSizeEnd,
    MinimizeStart,
    MinimizeEnd,
    Create,
    Destroy,
    Show,
    Hide,
    LocationChange,
    NameChange,
    Cloaked,
    Uncloaked,

    // Not a WinEvent: display, work-area or DPI change seen by the source's hidden window. Window is default.
    DisplayChanged,
}

// Copied as-is from the hook callback; the host reads snapshots later on its own thread.
public readonly record struct RawEvent(RawEventKind Kind, WindowId Window, long TickMs)
{
    internal static bool TryKindOf(uint winEvent, out RawEventKind kind)
    {
        switch (winEvent)
        {
            case Native.EVENT_SYSTEM_FOREGROUND: kind = RawEventKind.Foreground; return true;
            case Native.EVENT_SYSTEM_MOVESIZESTART: kind = RawEventKind.MoveSizeStart; return true;
            case Native.EVENT_SYSTEM_MOVESIZEEND: kind = RawEventKind.MoveSizeEnd; return true;
            case Native.EVENT_SYSTEM_MINIMIZESTART: kind = RawEventKind.MinimizeStart; return true;
            case Native.EVENT_SYSTEM_MINIMIZEEND: kind = RawEventKind.MinimizeEnd; return true;
            case Native.EVENT_OBJECT_CREATE: kind = RawEventKind.Create; return true;
            case Native.EVENT_OBJECT_DESTROY: kind = RawEventKind.Destroy; return true;
            case Native.EVENT_OBJECT_SHOW: kind = RawEventKind.Show; return true;
            case Native.EVENT_OBJECT_HIDE: kind = RawEventKind.Hide; return true;
            case Native.EVENT_OBJECT_LOCATIONCHANGE: kind = RawEventKind.LocationChange; return true;
            case Native.EVENT_OBJECT_NAMECHANGE: kind = RawEventKind.NameChange; return true;
            case Native.EVENT_OBJECT_CLOAKED: kind = RawEventKind.Cloaked; return true;
            case Native.EVENT_OBJECT_UNCLOAKED: kind = RawEventKind.Uncloaked; return true;
            default: kind = default; return false;
        }
    }
}
