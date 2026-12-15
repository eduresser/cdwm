using Cdwm.Core.Geometry;

namespace Cdwm.Core.Workspaces;

public sealed class WorkspacePolicy
{
    public static readonly TimeSpan DefaultSettleDelay = TimeSpan.FromMilliseconds(600);
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(2);

    private readonly TimeProvider _time;
    private readonly TimeSpan _settleDelay;
    private Guid? _observedCurrent;
    private DateTimeOffset? _lastSwitch;
    private DateTimeOffset? _requestedAt;

    public WorkspacePolicy(TimeProvider time, TimeSpan settleDelay)
    {
        ArgumentNullException.ThrowIfNull(time);
        if (settleDelay < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(settleDelay), settleDelay, "Settle delay must not be negative.");

        _time = time;
        _settleDelay = settleDelay;
    }

    public bool IsSettled
    {
        get
        {
            var now = _time.GetUtcNow();
            if (_requestedAt is { } requested && now - requested < RequestTimeout)
                return false;
            return _lastSwitch is not { } last || now - last >= _settleDelay;
        }
    }

    public void ObserveLayout(DesktopLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);

        var current = layout.Current?.Id;
        if (current is null)
            return;

        if (_observedCurrent is { } previous && previous != current)
        {
            _lastSwitch = _time.GetUtcNow();
            _requestedAt = null;
        }

        _observedCurrent = current;
    }

    public void NoteSwitchRequested()
    {
        var now = _time.GetUtcNow();
        _requestedAt = now;
        _lastSwitch = now;
    }

    public WorkspacePlan Cleanup(DesktopLayout l, IReadOnlySet<Guid> occupied, DesktopCapabilities c)
    {
        if (!Usable(l, occupied, c))
            return WorkspacePlan.None;

        var ops = RemovalOps(l, occupied, keep: null);
        return ops.Count == 0 ? WorkspacePlan.None : new WorkspacePlan(ops);
    }

    // Ignores the settle window: a swipe that turned out vertical switches nothing, so nothing is still being created.
    public WorkspacePlan CleanupNow(DesktopLayout l, IReadOnlySet<Guid> occupied, DesktopCapabilities c)
    {
        if (!Usable(l, occupied, c))
            return WorkspacePlan.None;

        var ops = RemovalOps(l, occupied, keep: null, force: true);
        return ops.Count == 0 ? WorkspacePlan.None : new WorkspacePlan(ops);
    }

    public WorkspacePlan Next(DesktopLayout l, IReadOnlySet<Guid> occupied, DesktopCapabilities c) =>
        Walk(+1, l, occupied, c);

    public WorkspacePlan Previous(DesktopLayout l, IReadOnlySet<Guid> occupied, DesktopCapabilities c) =>
        Walk(-1, l, occupied, c);

    // An empty workspace past each edge the current one touches, made without switching; unused ones are cleaned up later.
    public WorkspacePlan PrepareSwipe(DesktopLayout l, IReadOnlySet<Guid> occupied, DesktopCapabilities c)
    {
        if (!Usable(l, occupied, c) || !occupied.Contains(l.Current!.Id))
            return WorkspacePlan.None;

        var ops = new List<DesktopOp>();
        if (l.CurrentIndex == l.Desktops.Count - 1)
            ops.Add(new CreateDesktop(l.Desktops.Count));
        if (l.CurrentIndex == 0 && CanCreateAt(-1, c))
            ops.Add(new CreateDesktop(0));
        return ops.Count == 0 ? WorkspacePlan.None : Issue(ops);
    }

    public WorkspacePlan GoTo(int number, DesktopLayout l, IReadOnlySet<Guid> occupied, DesktopCapabilities c)
    {
        if (number is < 1 or > 9)
            return WorkspacePlan.None;
        return GoToIndex(number - 1, l, occupied, c);
    }

    public WorkspacePlan GoToLast(DesktopLayout l, IReadOnlySet<Guid> occupied, DesktopCapabilities c)
    {
        if (!Usable(l, occupied, c))
            return WorkspacePlan.None;

        var last = l.Desktops.Count - 1;
        if (!occupied.Contains(l.Desktops[last].Id))
            return GoToIndex(last, l, occupied, c);

        var ops = RemovalOps(l, occupied, keep: null);
        ops.Add(new CreateDesktop(CreateIndex(+1, l, ops)));
        ops.Add(new SwitchDesktop(new DesktopRef.Created()));
        return Issue(ops);
    }

    public WorkspacePlan MoveWindowNext(
        WindowId w, bool aloneOnCurrent, DesktopLayout l, IReadOnlySet<Guid> occupied, DesktopCapabilities c) =>
        MoveStep(+1, w, aloneOnCurrent, l, occupied, c);

    public WorkspacePlan MoveWindowPrevious(
        WindowId w, bool aloneOnCurrent, DesktopLayout l, IReadOnlySet<Guid> occupied, DesktopCapabilities c) =>
        MoveStep(-1, w, aloneOnCurrent, l, occupied, c);

    public WorkspacePlan MoveWindowTo(
        int number, WindowId w, DesktopLayout l, IReadOnlySet<Guid> occupied, DesktopCapabilities c)
    {
        if (number is < 1 or > 9)
            return WorkspacePlan.None;
        return MoveToIndex(number - 1, w, l, occupied, c);
    }

    public WorkspacePlan MoveWindowToLast(
        WindowId w, bool aloneOnCurrent, DesktopLayout l, IReadOnlySet<Guid> occupied, DesktopCapabilities c)
    {
        if (!Usable(l, occupied, c))
            return WorkspacePlan.None;

        var last = l.Desktops.Count - 1;
        if (l.CurrentIndex == last && aloneOnCurrent)
            return WorkspacePlan.None;

        return occupied.Contains(l.Desktops[last].Id)
            ? CreateAndMove(+1, w, l, occupied)
            : MoveToIndex(last, w, l, occupied, c);
    }

    private WorkspacePlan Walk(int step, DesktopLayout l, IReadOnlySet<Guid> occupied, DesktopCapabilities c)
    {
        if (!Usable(l, occupied, c))
            return WorkspacePlan.None;

        var neighbour = l.CurrentIndex + step;
        if (neighbour >= 0 && neighbour < l.Desktops.Count)
            return Switch(l, occupied, l.Desktops[neighbour].Id, Array.Empty<DesktopOp>());

        if (!occupied.Contains(l.Current!.Id) || !CanCreateAt(step, c))
            return WorkspacePlan.None;

        var ops = RemovalOps(l, occupied, keep: null);
        ops.Add(new CreateDesktop(CreateIndex(step, l, ops)));
        ops.Add(new SwitchDesktop(new DesktopRef.Created()));
        return Issue(ops);
    }

    private WorkspacePlan GoToIndex(int index, DesktopLayout l, IReadOnlySet<Guid> occupied, DesktopCapabilities c)
    {
        if (!Usable(l, occupied, c) || index < 0 || index >= l.Desktops.Count || index == l.CurrentIndex)
            return WorkspacePlan.None;

        return Switch(l, occupied, l.Desktops[index].Id, Array.Empty<DesktopOp>());
    }

    private WorkspacePlan MoveStep(
        int step, WindowId w, bool aloneOnCurrent, DesktopLayout l, IReadOnlySet<Guid> occupied, DesktopCapabilities c)
    {
        if (!Usable(l, occupied, c))
            return WorkspacePlan.None;

        var neighbour = l.CurrentIndex + step;
        if (neighbour >= 0 && neighbour < l.Desktops.Count)
            return MoveAndFollow(w, l, occupied, l.Desktops[neighbour].Id);

        if (aloneOnCurrent || !CanCreateAt(step, c))
            return WorkspacePlan.None;

        return CreateAndMove(step, w, l, occupied);
    }

    private WorkspacePlan CreateAndMove(int step, WindowId w, DesktopLayout l, IReadOnlySet<Guid> occupied)
    {
        var created = new DesktopRef.Created();
        var ops = RemovalOps(l, occupied, keep: null);
        ops.Add(new CreateDesktop(CreateIndex(step, l, ops)));
        ops.Add(new MoveWindowToDesktop(w, created));
        ops.Add(new SwitchDesktop(created));
        ops.Add(new FocusWindow(w));
        return Issue(ops);
    }

    private WorkspacePlan MoveToIndex(
        int index, WindowId w, DesktopLayout l, IReadOnlySet<Guid> occupied, DesktopCapabilities c)
    {
        if (!Usable(l, occupied, c) || index < 0 || index >= l.Desktops.Count || index == l.CurrentIndex)
            return WorkspacePlan.None;

        return MoveAndFollow(w, l, occupied, l.Desktops[index].Id);
    }

    private WorkspacePlan MoveAndFollow(WindowId w, DesktopLayout l, IReadOnlySet<Guid> occupied, Guid target)
    {
        var existing = new DesktopRef.Existing(target);
        return Switch(l, occupied, target, new DesktopOp[] { new MoveWindowToDesktop(w, existing) }, new FocusWindow(w));
    }

    private WorkspacePlan Switch(
        DesktopLayout l, IReadOnlySet<Guid> occupied, Guid target, IReadOnlyList<DesktopOp> before, DesktopOp? after = null)
    {
        var ops = RemovalOps(l, occupied, keep: target);
        ops.AddRange(before);
        ops.Add(new SwitchDesktop(new DesktopRef.Existing(target)));
        if (after is not null)
            ops.Add(after);
        return Issue(ops);
    }

    private WorkspacePlan Issue(List<DesktopOp> ops)
    {
        NoteSwitchRequested();
        return new WorkspacePlan(ops);
    }

    private List<DesktopOp> RemovalOps(DesktopLayout l, IReadOnlySet<Guid> occupied, Guid? keep, bool force = false)
    {
        var ops = new List<DesktopOp>();
        if (!force && !IsSettled)
            return ops;

        var onScreen = l.Current!.Id;
        for (var i = l.Desktops.Count - 1; i >= 0; i--)
        {
            var desktop = l.Desktops[i];
            if (desktop.Id == onScreen || desktop.Id == keep || desktop.IsNamed || occupied.Contains(desktop.Id))
                continue;
            ops.Add(new RemoveDesktop(desktop.Id, onScreen));
        }

        return ops;
    }

    private static bool CanCreateAt(int step, DesktopCapabilities c) => step > 0 || c.CanReorder;

    private static int CreateIndex(int step, DesktopLayout l, List<DesktopOp> removals) =>
        step > 0 ? l.Desktops.Count - removals.Count : 0;

    private static bool Usable(DesktopLayout? l, IReadOnlySet<Guid>? occupied, DesktopCapabilities? c) =>
        c is { Available: true } && l?.Current is not null && occupied is not null;
}
