using Cdwm.Core.Windows;

namespace Cdwm.Core.Workspaces;

public static class WorkspaceOccupancy
{
    public static IReadOnlySet<Guid> From(
        IEnumerable<(Guid Desktop, WindowDisposition Disposition, bool Minimized)> windows)
    {
        ArgumentNullException.ThrowIfNull(windows);

        var occupied = new HashSet<Guid>();
        foreach (var (desktop, disposition, _) in windows)
        {
            if (disposition != WindowDisposition.Ignore)
                occupied.Add(desktop);
        }

        return occupied;
    }
}
