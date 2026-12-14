using Cdwm.Core.Geometry;
using Cdwm.Core.Overlays;
using Cdwm.Core.Tiling.Sizing;

namespace Cdwm.Core.Tiling.DragDrop;

public sealed record DragOptions(
    Rect Area,
    Gaps Gaps,
    bool DropPreview = true,
    bool TabBarEnabled = true,
    int TabBarHeight = 28,
    double Scale = 1.0)
{
    // Where an overflowing window is drawn; null when it sits inside its slot.
    public Func<WindowId, Rect?>? Drawn { get; init; }

    // Lets the window manager clamp while laying out; the default is a plain layout.
    public Action<TilingTree>? Relayout { get; init; }
}

// LayoutChanged: place every tiled window of the space except the dragged one. Preview is only meaningful
// when PreviewChanged (null = hide).
public readonly record struct DragUpdate(bool LayoutChanged, bool PreviewChanged, Rect? Preview)
{
    public static DragUpdate None => default;

    internal DragUpdate Then(DragUpdate later) => new(
        LayoutChanged || later.LayoutChanged,
        PreviewChanged || later.PreviewChanged,
        later.PreviewChanged ? later.Preview : Preview);
}

public sealed record DropResult(WindowId Window, Leaf Leaf, Rect Slot, Rect Target, long SnapGuardUntilMs)
{
    // Snap or maximize right after the drop loses to the slot the preview promised.
    public bool ShouldOverrideSnap(long nowMs, bool maximized, Rect observedVisible) =>
        nowMs <= SnapGuardUntilMs && (maximized || !PlacementGate.InPlace(observedVisible, Target));
}

public sealed class DragSession
{
    public const long InitialDelayMs = 500;
    public const long DelayMs = 150;
    public const long SnapGuardMs = 500;

    private readonly Space _space;
    private readonly TilingTree _tree;
    private readonly WindowId _window;
    private readonly DragOptions _options;
    private readonly Leaf _grabbed;
    private readonly WindowId? _grabbedWindow;
    private readonly Stack? _grabbedStack;

    private FrozenTree _frozen;
    private DropZone _zone;
    private DropZone? _pending;
    private long _pendingDueMs = long.MaxValue;
    private Point _pointer;
    private bool _pointerKnown;
    private Leaf? _dropSlot;
    private Leaf? _stackTarget;
    private bool _treeChanged;
    private Rect? _sentPreview;
    private bool _ended;

    private DragSession(Space space, WindowId window, Leaf leaf, DragOptions options)
    {
        _space = space;
        _tree = space.Tree;
        _window = window;
        _options = options;
        _grabbed = leaf;
        _grabbedWindow = leaf.Window;
        _grabbedStack = leaf.Stack;

        // A stack travels whole; its slot stays behind as the original placeholder.
        leaf.Window = null;
        leaf.Stack = null;
        _frozen = Freeze();
        _zone = new DropZone.InitialPlaceholder(_frozen.Find(leaf)!);
    }

    public WindowId Window => _window;

    public bool IsActive => !_ended;

    public long NextDueMs => _ended || _pending is null ? long.MaxValue : _pendingDueMs;

    public DropZone Zone => _zone;

    // Every window the drag carries: the whole stack when a stack member was grabbed.
    public IReadOnlyList<WindowId> Carried => [.. GrabbedWindows()];

    // Only a tiled window moved by the pointer starts a session; the caller then applies the returned update.
    public static DragSession? Start(Space space, WindowId window, DragOptions options, out DragUpdate update)
    {
        ArgumentNullException.ThrowIfNull(space);
        ArgumentNullException.ThrowIfNull(options);
        update = DragUpdate.None;
        if (!space.TilingEnabled || space.Tree.LeafOf(window) is not { } leaf)
            return null;

        var session = new DragSession(space, window, leaf, options);
        update = session.Relayout();
        return session;
    }

    public DragUpdate PointerMoved(Point pointer, long nowMs)
    {
        if (!Usable())
            return DragUpdate.None;

        var update = Tick(nowMs);
        _pointer = pointer;
        _pointerKnown = true;

        var zone = DropZones.ZoneAt(_frozen, pointer, _zone);
        if (zone == _zone)
        {
            _pending = null;
            return update;
        }

        if (zone == _pending)
            return update;

        _pending = zone;
        _pendingDueMs = nowMs + (_zone is DropZone.InitialPlaceholder ? InitialDelayMs : DelayMs);
        return update;
    }

    public DragUpdate Tick(long nowMs)
    {
        if (!Usable() || _pending is null || nowMs < _pendingDueMs)
            return DragUpdate.None;
        return Commit();
    }

    // A window opened or closed in the space (already laid out by the caller): the next commit re-freezes.
    public DragUpdate TreeChanged()
    {
        if (!Usable())
            return DragUpdate.None;
        _treeChanged = true;
        return PreviewUpdate();
    }

    // A zone the pointer has not dwelled in yet still counts on release.
    public DropResult? Finish(long nowMs)
    {
        if (!Usable())
        {
            _ended = true;
            return null;
        }

        if (_pending is null && _dropSlot is null && _stackTarget is null && _pointerKnown)
            _pending = DropZones.ZoneAt(_frozen, _pointer, _zone);
        if (_pending is not null)
            Commit();

        _ended = true;
        var leaf = Settle();
        Relayout();
        return Result(leaf, nowMs + SnapGuardMs);
    }

    // The window goes back to its original slot; a destroyed window is then removed by the caller as usual.
    public DropResult? Cancel()
    {
        if (!Usable())
        {
            _ended = true;
            return null;
        }

        _ended = true;
        _pending = null;
        _stackTarget = null;
        if (_dropSlot is not null)
            DropPlacement.Unmap(_tree, _dropSlot);
        _dropSlot = null;

        var initial = _frozen.Find(_grabbed);
        if (initial is not null)
            DropPlacement.RestoreGrabbed(_tree, initial, _grabbed);

        var leaf = Settle();
        Relayout();
        return Result(leaf, 0);
    }

    private bool Usable() => !_ended && ReferenceEquals(_space.Tree, _tree);

    private FrozenTree Freeze() => FrozenTree.Capture(_tree, _options.Drawn ?? (_ => null), _dropSlot);

    private DragUpdate Commit()
    {
        _pending = null;
        _pendingDueMs = long.MaxValue;
        if (_dropSlot is not null)
        {
            DropPlacement.Unmap(_tree, _dropSlot);
            _dropSlot = null;
        }

        _stackTarget = null;

        if (_treeChanged || _frozen.IsStaleFor(_tree))
        {
            _frozen = Freeze();
            _treeChanged = false;
        }

        var zone = DropZones.ZoneAt(_frozen, _pointer, _zone);
        if (DropPlacement.Resolve(_tree, zone, _grabbed) is not { } live)
            return Relayout();

        if (live.Kind == LiveKind.WindowStack)
        {
            _stackTarget = (Leaf)live.Node;
        }
        else if (live.Kind != LiveKind.InitialPlaceholder)
        {
            var slot = DropPlacement.NewPlaceholder();
            DropPlacement.Drop(_tree, slot, live);
            _dropSlot = slot;
        }

        if (live.Kind != LiveKind.InitialPlaceholder)
            DropPlacement.Unmap(_tree, _grabbed);

        _zone = zone;
        return Relayout();
    }

    private Leaf Settle()
    {
        Leaf? leaf = null;
        if (_stackTarget is { } target && _tree.Contains(target) && !DropPlacement.IsPlaceholder(target))
        {
            if (target.Window is { } single)
            {
                target.Stack = new Stack([single]);
                target.Window = null;
            }

            var stack = target.Stack!;
            stack.Windows.AddRange(GrabbedWindows().Where(w => !stack.Windows.Contains(w)));
            stack.Active = stack.Windows.IndexOf(_window);
            leaf = target;
        }
        else if (_dropSlot is { } slot && _tree.Contains(slot))
        {
            Fill(slot);
            leaf = slot;
        }
        else if (_tree.Contains(_grabbed))
        {
            Fill(_grabbed);
            leaf = _grabbed;
        }

        foreach (var placeholder in new[] { _dropSlot, _grabbed })
        {
            if (placeholder is not null && !ReferenceEquals(placeholder, leaf) && DropPlacement.IsPlaceholder(placeholder))
                DropPlacement.Unmap(_tree, placeholder);
        }

        _dropSlot = null;
        _stackTarget = null;

        if (leaf is not null)
            return leaf;

        var first = GrabbedWindows().First();
        _tree.Insert(first, null, _options.Area);
        var inserted = _tree.LeafOf(first)!;
        if (_grabbedStack is not null)
        {
            inserted.Window = null;
            inserted.Stack = _grabbedStack;
        }

        return inserted;
    }

    private void Fill(Leaf leaf)
    {
        leaf.Window = _grabbedWindow;
        leaf.Stack = _grabbedStack;
    }

    private IEnumerable<WindowId> GrabbedWindows() =>
        _grabbedStack is { } stack ? stack.Windows : [_grabbedWindow ?? _window];

    private DragUpdate Relayout()
    {
        if (_options.Relayout is { } relayout)
            relayout(_tree);
        else
            _tree.Layout(_options.Area, _options.Gaps);
        return new DragUpdate(true, false, null).Then(PreviewUpdate());
    }

    private DragUpdate PreviewUpdate()
    {
        var preview = _ended ? null : PreviewRect();
        if (preview == _sentPreview)
            return DragUpdate.None;
        _sentPreview = preview;
        return new DragUpdate(false, true, preview);
    }

    private Rect? PreviewRect()
    {
        if (!_options.DropPreview)
            return null;
        // Joining covers the whole target, the bar the stack will get included.
        if (_stackTarget is { } target)
            return target.LastRect;
        if (_dropSlot is { } slot)
            return slot.LastRect;
        return _tree.Contains(_grabbed) ? _grabbed.LastRect : null;
    }

    private Rect MemberRect(Rect slot) =>
        TabBarLayout.MemberRect(slot, _options.TabBarEnabled, _options.TabBarHeight, _options.Scale);

    private DropResult Result(Leaf leaf, long snapGuardUntilMs)
    {
        _sentPreview = null;
        var target = leaf.IsStack ? MemberRect(leaf.LastRect) : leaf.LastRect;
        return new DropResult(_window, leaf, leaf.LastRect, target, snapGuardUntilMs);
    }
}
