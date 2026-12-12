using Cdwm.Core.Geometry;

namespace Cdwm.Core.Workspaces;

public static class SpacePruning
{
    public static IReadOnlyDictionary<string, T> Prune<T>(
        IReadOnlyDictionary<string, T> saved,
        IReadOnlySet<Guid> existingDesktops)
    {
        ArgumentNullException.ThrowIfNull(saved);
        ArgumentNullException.ThrowIfNull(existingDesktops);

        var kept = new Dictionary<string, T>(StringComparer.Ordinal);
        foreach (var (key, value) in saved)
        {
            if (SpaceKey.TryParse(key, out var space) && existingDesktops.Contains(space.DesktopId))
                kept[key] = value;
        }

        return kept;
    }
}
