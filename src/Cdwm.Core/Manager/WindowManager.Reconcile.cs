using Cdwm.Core.Geometry;
using Cdwm.Core.Tiling;
using Cdwm.Core.Tiling.DragDrop;
using Cdwm.Core.Tiling.Navigation;
using Cdwm.Core.Tiling.Sizing;
using Cdwm.Core.Windows;

namespace Cdwm.Core.Manager;

public sealed partial class WindowManager
{
    // A window this much smaller than its slot has been squeezed by something else, not rounded by the app.
    private const int Shrunk = 48;
    private const int OverlapSlack = 4;

    // Clear of the monitors with the window's shadow and invisible resize borders included.
    private const int ParkMargin = 200;

    private static readonly TimeSpan TearOffWindow = TimeSpan.FromSeconds(2);

    private readonly Dictionary<WindowId, int> _placedDpi = [];
    private readonly HashSet<WindowId> _firstPlaced = [];
    private readonly HashSet<WindowId> _probed = [];
    private readonly Dictionary<WindowId, Rect> _reconcileSeen = [];
    private DragState? _drag;
    private DropResult? _lastDrop;
    private bool _cleanupAfterDrop;
    private (WindowId Window, DateTimeOffset At)? _tearOff;

    internal DragState? Drag => _drag;

    private long NowMs => _time.GetUtcNow().ToUnixTimeMilliseconds();

    private static TimeSpan Elapsed(DateTimeOffset now) => now - DateTimeOffset.UnixEpoch;

    private void NotePlaced(TrackedWindow tracked, Rect rect, DateTimeOffset now)
    {
        var id = tracked.Id;
        // Some apps lay themselves out again shortly after their first placement and land off their slot.
        if (_firstPlaced.Add(id))
            _timers.Arm(new TimerKey(TimerKind.FirstPlacementCheck, id), now + _options.FirstPlacementCheck);

        int? before = _placedDpi.TryGetValue(id, out var dpi) ? dpi : MonitorFor(tracked.Frame)?.Dpi;
        if (MonitorFor(rect)?.Dpi is not { } after)
            return;

        // A window crossing to another DPI rescales itself after the first write and lands off its slot.
        if (before is { } previous && previous != after)
            _timers.Arm(new TimerKey(TimerKind.DpiReplace, id), now + _options.DpiReplace);
        _placedDpi[id] = after;
    }

    private void Replace(TimerKey key)
    {
        if (Registry.Get(key.Window) is not { Unmanaged: false } tracked || _gate.Applied(key.Window) is not { } rect)
            return;
        if (PlacementGate.InPlace(tracked.Frame, rect) || AwaitsLearning(key.Window, rect, _time.GetUtcNow()))
            return;
        _out.Force(key.Window, rect);
    }

    // Asking a refusing window for the same slot again only slides it back and restarts its refusal.
    private bool AwaitsLearning(WindowId window, Rect wanted, DateTimeOffset now) =>
        _gate.Applied(window) == wanted && _constraints.LearnDue(window) is { } due && due > Elapsed(now);

    private bool ObserveSize(WindowId window, Rect applied, Rect frame, Rect workArea, DateTimeOffset now)
    {
        var learned = _constraints.Observe(window, applied, frame, workArea, Elapsed(now));
        if (_constraints.LearnDue(window) is { } due)
            ArmSizeCheck(window, DateTimeOffset.UnixEpoch + due);
        return learned;
    }

    private bool IsTiled(TrackedWindow tracked) =>
        tracked.Space is { } key && SpaceFor(key).Tree.LeafOf(tracked.Id) is not null;

    // A minimum measured after the first placement: the slot is widened if the app cannot fit in it.
    private void OnMinimumMeasured(WindowId id, SizeLimits limits)
    {
        if (Registry.Get(id) is not { Unmanaged: false } tracked)
            return;

        _constraints.SetDeclared(id, limits.Min, limits.Max);
        tracked.Snapshot = tracked.Snapshot with { DeclaredLimits = limits };
        if (IsTiled(tracked))
            Relayout(tracked.Space!.Value);
    }

    private void ForgetPlacements(WindowId id)
    {
        _echoes.Remove(id);
        _placedDpi.Remove(id);
        _firstPlaced.Remove(id);
        _probed.Remove(id);
        _reconcileSeen.Remove(id);
        if (_lastDrop?.Window == id)
            _lastDrop = null;
    }

    private void OnLocationChanged(WindowId id, Rect frame)
    {
        if (Registry.Get(id) is not { Space: { } key } tracked)
            return;

        var now = _time.GetUtcNow();
        if (_drag?.Window != id && _echoes.InFlight(id, now))
            return;

        tracked.Frame = frame;
        _gate.NoteObserved(id, frame);
        var space = SpaceOf(tracked);
        space.NoteFloatingMoved(id, frame);

        if (_drag is { } drag && drag.Window == id)
        {
            drag.LastActivity = now;
            DragFrame(drag, frame);
            return;
        }

        if (_echoes.IsEcho(id, frame, now) || OverrideSnap(tracked, maximized: false, frame))
            return;

        if (space.Tree.LeafOf(id) is null || _gate.Applied(id) is not { } applied || Monitor(key.MonitorId) is not { } monitor)
            return;

        // A window that refused its slot is learned from rather than chased.
        if (ObserveSize(id, applied, frame, monitor.WorkArea, now))
        {
            Relayout(key);
            return;
        }

        if (PlacementGate.Drifted(frame, applied))
            _timers.ArmNoLaterThan(new TimerKey(TimerKind.Reconcile), now + _options.DriftDebounce);
    }

    // Snap or maximize right after a drop loses to the slot the preview promised.
    private bool OverrideSnap(TrackedWindow tracked, bool maximized, Rect observed)
    {
        if (_lastDrop is not { } drop || drop.Window != tracked.Id)
            return false;

        var nowMs = NowMs;
        if (nowMs > drop.SnapGuardUntilMs)
        {
            _lastDrop = null;
            return false;
        }

        if (!drop.ShouldOverrideSnap(nowMs, maximized, observed))
            return false;

        Place(tracked.Id, drop.Target, restoreFirst: maximized);
        return true;
    }

    private void OnMoveSizeStarted(WindowId id)
    {
        var now = _time.GetUtcNow();
        var torn = _tearOff is { } tearOff && tearOff.Window == id && now - tearOff.At < TearOffWindow;
        _tearOff = null;
        if (Registry.Get(id) is not { Space: not null } tracked)
            return;

        if (_drag is { } current)
        {
            if (current.Window == id)
            {
                current.LastActivity = now;
                return;
            }

            FinishDrag();
        }

        if (tracked.Space is not { } key)
            return;

        var space = SpaceOf(tracked);
        Rect? slot = null;
        var detached = false;
        if (space.TilingEnabled && space.Tree.LeafOf(id) is { } leaf && Monitor(key.MonitorId) is not null)
        {
            detached = torn && TearOut(space.Tree, leaf, id);
            // A torn tab keeps its size while it follows the pointer, so its frame is what tells a move from a resize.
            slot = detached ? tracked.Frame : SlotOf(space, leaf);
        }

        _drag = new DragState(id, key, slot, now);
        _lastDrop = null;
        if (detached)
            Relayout(key);
    }

    private static bool TearOut(TilingTree tree, Leaf leaf, WindowId window)
    {
        if (leaf.Stack is not { Windows.Count: > 1 } stack || !Stacking.RemoveMember(stack, window))
            return false;

        tree.Replace(leaf, Group.Pair(Axis.Row, leaf, new Leaf(window), leaf.LastRect));
        return true;
    }

    private void OnMoveSizeEnded(WindowId id)
    {
        if (_drag?.Window == id)
            FinishDrag();
    }

    private void OnDragMoved(WindowId id, Point cursor)
    {
        if (_drag is not { } drag || drag.Window != id)
            return;

        drag.LastActivity = _time.GetUtcNow();
        if (drag.Mode == DragMode.Pending && Registry.Get(id) is { } tracked && !drag.SizeChanged(tracked.Frame))
            BeginMove(drag);
        if (drag.Move is { } move)
            ApplyDragUpdate(drag, move.PointerMoved(cursor, NowMs));
    }

    // Only the frame tells a title-bar move from a border resize: a resize changes the size.
    private void DragFrame(DragState drag, Rect frame)
    {
        if (drag.Mode is DragMode.Floating)
            return;

        if (drag.Mode is not DragMode.Resize && drag.SizeChanged(frame))
            BeginMouseResize(drag);

        switch (drag.Mode)
        {
            case DragMode.Resize:
                FollowResize(drag, frame);
                break;
            case DragMode.Pending when drag.Slot != frame:
                BeginMove(drag);
                break;
        }
    }

    private void BeginMove(DragState drag)
    {
        drag.Mode = DragMode.Floating;
        if (!_spaces.TryGetValue(drag.Space, out var space) || Monitor(drag.Space.MonitorId) is not { } monitor)
            return;

        var options = new DragOptions(
            monitor.WorkArea, CurrentGaps, _settings.DropPreview, _settings.TabBar, _settings.TabBarHeight, ScaleOf(monitor))
        {
            Drawn = Overflowing,
            Relayout = tree => ClampAndLayout(tree, monitor),
        };
        drag.Move = DragSession.Start(space, drag.Window, options, out var update);
        if (drag.Move is null)
            return;

        drag.Mode = DragMode.Move;
        ApplyDragUpdate(drag, update);
        ParkCarried(drag);
    }

    // A stack travels whole, but Windows moves only the grabbed member: the others would show in the slot it left,
    // so they wait off screen until the drop.
    private void ParkCarried(DragState drag)
    {
        if (drag.Move is not { } move || drag.Slot is not { } slot)
            return;

        foreach (var window in move.Carried)
        {
            if (window == drag.Window || Registry.Get(window) is null)
                continue;

            drag.Parked[window] = slot;
            _out.Want(window, ParkedRect(slot));
        }
    }

    // Beside every monitor, on the side nearer the slot, so Windows keeps the window on that monitor's side.
    private Rect ParkedRect(Rect slot)
    {
        var left = _monitors.Count == 0 ? slot.X : _monitors.Min(m => m.Bounds.X);
        var right = _monitors.Count == 0 ? slot.Right : _monitors.Max(m => m.Bounds.Right);
        var x = slot.Center.X - left <= right - slot.Center.X
            ? left - slot.Width - ParkMargin
            : right + ParkMargin;
        return new Rect(x, slot.Y, slot.Width, slot.Height);
    }

    // Back to their stack's slot, or to the slot they left when the stack is no longer laid out here.
    private void ReturnParked(DragState drag)
    {
        foreach (var (window, left) in drag.Parked)
        {
            if (Registry.Get(window) is not { Space: { } key })
                continue;

            var space = SpaceFor(key);
            if (space.TilingEnabled && key.DesktopId == CurrentDesktop && Monitor(key.MonitorId) is not null
                && space.Tree.LeafOf(window) is { } leaf)
                _out.Want(window, SlotOf(space, leaf));
            else
                _out.Want(window, left);
        }

        drag.Parked.Clear();
    }

    private Rect? Overflowing(WindowId window) =>
        Registry.Get(window) is { } tracked && _gate.Applied(window) is { } applied
        && !PlacementGate.InPlace(tracked.Frame, applied)
            ? tracked.Frame
            : null;

    private void BeginMouseResize(DragState drag)
    {
        if (drag.Move is { } move)
        {
            move.Cancel();
            drag.Move = null;
            drag.Preview = null;
            _timers.Cancel(new TimerKey(TimerKind.DragDwell));
            if (_spaces.TryGetValue(drag.Space, out var moved))
                WantSlots(moved);
            ReturnParked(drag);
        }

        drag.Mode = DragMode.Floating;
        if (drag.Slot is not { } slot || !_spaces.TryGetValue(drag.Space, out var space)
            || Monitor(drag.Space.MonitorId) is not { } monitor)
        {
            return;
        }

        var gaps = CurrentGaps;
        space.Tree.Layout(monitor.WorkArea, gaps);
        drag.Resize = MouseResizeSession.Begin(space, drag.Window, slot, gaps, TabBarPixels(ScaleOf(monitor)));
        if (drag.Resize is not null)
            drag.Mode = DragMode.Resize;
    }

    // Neighbours follow at most once per interval; the dragged window is left to the user until release.
    private void FollowResize(DragState drag, Rect frame)
    {
        if (drag.Resize is not { } session || Monitor(drag.Space.MonitorId) is not { } monitor)
            return;

        foreach (var window in session.Update(frame, _constraints, monitor.WorkArea))
            drag.Followers.Add(window);
        if (drag.Followers.Count == 0)
            return;

        if (drag.LastFollow is { } last && _time.GetUtcNow() - last < _options.ResizeFollow)
            _timers.ArmNoLaterThan(new TimerKey(TimerKind.ResizeFollow), last + _options.ResizeFollow);
        else
            FlushFollowers();
    }

    private void FlushFollowers()
    {
        if (_drag is not { Mode: DragMode.Resize } drag || drag.Followers.Count == 0
            || !_spaces.TryGetValue(drag.Space, out var space))
        {
            return;
        }

        foreach (var window in drag.Followers)
        {
            if (space.Tree.LeafOf(window) is { } leaf)
                _out.Want(window, SlotOf(space, leaf));
        }

        drag.Followers.Clear();
        drag.LastFollow = _time.GetUtcNow();
    }

    private void TickDrag()
    {
        if (_drag is { Move: { } move } drag)
            ApplyDragUpdate(drag, move.Tick(NowMs));
    }

    private void ApplyDragUpdate(DragState drag, DragUpdate update)
    {
        if (update.LayoutChanged && _spaces.TryGetValue(drag.Space, out var space))
            WantSlots(space);
        if (update.PreviewChanged)
            drag.Preview = update.Preview;

        var dwell = new TimerKey(TimerKind.DragDwell);
        if (drag.Move is { IsActive: true, NextDueMs: var due } && due != long.MaxValue)
            _timers.Arm(dwell, DateTimeOffset.FromUnixTimeMilliseconds(due));
        else
            _timers.Cancel(dwell);
    }

    private void FinishDrag()
    {
        if (_drag is not { } drag)
            return;

        EndDrag();
        switch (drag.Mode)
        {
            case DragMode.Move when drag.Move?.Finish(NowMs) is { } drop:
                _lastDrop = drop;
                break;
            case DragMode.Resize:
                drag.Resize?.Finish();
                break;
        }

        if (Registry.Get(drag.Window) is { Space: not null } tracked)
        {
            EnsureHomed(tracked);
            if (drag.Slot is not null)
            {
                // Where the user left the window says nothing about refusals: the drop must be written.
                _gate.Remove(tracked.Id);
                _reconcileSeen.Remove(tracked.Id);
                Relayout(drag.Space);
            }

            SettleMoves(tracked, drag);
        }

        ReturnParked(drag);

        if (_cleanupAfterDrop)
        {
            _cleanupAfterDrop = false;
            CleanUpDesktops();
        }
    }

    // The window is about to leave: its slot is put back so the usual removal closes it.
    private void CancelDrag()
    {
        if (_drag is not { } drag)
            return;

        EndDrag();
        drag.Move?.Cancel();
        drag.Resize?.Finish();
        ReturnParked(drag);
        if (_cleanupAfterDrop)
        {
            _cleanupAfterDrop = false;
            _timers.Arm(new TimerKey(TimerKind.DesktopSettle), _time.GetUtcNow());
        }
    }

    private void EndDrag()
    {
        _drag = null;
        _timers.Cancel(new TimerKey(TimerKind.DragDwell));
        _timers.Cancel(new TimerKey(TimerKind.ResizeFollow));
    }

    // A drag whose tree was replaced meanwhile (tiling toggled) leaves the window in no tree and no floating set.
    private void EnsureHomed(TrackedWindow tracked)
    {
        var id = tracked.Id;
        var space = SpaceOf(tracked);
        if (space.Tree.LeafOf(id) is not null || space.Floating.Contains(id) || space.IsMinimized(id) || space.IsMaximized(id))
            return;

        if (space.TilingEnabled && tracked.Classification.Disposition == WindowDisposition.Tile)
            space.Tree.Insert(id, space.Anchor(id), AreaOf(space.Key));
        else
            space.Floating.Add(id);
    }

    // Desktop and monitor changes reported mid-drag are settled once, at the drop.
    private void SettleMoves(TrackedWindow tracked, DragState drag)
    {
        if (drag.MovedToDesktop is { } desktop)
        {
            OnDesktopOfWindow(tracked.Id, desktop);
            return;
        }

        if (drag.Mode is DragMode.Resize || tracked.Space is not { } key
            || MonitorFor(tracked.Frame) is not { } monitor || monitor.Id == key.MonitorId)
        {
            return;
        }

        Relocate(tracked, key with { MonitorId = monitor.Id }, null, keepFrame: true);
    }

    private void OnReconcile(ReconcileSnapshot snapshot)
    {
        var now = _time.GetUtcNow();
        if (_drag is { } drag && !snapshot.LeftButtonDown && now - drag.LastActivity >= _options.StaleGrab)
        {
            _log.Warn(Area, $"Drag of window {drag.Window.Value} never reported its end; finishing it.");
            FinishDrag();
        }

        if (_drag is not null)
            return;

        var alive = new Dictionary<WindowId, WindowSnapshot>();
        foreach (var window in snapshot.Alive)
            alive[window.Id] = window;

        foreach (var gone in Registry.All.Where(w => !alive.ContainsKey(w.Id)).Select(w => w.Id).ToList())
            Depart(gone);

        foreach (var window in alive.Values)
        {
            Guid? desktop = snapshot.DesktopOf.TryGetValue(window.Id, out var d) ? d : null;
            if (Registry.Get(window.Id) is not { } tracked)
                Arrive(window, desktop);
            else
                CatchUp(tracked, window, desktop);
        }

        // The outline follows the window that really has the keyboard, whatever the foreground events said.
        if (snapshot.Foreground is { } active && active != _foreground && alive.TryGetValue(active, out var current))
            OnForeground(current);

        Enforce(alive, now);
        Audit();
    }

    private void CatchUp(TrackedWindow tracked, WindowSnapshot window, Guid? desktop)
    {
        var before = tracked.Snapshot;
        if (window.Style != before.Style || window.ExStyle != before.ExStyle || window.Owner != before.Owner)
        {
            ReclassifyFrom(tracked, window, desktop);
            return;
        }

        if (tracked.Unmanaged)
            return;
        if (desktop is { } moved)
            OnDesktopOfWindow(tracked.Id, moved);

        if (tracked.Space is not { } key || SpaceFor(key).Tree.LeafOf(tracked.Id) is null)
            return;
        if (window.IsMinimized)
            OnMinimizeStarted(tracked.Id);
        else if (window.IsMaximized || WindowClassifier.IsFullscreen(window))
            OnMaximizeChanged(window);
    }

    private void ReclassifyFrom(TrackedWindow tracked, WindowSnapshot window, Guid? desktop)
    {
        var before = tracked.Classification.Disposition;
        tracked.Snapshot = window;
        var reclassified = _classifier.Classify(window);
        // Some toolkits reshape a window after showing it (a resizable window made fixed-size, say). Moving it
        // between the tiling and floating would re-lay out every neighbour for an instant, so the first answer stands.
        if (before != WindowDisposition.Ignore && reclassified.Disposition != WindowDisposition.Ignore)
            return;

        tracked.Classification = reclassified;
        var after = tracked.Classification.Disposition;
        if (after == before || tracked.Denied)
            return;

        var oldKey = tracked.Space;
        if (oldKey is { } key)
        {
            SpaceFor(key).Remove(tracked.Id);
            tracked.Space = null;
            if (_focused == tracked.Id)
                _focused = null;
            Relayout(key);
        }

        if (after != WindowDisposition.Ignore)
            Manage(tracked, desktop ?? oldKey?.DesktopId);
    }

    // Visible tiled windows: learn minimums, pull overflowing ones back inside, re-lay out drifted spaces.
    private void Enforce(IReadOnlyDictionary<WindowId, WindowSnapshot> alive, DateTimeOffset now)
    {
        foreach (var (key, space) in _spaces.ToList())
        {
            if (key.DesktopId != CurrentDesktop || Monitor(key.MonitorId) is not { } monitor || !space.TilingEnabled
                || space.Tree.Root is not { } root)
            {
                continue;
            }

            var dirty = false;
            var shown = new List<Rect>();
            foreach (var leaf in root.Leaves().ToList())
            {
                foreach (var window in leaf.Windows)
                {
                    if (!alive.TryGetValue(window, out var snapshot) || Registry.Get(window) is not { } tracked)
                        continue;

                    if (_echoes.InFlight(window, now))
                    {
                        if (leaf.ActiveWindow == window)
                            shown.Add(tracked.Frame);
                        continue;
                    }

                    var frame = snapshot.VisibleFrame;
                    tracked.Frame = frame;
                    if (leaf.ActiveWindow == window)
                        shown.Add(frame);
                    dirty |= EnforceWindow(window, leaf, frame, monitor, now);
                }
            }

            if (!dirty && !_infeasible.Contains(key))
                dirty = AnyOverlap(shown);
            if (dirty)
                Relayout(key);
        }
    }

    private bool EnforceWindow(WindowId window, Leaf leaf, Rect frame, MonitorInfo monitor, DateTimeOffset now)
    {
        if (_gate.Applied(window) is not { } applied)
            return true;

        var learned = ObserveSize(window, applied, frame, monitor.WorkArea, now);
        var budged = !_reconcileSeen.TryGetValue(window, out var seen) || seen != frame;
        _reconcileSeen[window] = frame;
        _gate.NoteObserved(window, frame);
        if (learned)
            return true;
        if (_gate.IsPulledAt(window, frame))
            return false;

        if (!budged)
        {
            var top = leaf.IsStack ? TabBarPixels(ScaleOf(monitor)) : 0;
            if (!PlacementGate.InPlace(frame, applied)
                && FitInside.PullInside(frame, FitInside.Bounds(monitor.WorkArea, CurrentGaps, top)) is { } inside)
            {
                _out.Force(window, inside);
                _gate.NotePulled(window, inside);
            }

            return false;
        }

        return PlacementGate.Drifted(frame, applied)
            || frame.Width < applied.Width - Shrunk
            || frame.Height < applied.Height - Shrunk;
    }

    private static bool AnyOverlap(List<Rect> frames)
    {
        for (var i = 0; i < frames.Count; i++)
        {
            for (var j = i + 1; j < frames.Count; j++)
            {
                var a = frames[i];
                var b = frames[j];
                var x = Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X);
                var y = Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y);
                if (x > OverlapSlack && y > OverlapSlack)
                    return true;
            }
        }

        return false;
    }

    // Every leaf names a live window of this space exactly once and sizes match children; orphans are re-tiled.
    private void Audit()
    {
        foreach (var (key, space) in _spaces.ToList())
        {
            var expected = Registry.In(key)
                .Where(w => w.Classification.Disposition == WindowDisposition.Tile && !space.Floating.Contains(w.Id)
                    && !space.IsMinimized(w.Id) && !space.IsMaximized(w.Id))
                .Select(w => w.Id)
                .ToHashSet();
            var result = space.Tree.Audit(expected);
            if (!result.Changed && result.Orphans.Count == 0)
                continue;

            _log.Warn(Area, $"Tree audit repaired space {key.ToSettingsKey()}; {result.Orphans.Count} window(s) re-tiled.");
            var area = AreaOf(key);
            foreach (var orphan in result.Orphans)
                space.Tree.Insert(orphan, space.Anchor(orphan), area);
            if (space.Selection is { } selection && !space.Tree.Contains(selection))
                space.Selection = null;
            Relayout(key);
        }
    }
}
