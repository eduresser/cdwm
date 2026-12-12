namespace Cdwm.Core.Geometry;

public enum Axis
{
    Row,
    Column,
}

public static class AxisExtensions
{
    public static Axis Other(this Axis axis) => axis == Axis.Row ? Axis.Column : Axis.Row;
}
