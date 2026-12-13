using Cdwm.Core.Input;
using Cdwm.Platform.Windows.Interop;

namespace Cdwm.Platform.Windows.Input;

// Plays Windows' own Win+Ctrl+arrow desktop switch. Modifiers the user still holds are reused, not pressed again.
internal static class WorkspaceShortcutInjector
{
    private const int MaxInputs = 6;

    public static unsafe bool Inject(int direction)
    {
        var arrow = direction < 0 ? VirtualKeys.Left : VirtualKeys.Right;
        var pressWin = !IsDown(VirtualKeys.LWin) && !IsDown(VirtualKeys.RWin);
        var pressCtrl = !IsDown(VirtualKeys.Control);

        var inputs = stackalloc Native.INPUT[MaxInputs];
        uint count = 0;
        if (pressWin)
            inputs[count++] = KeyInput(VirtualKeys.LWin, Native.KEYEVENTF_EXTENDEDKEY);
        if (pressCtrl)
            inputs[count++] = KeyInput(VirtualKeys.LControl, 0);
        inputs[count++] = KeyInput(arrow, Native.KEYEVENTF_EXTENDEDKEY);
        inputs[count++] = KeyInput(arrow, Native.KEYEVENTF_EXTENDEDKEY | Native.KEYEVENTF_KEYUP);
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
