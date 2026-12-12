namespace Cdwm.Core.Input;

public readonly record struct KeyEvent(ushort Vk, bool IsUp, bool IsInjectedByCdwm, long TimestampMs);
