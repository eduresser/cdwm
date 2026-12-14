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
// DisableOpenAnimation is an experiment read from the file only and never written: it turns off Windows' open
// animation of each new window, which plays where the app opened it before the window is moved to its slot.
public sealed record Settings(
    WorkspaceBehavior NewWorkspaceBehavior,
    bool ActiveHint,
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
    IReadOnlyDictionary<string, bool> SpaceTiling,
    bool DisableOpenAnimation = false)
{
    public static Settings Defaults { get; } = new(
        WorkspaceBehavior.Tiled,
        ActiveHint: true,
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

    public OutlineSettings Outline => new(ActiveHint, HintColor);
}
