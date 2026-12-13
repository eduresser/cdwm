using Cdwm.Core.Input;
using Cdwm.Platform.Windows.Interop;

namespace Cdwm.Platform.Windows.Input;

// Plays Windows' own Win+Ctrl+arrow desktop switch. Win and Ctrl the user still holds are reused, not pressed again.
// A held Shift (from the move-window-and-follow chord) would turn it into another shortcut, so it is lifted around the
// arrow and put back in the same batch, before the user can release it.
internal static class WorkspaceShortcutInjector
{
    private const int MaxInputs = 10;

    public static unsafe bool Inject(int direction)
    {
        var arrow = direction < 0 ? VirtualKeys.Left : VirtualKeys.Right;
        var pressWin = !IsDown(VirtualKeys.LWin) && !IsDown(VirtualKeys.RWin);
        var pressCtrl = !IsDown(VirtualKeys.Control);
        var liftLeftShift = IsDown(VirtualKeys.LShift);
        var liftRightShift = IsDown(VirtualKeys.RShift);

        var inputs = stackalloc Native.INPUT[MaxInputs];
        uint count = 0;
        if (pressWin)
            inputs[count++] = KeyInput(VirtualKeys.LWin, Native.KEYEVENTF_EXTENDEDKEY);
        if (pressCtrl)
            inputs[count++] = KeyInput(VirtualKeys.LControl, 0);
        if (liftLeftShift)
            inputs[count++] = KeyInput(VirtualKeys.LShift, Native.KEYEVENTF_KEYUP);
        if (liftRightShift)
            inputs[count++] = KeyInput(VirtualKeys.RShift, Native.KEYEVENTF_KEYUP);
        inputs[count++] = KeyInput(arrow, Native.KEYEVENTF_EXTENDEDKEY);
        inputs[count++] = KeyInput(arrow, Native.KEYEVENTF_EXTENDEDKEY | Native.KEYEVENTF_KEYUP);
        if (liftLeftShift)
            inputs[count++] = KeyInput(VirtualKeys.LShift, 0);
        if (liftRightShift)
            inputs[count++] = KeyInput(VirtualKeys.RShift, 0);
        if (pressCtrl)
            inputs[count++] = KeyInput(VirtualKeys.LControl, Native.KEYEVENTF_KEYUP);
        if (pressWin)
            inputs[count++] = KeyInput(VirtualKeys.LWin, Native.KEYEVENTF_EXTENDEDKEY | Native.KEYEVENTF_KEYUP);

        return Native.SendInput(count, inputs, sizeof(Native.INPUT)) == count;
    }

    private static bool IsDown(ushort vk) => (Native.GetAsyncKeyState(vk) & 0x8000) != 0;

    private static Native.INPUT KeyInput(ushort vk, uint flags)
    {
        var input = default(Native.INPUT);
        input.type = Native.INPUT_KEYBOARD;
        input.u.ki.wVk = vk;
        input.u.ki.dwFlags = flags;
        input.u.ki.dwExtraInfo = MaskKeyInjector.Marker;
        return input;
    }
}
