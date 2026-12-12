namespace Cdwm.Core.Input;

public readonly record struct KeyDecision(bool Swallow, bool InjectMaskFirst)
{
    public static KeyDecision Pass => default;
    public static KeyDecision Swallowed => new(true, false);
    public static KeyDecision MaskThenPass => new(false, true);
}
