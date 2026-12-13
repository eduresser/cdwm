using Cdwm.Core.Geometry;
using Cdwm.Core.Input;
using Cdwm.Core.Overlays;

namespace Cdwm.Core.Settings;

public enum WorkspaceBehavior
{
    Tiled,
    Floating,
}

// HintColor is 0xFFRRGGBB; null follows the Windows accent. SpaceTiling is keyed by SpaceKey.ToSettingsKey().
public sealed record Settings(
    WorkspaceBehavior NewWorkspaceBehavior,
    bool ActiveHint,
    int HintThickness,
    int HintRadius,
    uint? HintColor,
    int GapInner,
    int GapOuter,
    bool TabBar,
    int TabBarHeight,
    bool DropPreview,
    bool Animations,
    int AnimationDuration,
    bool TaskbarAllWorkspaces,
    LaunchOverrides Launch,
    IReadOnlyDictionary<string, bool> SpaceTiling)
{
    public static Settings Defaults { get; } = new(
        WorkspaceBehavior.Tiled,
        ActiveHint: true,
        HintThickness: 2,
        HintRadius: 6,
        HintColor: null,
        GapInner: 8,
        GapOuter: 0,
        TabBar: true,
        TabBarHeight: 28,
        DropPreview: true,
        Animations: true,
        AnimationDuration: 350,
        TaskbarAllWorkspaces: true,
        LaunchOverrides.None,
        new Dictionary<string, bool>(StringComparer.Ordinal));

    public bool DefaultTiling => NewWorkspaceBehavior == WorkspaceBehavior.Tiled;

    public bool TilingFor(SpaceKey space) =>
        SpaceTiling.TryGetValue(space.ToSettingsKey(), out var tiling) ? tiling : DefaultTiling;

    public bool AnimationsOn => Animations && AnimationDuration > 0;

    public OutlineSettings Outline => new(ActiveHint, HintThickness, HintRadius, HintColor);
}
