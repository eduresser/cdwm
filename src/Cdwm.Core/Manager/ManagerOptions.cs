namespace Cdwm.Core.Manager;

public sealed record ManagerOptions(
    TimeSpan ReconcileInterval,
    TimeSpan DriftDebounce,
    TimeSpan EchoWindow,
    TimeSpan StaleGrab,
    TimeSpan FirstPlacementCheck,
    TimeSpan DpiReplace,
    TimeSpan DesktopSettle,
    TimeSpan ResizeFollow,
    TimeSpan SwitchOutlineTimeout,
    TimeSpan LandingCheck)
{
    public static ManagerOptions Default { get; } = new(
        ReconcileInterval: TimeSpan.FromMilliseconds(1500),
        DriftDebounce: TimeSpan.FromMilliseconds(120),
        EchoWindow: TimeSpan.FromSeconds(1),
        StaleGrab: TimeSpan.FromSeconds(1),
        FirstPlacementCheck: TimeSpan.FromMilliseconds(400),
        DpiReplace: TimeSpan.FromMilliseconds(100),
        DesktopSettle: TimeSpan.FromMilliseconds(600),
        ResizeFollow: TimeSpan.FromMilliseconds(33),
        SwitchOutlineTimeout: TimeSpan.FromMilliseconds(1500),
        LandingCheck: TimeSpan.FromMilliseconds(150));

    public void Validate()
    {
        Positive(ReconcileInterval, nameof(ReconcileInterval));
        Positive(DriftDebounce, nameof(DriftDebounce));
        Positive(EchoWindow, nameof(EchoWindow));
        Positive(StaleGrab, nameof(StaleGrab));
        Positive(FirstPlacementCheck, nameof(FirstPlacementCheck));
        Positive(DpiReplace, nameof(DpiReplace));
        Positive(DesktopSettle, nameof(DesktopSettle));
        Positive(ResizeFollow, nameof(ResizeFollow));
        Positive(SwitchOutlineTimeout, nameof(SwitchOutlineTimeout));
        Positive(LandingCheck, nameof(LandingCheck));
    }

    private static void Positive(TimeSpan value, string name)
    {
        if (value <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(name, value, $"Manager option {name} must be a positive duration.");
        }
    }
}
