using Cdwm.Core.Geometry;

namespace Cdwm.Core.Input;

public readonly record struct KeyAction(ActionKind Kind, Direction Direction = default, int Number = 0, int AmountPx = 0);
