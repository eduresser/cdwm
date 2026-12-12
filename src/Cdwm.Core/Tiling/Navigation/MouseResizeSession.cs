using Cdwm.Core.Geometry;
using Cdwm.Core.Tiling.Sizing;

namespace Cdwm.Core.Tiling.Navigation;

// Every observed frame is measured against the slot at drag start, so the seams are rebuilt from the sizes
// they had then: dragging back undoes the move instead of compounding it.
public sealed class MouseResizeSession
{
    private const int Tolerance = 1;

    private static readonly Edge[] Edges = [Edge.Left, Edge.Right, Edge.Top, Edge.Bottom];

    private readonly Space _space;
    private readonly TilingTree _tree;
    private readonly Leaf _leaf;
    private readonly WindowId _window;
    private readonly Rect _start;
    private readonly Gaps _gaps;
    private readonly int _tabBarHeight;
    private readonly Dictionary<Edge, Seam> _seams = [];
    private readonly Dictionary<Group, int[]> _startSizes = [];
    private readonly Dictionary<Leaf, Rect> _placed = [];
    private bool _finished;

    private MouseResizeSession(Space space, Leaf leaf, WindowId window, Rect slotAtStart, Gaps gaps, int tabBarHeight)
    {
        _space = space;
        _tree = space.Tree;
        _leaf = leaf;
        _window = window;
        _start = slotAtStart;
        _gaps = gaps;
        _tabBarHeight = tabBarHeight;

        foreach (var edge in Edges)
        {
            if (Resizer.FindSeam(_tree, leaf, edge) is not { } seam)
                continue;
            _seams[edge] = seam;
            _startSizes.TryAdd(seam.Group, [.. seam.Group.Sizes]);
        }

        foreach (var placed in _tree.Root?.Leaves() ?? [])
            _placed[placed] = placed.LastRect;
    }

    public WindowId Window => _window;

    // The caller lays the space out first so every slot's LastRect is what is on screen.
    public static MouseResizeSession? Begin(Space space, WindowId window, Rect slotAtStart, Gaps gaps, int tabBarHeight)
    {
        ArgumentNullException.ThrowIfNull(space);
        if (!space.TilingEnabled || space.Tree.LeafOf(window) is not { } leaf)
            return null;
        return new MouseResizeSession(space, leaf, window, slotAtStart, gaps, tabBarHeight);
    }

    // Returns the windows whose slots changed since the previous update; the dragged window is never among them.
    public IReadOnlyList<WindowId> Update(Rect observedVisible, ConstraintStore minimums, Rect area)
    {
        ArgumentNullException.ThrowIfNull(minimums);
        if (_finished || !ReferenceEquals(_space.Tree, _tree) || !_tree.Contains(_leaf))
            return [];

        foreach (var (group, sizes) in _startSizes)
        {
            if (!_tree.Contains(group) || group.Sizes.Count != sizes.Length)
                return [];
        }

        foreach (var (group, sizes) in _startSizes)
        {
            group.Sizes.Clear();
            group.Sizes.AddRange(sizes);
        }

        foreach (var (edge, seam) in _seams)
            Move(seam, edge, observedVisible.EdgeCoordinate(edge) - _start.EdgeCoordinate(edge), minimums);

        var changed = new List<WindowId>();
        foreach (var (leaf, rect) in _tree.Layout(area, _gaps))
        {
            if (_placed.TryGetValue(leaf, out var was) && was == rect)
                continue;
            _placed[leaf] = rect;
            changed.AddRange(leaf.Windows.Where(window => window != _window));
        }

        return changed;
    }

    // The tree keeps the last seam positions; the caller lays out and places the whole space once.
    public void Finish() => _finished = true;

    private void Move(Seam seam, Edge edge, int delta, ConstraintStore minimums)
    {
        if (Math.Abs(delta) <= Tolerance)
            return;

        var grow = edge is Edge.Right or Edge.Bottom ? delta > 0 : delta < 0;
        var shrink = grow ? seam.Neighbour : seam.Index;
        var min = Clamp.MinAlong(_tree, seam.Group.Children[shrink], seam.Group.Axis, _gaps, minimums, _tabBarHeight);
        var room = Math.Max(0, seam.Group.Sizes[shrink] - min);
        Resizer.MoveSeam(seam, grow, Math.Min(Math.Abs(delta), room));
    }
}
