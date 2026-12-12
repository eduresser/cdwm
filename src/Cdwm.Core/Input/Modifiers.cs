namespace Cdwm.Core.Input;

[Flags]
public enum Modifiers : byte
{
    None = 0,
    Super = 1,
    Shift = 2,
    Ctrl = 4,
    Alt = 8,
}
