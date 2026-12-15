using Cdwm.Core.Geometry;

namespace Cdwm.Core.Input;

public static class VirtualKeys
{
    public const ushort Shift = 0x10;
    public const ushort Control = 0x11;
    public const ushort Menu = 0x12;
    public const ushort Tab = 0x09;
    public const ushort Escape = 0x1B;
    public const ushort Space = 0x20;
    public const ushort Left = 0x25;
    public const ushort Up = 0x26;
    public const ushort Right = 0x27;
    public const ushort Down = 0x28;
    public const ushort D0 = 0x30;
    public const ushort D9 = 0x39;
    public const ushort A = 0x41;
    public const ushort LWin = 0x5B;
    public const ushort RWin = 0x5C;
    public const ushort NumPad0 = 0x60;
    public const ushort NumPad9 = 0x69;
    public const ushort LShift = 0xA0;
    public const ushort RShift = 0xA1;
    public const ushort LControl = 0xA2;
    public const ushort RControl = 0xA3;
    public const ushort LMenu = 0xA4;
    public const ushort RMenu = 0xA5;
    public const ushort OemComma = 0xBC;
    public const ushort OemPeriod = 0xBE;
    public const ushort MaskKey = 0xE8;

    public static ushort Letter(char c) => (ushort)(char.ToUpperInvariant(c) - 'A' + A);

    public static Modifiers ModifierOf(ushort vk) => vk switch
    {
        LWin or RWin => Modifiers.Super,
        Shift or LShift or RShift => Modifiers.Shift,
        Control or LControl or RControl => Modifiers.Ctrl,
        Menu or LMenu or RMenu => Modifiers.Alt,
        _ => Modifiers.None,
    };

    public static bool IsModifier(ushort vk) => ModifierOf(vk) != Modifiers.None;

    public static bool TryGetArrow(ushort vk, out Direction direction)
    {
        switch (vk)
        {
            case Left: direction = Direction.Left; return true;
            case Right: direction = Direction.Right; return true;
            case Up: direction = Direction.Up; return true;
            case Down: direction = Direction.Down; return true;
            default: direction = default; return false;
        }
    }

    public static bool TryGetDigit(ushort vk, out int digit)
    {
        if (vk is >= D0 and <= D9)
        {
            digit = vk - D0;
            return true;
        }

        if (vk is >= NumPad0 and <= NumPad9)
        {
            digit = vk - NumPad0;
            return true;
        }

        digit = 0;
        return false;
    }
}
