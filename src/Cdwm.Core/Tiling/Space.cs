using Cdwm.Core.Geometry;

namespace Cdwm.Core.Tiling;

public enum FloatingToggle
{
    None,
    Floated,
    Tiled,
}

// Minimized and maximized (or fullscreen) windows stay members of the space but are out of the tree; those
// that were tiled keep their RestoreMemory until they come back.
public sealed class Space
{
    private static readonly Gaps NoGaps = new(0, 0);

    private readonly Func<WindowId, Rect, Size> _firstFloatSize;
    private readonly HashSet<WindowId> _minimized = [];
    private readonly HashSet<WindowId> _maximized = [];

    public Space(SpaceKey key, bool tilingEnabled, Func<WindowId, Rect, Size> firstFloatSize)
    {
        Key = key;
        TilingEnabled = tilingEnabled;
        Tree = new TilingTree(key);
        _firstFloatSize = firstFloatSize;
    }

    public SpaceKey Key { get; }

    public TilingTree Tree { get; private set; }

    public bool TilingEnabled { get; private set; }

    public HashSet<WindowId> Floating { get; } = [];

    public FocusHistory Focus { get; } = new();

    public Node? Selection { get; set; }

    public FloatingMemory FloatingRects { get; } = new();

    public Dictionary<WindowId, RestoreMemory> Restore { get; } = [];

    public bool IsMinimized(WindowId window) => _minimized.Contains(window);

    public bool IsMaximized(WindowId window) => _maximized.Contains(window);

    // The most recently focused window that is tiled here: where a new window splits.
    public WindowId? Anchor(WindowId? except = null) =>
        Focus.MostRecent(window => window != except && Tree.LeafOf(window) is not null);

    public FloatingToggle ToggleFloating(WindowId window, Rect area)
    {
        if (!TilingEnabled || _minimized.Contains(window))
            return FloatingToggle.None;

        // The window-manager un-maximizes the window as part of the toggle.
        _maximized.Remove(window);

        var tiled = Tree.LeafOf(window) is not null || Restore.ContainsKey(window);
        if (Floating.Remove(window) || !tiled)
        {
            Tree.Insert(window, Anchor(window), area);
            return FloatingToggle.Tiled;
        }

        Tree.Remove(window);
        Restore.Remove(window);
        DropStaleSelection();
        Floating.Add(window);
        if (!FloatingRects.TryGet(window, out _))
            FloatingRects.Remember(window, Centred(_firstFloatSize(window, area), area));
        return FloatingToggle.Floated;
    }

    public void NoteFloatingMoved(WindowId window, Rect rect)
    {
        if (Floating.Contains(window) && !IsOut(window))
            FloatingRects.Remember(window, rect);
    }

    public bool SetTiling(bool on, Rect area, Func<WindowId, bool> alwaysFloats)
    {
        if (on == TilingEnabled)
            return false;

        if (on)
            TileAll(area, alwaysFloats);
        else
            FloatAll(area);

        TilingEnabled = on;
        return true;
    }

    public void Minimize(WindowId window)
    {
        if (_minimized.Add(window))
            Leave(window);
    }

    public void Unminimize(WindowId window, Rect area)
    {
        if (_minimized.Remove(window))
            Return(window, area);
    }

    public void Maximize(WindowId window)
    {
        if (_maximized.Add(window))
            Leave(window);
    }

    public void Unmaximize(WindowId window, Rect area)
    {
        if (_maximized.Remove(window))
            Return(window, area);
    }

    // The window closed or left the space: nothing about it is kept.
    public void Remove(WindowId window)
    {
        Tree.Remove(window);
        DropStaleSelection();
        Floating.Remove(window);
        FloatingRects.Forget(window);
        Focus.Remove(window);
        Restore.Remove(window);
        _minimized.Remove(window);
        _maximized.Remove(window);
    }

    private bool IsOut(WindowId window) => _minimized.Contains(window) || _maximized.Contains(window);

    private void Leave(WindowId window)
    {
        if (Tree.LeafOf(window) is null)
            return;

        Restore[window] = Tree.Remove(window);
        DropStaleSelection();
    }

    private void Return(WindowId window, Rect area)
    {
        if (IsOut(window) || !Restore.Remove(window, out var memory))
            return;

        if (TilingEnabled)
            Tree.Restore(window, memory, Anchor(window), area);
        else
            Floating.Add(window);
    }

    // Nothing may be lost: a window that never floated stays where it is now.
    private void FloatAll(Rect area)
    {
        foreach (var leaf in Tree.Root?.Leaves().ToList() ?? [])
        {
            foreach (var window in leaf.Windows)
            {
                if (!FloatingRects.TryGet(window, out _))
                    FloatingRects.Remember(window, leaf.LastRect.IsEmpty ? area : leaf.LastRect);
                Floating.Add(window);
            }
        }

        // Out-of-tree windows come back floating; their saved slots belonged to the discarded tree.
        foreach (var window in Restore.Keys)
            Floating.Add(window);
        Restore.Clear();

        Tree = new TilingTree(Key);
        Selection = null;
    }

    // Least recent first, so the most recent window ends up anchoring the last split.
    private void TileAll(Rect area, Func<WindowId, bool> alwaysFloats)
    {
        var order = Floating
            .Where(window => !alwaysFloats(window))
            .OrderByDescending(window => Focus.IndexOf(window) is var index and >= 0 ? index : int.MaxValue)
            .ThenBy(window => window.Value)
            .ToList();

        foreach (var window in order)
        {
            Floating.Remove(window);
            if (IsOut(window))
            {
                Restore[window] = RestoreMemory.Fresh(Key);
                continue;
            }

            Tree.Insert(window, Anchor(window), area);
            // Later splits read the aspect of the slot just created.
            Tree.Layout(area, NoGaps);
        }
    }

    private void DropStaleSelection()
    {
        if (Selection is not null && !Tree.Contains(Selection))
            Selection = null;
    }

    private static Rect Centred(Size size, Rect area) =>
        new(area.X + (area.Width - size.Width) / 2, area.Y + (area.Height - size.Height) / 2, size.Width, size.Height);
}
