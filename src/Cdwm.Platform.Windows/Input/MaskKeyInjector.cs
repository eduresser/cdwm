using Cdwm.Core.Input;
using Cdwm.Platform.Windows.Interop;

namespace Cdwm.Platform.Windows.Input;

// A neutral key between the chord and the Win/Alt release keeps Start and the menu bar from opening.
internal static class MaskKeyInjector
{
    public const nuint Marker = 0x4344574D;

    public static bool IsOurs(nuint extraInfo) => extraInfo == Marker;

    public static unsafe bool Inject()
    {
        var inputs = stackalloc Native.INPUT[2];
        inputs[0] = KeyInput(0);
        inputs[1] = KeyInput(Native.KEYEVENTF_KEYUP);
        return Native.SendInput(2, inputs, sizeof(Native.INPUT)) == 2;
    }

    // Win+Tab typed by the shell itself: the Task View opens and stays open after Win is released.
    public static unsafe bool InjectWinTab()
    {
        var inputs = stackalloc Native.INPUT[4];
        inputs[0] = KeyInput(0, VirtualKeys.LWin);
        inputs[1] = KeyInput(0, VirtualKeys.Tab);
        inputs[2] = KeyInput(Native.KEYEVENTF_KEYUP, VirtualKeys.Tab);
        inputs[3] = KeyInput(Native.KEYEVENTF_KEYUP, VirtualKeys.LWin);
        return Native.SendInput(4, inputs, sizeof(Native.INPUT)) == 4;
    }

    public static unsafe bool InjectEscape()
    {
        var inputs = stackalloc Native.INPUT[2];
        inputs[0] = KeyInput(0, VirtualKeys.Escape);
        inputs[1] = KeyInput(Native.KEYEVENTF_KEYUP, VirtualKeys.Escape);
        return Native.SendInput(2, inputs, sizeof(Native.INPUT)) == 2;
    }

    private static Native.INPUT KeyInput(uint flags, ushort vk = VirtualKeys.MaskKey)
    {
        var input = default(Native.INPUT);
        input.type = Native.INPUT_KEYBOARD;
        input.u.ki.wVk = vk;
        input.u.ki.dwFlags = flags;
        input.u.ki.dwExtraInfo = Marker;
        return input;
    }
}
