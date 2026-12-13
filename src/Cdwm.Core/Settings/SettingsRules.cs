using Cdwm.Core.Geometry;

namespace Cdwm.Core.Settings;

public static class SettingsRules
{
    public const int MinThickness = 1;
    public const int MaxThickness = 64;
    public const int MinRadius = 0;
    public const int MaxRadius = 32;
    public const int MinGap = 0;
    public const int MaxGap = 500;
    public const int MinTabBarHeight = 20;
    public const int MaxTabBarHeight = 64;
    public const int MinAnimationDuration = 0;
    public const int MaxAnimationDuration = 1000;

    public static Settings Normalize(Settings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var thickness = Math.Clamp(settings.HintThickness, MinThickness, MaxThickness);
        return settings with
        {
            NewWorkspaceBehavior = Enum.IsDefined(settings.NewWorkspaceBehavior)
                ? settings.NewWorkspaceBehavior
                : WorkspaceBehavior.Tiled,
            HintThickness = thickness,
            HintRadius = Math.Clamp(settings.HintRadius, MinRadius, MaxRadius),
            HintColor = settings.HintColor is { } color ? 0xFF000000u | color : null,
            GapInner = CoupledGap(settings.ActiveHint, thickness, Math.Clamp(settings.GapInner, MinGap, MaxGap)),
            GapOuter = Math.Clamp(settings.GapOuter, MinGap, MaxGap),
            TabBarHeight = Math.Clamp(settings.TabBarHeight, MinTabBarHeight, MaxTabBarHeight),
            AnimationDuration = Math.Clamp(settings.AnimationDuration, MinAnimationDuration, MaxAnimationDuration),
            Launch = settings.Launch ?? Settings.Defaults.Launch,
            SpaceTiling = settings.SpaceTiling ?? Settings.Defaults.SpaceTiling,
        };
    }

    public static Settings WithNewWorkspaceBehavior(Settings settings, WorkspaceBehavior behavior) =>
        Normalize(settings with { NewWorkspaceBehavior = behavior });

    public static Settings WithActiveHint(Settings settings, bool on) =>
        Normalize(settings with { ActiveHint = on });

    // Lowering the thickness never lowers the gap; raising it pushes the gap up while the hint is on.
    public static Settings WithThickness(Settings settings, int thickness) =>
        Normalize(settings with { HintThickness = thickness });

    public static Settings WithRadius(Settings settings, int radius) =>
        Normalize(settings with { HintRadius = radius });

    public static Settings WithHintColor(Settings settings, uint? color) =>
        Normalize(settings with { HintColor = color });

    public static Settings WithGapInner(Settings settings, int gap) =>
        Normalize(settings with { GapInner = gap });

    public static Settings WithGapOuter(Settings settings, int gap) =>
        Normalize(settings with { GapOuter = gap });

    public static Settings WithSpaceTiling(Settings settings, SpaceKey space, bool tiling)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var spaces = new Dictionary<string, bool>(settings.SpaceTiling, StringComparer.Ordinal)
        {
            [space.ToSettingsKey()] = tiling,
        };
        return settings with { SpaceTiling = spaces };
    }

    private static int CoupledGap(bool activeHint, int thickness, int gap) =>
        activeHint ? Math.Max(gap, thickness) : gap;
}
