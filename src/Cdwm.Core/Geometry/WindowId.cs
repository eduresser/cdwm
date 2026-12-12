namespace Cdwm.Core.Geometry;

public readonly record struct WindowId(long Value)
{
    public override string ToString() => $"0x{Value:X}";
}
