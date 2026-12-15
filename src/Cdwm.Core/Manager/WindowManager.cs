using Cdwm.Core.Geometry;
using Cdwm.Core.Input;
using Cdwm.Core.Overlays;
using Cdwm.Core.Settings;
using Cdwm.Core.Tiling;
using Cdwm.Core.Tiling.Navigation;
using Cdwm.Core.Tiling.Sizing;
using Cdwm.Core.Windows;
using Cdwm.Core.Workspaces;
using CoreSettings = Cdwm.Core.Settings.Settings;

namespace Cdwm.Core.Manager;

// Single-threaded by contract: one owner thread calls Handle and Tick.
public sealed partial class WindowManager
{
    private const string Area = "manager";

    private static readonly TimeSpan FlightGrace = TimeSpan.FromMilliseconds(200);

    private readonly ManagerOptions _options;
    private readonly WindowClassifier _classifier;
    private readonly FocusFilter _focusFilter;
    private readonly TimeProvider _time;
    private readonly ILog _log;
    private readonly bool _elevated;
    private readonly Dictionary<SpaceKey, Space> _spaces = [];
    private readonly HashSet<SpaceKey> _dirty = [];
    private readonly HashSet<WindowId> _shownBySwitch = [];
    private readonly ConstraintStore _constraints = new();
    private readonly PlacementGate _gate = new();
    private readonly TimerSchedule _timers = new();
    private readonly WorkspacePolicy _policy;
    private readonly CommandBatch _out = new();
    private readonly EchoFilter _echoes;
    private readonly HashSet<SpaceKey> _infeasible = [];
    private CoreSettings _settings;
    private DesktopLayout _layout = new([], -1);
    private DesktopCapabilities _caps = DesktopCapabilities.Unavailable("Virtual desktops not read yet.");
    private IReadOnlyList<MonitorInfo> _monitors = [];
    private WindowId? _focused;
    private WindowId? _pendingForeground;
    private WindowId? _foreground;
    private DateTimeOffset? _launchedAt;
    private long _focusStamp;
    private bool _started;
    private OverlayScene? _lastScene;
    private SwapSession? _swap;
    private WindowId? _swapFocus;
    private SetTrayState? _lastTray;
    private Guid? _switchingFrom;

    public WindowManager(
        ManagerOptions options,
        WindowClassifier classifier,
        TimeProvider time,
        ILog log,
        CoreSettings? settings = null,
        bool elevated = true)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(classifier);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(log);
        options.Validate();

        _options = options;
        _classifier = classifier;
        _focusFilter = new FocusFilter(classifier);
        _time = time;
        _log = log;
        _elevated = elevated;
        _settings = SettingsRules.Normalize(settings ?? CoreSettings.Defaults);
        _policy = new WorkspacePolicy(time, options.DesktopSettle);
        _echoes = new EchoFilter(options.EchoWindow);
        View = new ManagerView(this);
    }

    public ManagerView View { get; }

    public DateTimeOffset? NextDue => _timers.NextDue;

    public bool IsTracked(WindowId window) => Registry.Contains(window);

    public bool IsManaged(WindowId window) => Registry.Get(window) is { Unmanaged: false };

    // Pure and rule-only, so the platform may ask from any thread before the window is reported.
    public bool WouldManage(WindowSnapshot snapshot) =>
        _classifier.Classify(snapshot).Disposition != WindowDisposition.Ignore;

    internal WindowRegistry Registry { get; } = new();

    internal IReadOnlyDictionary<SpaceKey, Space> SpaceMap => _spaces;

    internal IReadOnlySet<SpaceKey> Dirty => _dirty;

    internal CoreSettings CurrentSettings => _settings;

    internal DesktopLayout Desktops => _layout;

    internal IReadOnlyList<MonitorInfo> MonitorList => _monitors;

    internal WindowId? FocusedWindow => _focused;

    private Guid CurrentDesktop => _layout.Current?.Id ?? Guid.Empty;

    private Gaps CurrentGaps => new(_settings.GapInner, _settings.GapOuter);

    public IReadOnlyList<Command> Handle(CoreEvent e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return Run(e.GetType().Name, () => Dispatch(e));
    }

    public IReadOnlyList<Command> Tick() => Run(nameof(Tick), RunDueTimers);

    private IReadOnlyList<Command> Run(string what, Action body)
    {
        _out.Reset();
        try
        {
            body();
            return Finish();
        }
        catch (Exception ex)
        {
            // A broken invariant must not stop tiling: the reconcile repairs the state from what Windows reports.
            _log.Error(Area, $"Handling {what} failed; requesting a reconcile.", ex);
            return [new CollectReconcileSnapshot()];
        }
    }

    private void Dispatch(CoreEvent e)
    {
        switch (e)
        {
            case Startup s: OnStartup(s); break;
            case WindowShown s: OnShown(s.Window, s.Desktop); break;
            case WindowHidden h: Depart(h.Window); break;
            case WindowDestroyed d: Depart(d.Window); break;
            case CloakChanged c: OnCloakChanged(c.Window, c.Desktop); break;
            case ForegroundChanged f: OnForeground(f.Window); break;
            case MinimizeStarted m: OnMinimizeStarted(m.Window); break;
            case MinimizeEnded m: OnMinimizeEnded(m.Window, m.Desktop); break;
            case MaximizeChanged m: OnMaximizeChanged(m.Window); break;
            case LocationChanged l: OnLocationChanged(l.Window, l.VisibleFrame); break;
            case TitleChanged t: OnTitleChanged(t.Window, t.Desktop); break;
            case WindowDesktopChanged d: OnDesktopOfWindow(d.Window, d.Desktop); break;
            case MinimumMeasured m: OnMinimumMeasured(m.Window, m.Limits); break;
            case DesktopsChanged d: OnDesktopsChanged(d.Layout, d.Capabilities); break;
            case MonitorsChanged m: OnMonitorsChanged(m.Monitors); break;
            case ActionRequested a: OnAction(a.Action); break;
            case TilingToggleRequested: ToggleTiling(); break;
            case SettingsChanged s: OnSettingsChanged(s.Settings); break;
            case PlacementFailed p: OnPlacementFailed(p.Window, p.Error); break;
            case ReconcileSnapshot r: OnReconcile(r); break;
            case MoveSizeStarted m: OnMoveSizeStarted(m.Window); break;
            case MoveSizeEnded m: OnMoveSizeEnded(m.Window); break;
            case DragMoved d: OnDragMoved(d.Window, d.Cursor); break;
            case TabTearOffRequested t: _tearOff = (t.Window, _time.GetUtcNow()); break;
            default:
                _log.Warn(Area, $"Unhandled event {e.GetType().Name}.");
                break;
        }
    }

    private void RunDueTimers()
    {
        var collected = false;
        foreach (var key in _timers.TakeDue(_time.GetUtcNow()))
        {
            switch (key.Kind)
            {
                case TimerKind.Reconcile:
                    CollectOnce(ref collected);
                    ArmReconcile();
                    break;
                case TimerKind.SizeCheck:
                    CollectOnce(ref collected);
                    break;
                case TimerKind.DesktopSettle:
                    CleanUpDesktops();
                    break;
                case TimerKind.DragDwell:
                    TickDrag();
                    break;
                case TimerKind.ResizeFollow:
                    FlushFollowers();
                    break;
                case TimerKind.DesktopSwitch:
                    _switchingFrom = null;
                    break;
                case TimerKind.FirstPlacementCheck:
                case TimerKind.DpiReplace:
                    Replace(key);
                    break;
            }
        }
    }

    private void CollectOnce(ref bool collected)
    {
        if (!collected)
            Emit(new CollectReconcileSnapshot());
        collected = true;
    }

    // Only a fresh look at the frames tells whether a window took its slot; the periodic reconcile is too late for that.
    private void ArmSizeCheck(WindowId window, DateTimeOffset due) =>
        _timers.ArmNoLaterThan(new TimerKey(TimerKind.SizeCheck, window), due);

    private void ArmReconcile() =>
        _timers.Arm(new TimerKey(TimerKind.Reconcile), _time.GetUtcNow() + _options.ReconcileInterval);

    private void CleanUpDesktops()
    {
        if (_drag is not null)
        {
            _cleanupAfterDrop = true;
            return;
        }

        if (!_policy.IsSettled)
        {
            _timers.Arm(new TimerKey(TimerKind.DesktopSettle), _time.GetUtcNow() + _options.DesktopSettle);
            return;
        }

        var plan = _policy.Cleanup(_layout, Occupancy(), _caps);
        if (!plan.IsEmpty)
            EmitDesktopPlan(plan);
    }

    // Windows animates a switch for a while before the poller reports it; the outline and tab bars would linger there
    // with the old desktop's shapes, so they stay hidden until the new desktop is seen (or the switch evidently did not happen).
    private void EmitDesktopPlan(WorkspacePlan plan)
    {
        Emit(new RunDesktopPlan(plan));
        if (!plan.Ops.OfType<SwitchDesktop>().Any())
            return;

        _switchingFrom = CurrentDesktop;
        _timers.Arm(new TimerKey(TimerKind.DesktopSwitch), _time.GetUtcNow() + _options.SwitchOutlineTimeout);
    }

    private IReadOnlySet<Guid> Occupancy() => WorkspaceOccupancy.From(
        Registry.All
            .Where(w => w.Space is not null || w.Denied)
            .Select(w => (DesktopOf(w), w.Classification.Disposition, w.Snapshot.IsMinimized)));

    private Guid DesktopOf(TrackedWindow w) => w.Space?.DesktopId ?? CurrentDesktop;

    private IReadOnlyList<Command> Finish()
    {
        var now = _time.GetUtcNow();
        var batch = _out.ToPlacements((w, rect) => _drag?.Window == w || AwaitsLearning(w, rect, now));
        var places = _gate.Decide(batch, w => _out.IsRestoreFirst(w) ? null : Registry.Get(w)?.Frame);
        var result = new List<Command>(places.Count + _out.Commands.Count + 2);
        foreach (var place in places)
            AddPlace(result, place.Window, place.Rect, now);

        foreach (var (window, rect) in _out.Forced)
        {
            if (_drag?.Window != window && !result.OfType<PlaceWindow>().Any(p => p.Window == window))
                AddPlace(result, window, rect, now);
        }

        _shownBySwitch.Clear();
        result.AddRange(_out.Commands);
        if (_started)
        {
            AddIfChanged(result, Tray(), ref _lastTray);
            var scene = Scene();
            if (!scene.Equals(_lastScene))
            {
                _lastScene = scene;
                result.Add(new UpdateOverlays(scene));
            }
        }

        return result;
    }

    private void AddPlace(List<Command> result, WindowId window, Rect rect, DateTimeOffset now)
    {
        if (Registry.Get(window) is not { Unmanaged: false } tracked)
            return;

        var restoreFirst = _out.IsRestoreFirst(window);
        var animate = !restoreFirst && ShouldAnimate(tracked);
        result.Add(new PlaceWindow(window, rect, restoreFirst, animate, animate ? _settings.AnimationDuration : 0));
        // Measured after the window is in its slot, so a new window is never held back by its app.
        if (tracked.Snapshot.DeclaredLimits is null && IsTiled(tracked) && _probed.Add(window))
            result.Add(new ProbeMinimum(window, rect));
        NotePlaced(tracked, rect, now);
        tracked.Frame = rect;
        _echoes.Expect(window, rect, now);
        var landed = now;
        if (animate)
        {
            landed = now + TimeSpan.FromMilliseconds(_settings.AnimationDuration) + FlightGrace;
            _echoes.Fly(window, landed);
        }
        else
        {
            _echoes.Land(window);
        }

        ArmSizeCheck(window, landed + _options.LandingCheck);
    }

    private bool ShouldAnimate(TrackedWindow tracked)
    {
        if (!_settings.AnimationsOn || _drag is not null || !_firstPlaced.Contains(tracked.Id)
            || DesktopOf(tracked) != CurrentDesktop || _shownBySwitch.Contains(tracked.Id))
        {
            return false;
        }

        if (tracked.Space is not { } key)
            return true;
        var space = SpaceFor(key);
        return !space.IsMinimized(tracked.Id) && !space.IsMaximized(tracked.Id);
    }

    private static void AddIfChanged<T>(List<Command> result, T command, ref T? last) where T : Command
    {
        if (command.Equals(last))
            return;
        last = command;
        result.Add(command);
    }

    private void Emit(Command command) => _out.Emit(command);

    private SetTrayState Tray()
    {
        var key = SpaceOnScreenKey();
        var on = _spaces.TryGetValue(key, out var space) ? space.TilingEnabled : _settings.TilingFor(key);
        var flags = TrayDegradations.None;
        if (!_elevated)
            flags |= TrayDegradations.NotElevated;
        if (!_caps.Available)
            flags |= TrayDegradations.WorkspacesUnavailable;
        return new SetTrayState(on, flags);
    }

    // The focused window's space when it is on screen, else the primary monitor's space of the current desktop.
    internal SpaceKey SpaceOnScreenKey()
    {
        if (_focused is { } focused && Registry.Get(focused)?.Space is { } key && key.DesktopId == CurrentDesktop)
            return key;
        return new SpaceKey(CurrentDesktop, PrimaryMonitor()?.Id ?? "");
    }

    private MonitorInfo? PrimaryMonitor() => _monitors.FirstOrDefault(m => m.IsPrimary) ?? _monitors.FirstOrDefault();

    private MonitorInfo? Monitor(string id) => _monitors.FirstOrDefault(m => m.Id == id);

    private MonitorInfo? MonitorFor(Rect frame)
    {
        var centre = frame.Center;
        var containing = _monitors.FirstOrDefault(m => m.Bounds.Contains(centre));
        if (containing is not null)
            return containing;

        MonitorInfo? best = null;
        long bestArea = 0;
        foreach (var monitor in _monitors)
        {
            if (monitor.Bounds.Intersection(frame) is { } overlap && (long)overlap.Width * overlap.Height > bestArea)
            {
                best = monitor;
                bestArea = (long)overlap.Width * overlap.Height;
            }
        }

        return best ?? PrimaryMonitor();
    }

    private static double ScaleOf(MonitorInfo? monitor) => monitor is { Dpi: > 0 } m ? m.Dpi / 96.0 : 1.0;

    private int TabBarPixels(double scale) =>
        _settings.TabBar ? (int)Math.Round(_settings.TabBarHeight * scale, MidpointRounding.AwayFromZero) : 0;

    private Space SpaceFor(SpaceKey key)
    {
        if (!_spaces.TryGetValue(key, out var space))
        {
            space = new Space(key, _settings.TilingFor(key), FirstFloatSize);
            _spaces[key] = space;
        }

        return space;
    }

    private Size FirstFloatSize(WindowId window, Rect area) =>
        FloatingSize.First(Registry.Get(window)?.Frame.Size ?? default, _constraints.Of(window), area);

    private Rect AreaOf(SpaceKey key) =>
        Monitor(key.MonitorId)?.WorkArea ?? PrimaryMonitor()?.WorkArea ?? default;

    // Spaces off screen are laid out when their desktop comes back: their windows are cloaked meanwhile.
    private void Relayout(SpaceKey key)
    {
        if (!_spaces.TryGetValue(key, out var space))
            return;
        if (key.DesktopId != CurrentDesktop || Monitor(key.MonitorId) is not { } monitor)
        {
            _dirty.Add(key);
            return;
        }

        _dirty.Remove(key);
        if (!space.TilingEnabled || space.Tree.Root is null)
            return;

        ClampAndLayout(space.Tree, monitor);
        WantSlots(space);
        if (_drag is { Move.IsActive: true } drag && drag.Space == key)
            ApplyDragUpdate(drag, drag.Move.TreeChanged());
    }

    private void ClampAndLayout(TilingTree tree, MonitorInfo monitor)
    {
        var gaps = CurrentGaps;
        var result = Clamp.Run(tree, monitor.WorkArea, gaps, _constraints, TabBarPixels(ScaleOf(monitor)));
        if (result.Infeasible)
            _infeasible.Add(tree.Key);
        else
            _infeasible.Remove(tree.Key);
        tree.Layout(monitor.WorkArea, gaps);
    }

    // Every window of the space at the slot its last layout gave it.
    private void WantSlots(Space space)
    {
        foreach (var leaf in space.Tree.Root?.Leaves() ?? [])
        {
            foreach (var window in leaf.Windows)
                _out.Want(window, SlotOf(space, leaf));
        }
    }

    private Rect SlotOf(Space space, Leaf leaf) =>
        leaf.IsStack
            ? TabBarLayout.MemberRect(leaf.LastRect, _settings.TabBar, _settings.TabBarHeight, ScaleOf(Monitor(space.Key.MonitorId)))
            : leaf.LastRect;

    private void RelayoutVisible()
    {
        foreach (var key in _spaces.Keys.ToList())
        {
            if (key.DesktopId == CurrentDesktop)
                Relayout(key);
            else
                _dirty.Add(key);
        }
    }

    private void Place(WindowId window, Rect rect, bool restoreFirst = false)
    {
        _out.Want(window, rect);
        if (restoreFirst)
            _out.RestoreFirst(window);
    }

    private OverlayScene Scene()
    {
        OutlineTarget? selection = null;
        var scale = ScaleOf(PrimaryMonitor());
        if (_focused is { } focused && Registry.Get(focused) is { Space: { } focusedKey } tracked
            && focusedKey.DesktopId == CurrentDesktop && _spaces.TryGetValue(focusedKey, out var focusedSpace))
        {
            scale = ScaleOf(Monitor(focusedKey.MonitorId));
            selection = TargetOf(tracked, focusedSpace);
        }

        OutlineTarget? swapOrigin = null;
        if (_switchingFrom is not null)
            selection = null;
        else if (_swap is { IsActive: true } swap)
        {
            swapOrigin = NodeTarget(swap.MarkedSpace, swap.Marked);
            selection = swap.Target is { } target ? NodeTarget(swap.TargetSpace, target) : swapOrigin;
            scale = ScaleOf(Monitor(swap.TargetSpace.MonitorId));
        }

        // The tab bars are not part of Windows' slide, so like the outline they leave as the switch starts.
        var stacks = new List<StackBar>();
        foreach (var (key, space) in _spaces)
        {
            if (_switchingFrom is not null || key.DesktopId != CurrentDesktop || space.Tree.Root is null)
                continue;
            var monitorScale = ScaleOf(Monitor(key.MonitorId));
            foreach (var leaf in space.Tree.Root.Leaves())
            {
                if (leaf.Stack is { Windows.Count: > 0 } stack)
                {
                    var active = Math.Clamp(stack.Active, 0, stack.Windows.Count - 1);
                    stacks.Add(new StackBar(leaf.LastRect, stack.Windows.ToList(), active, monitorScale, key.DesktopId));
                }
            }
        }

        return new OverlayScene(
            _settings.Outline, scale, selection, swapOrigin, _settings.TabBar, _settings.TabBarHeight,
            stacks, _drag?.Preview);
    }

    private static OutlineTarget TargetOf(TrackedWindow tracked, Space space) =>
        space.Selection is Group group && space.Tree.Contains(group) && group.Windows.Any()
            ? OutlineTarget.Group(tracked.Id, group.Windows)
            : OutlineTarget.Window(tracked.Id);

    private OutlineTarget? NodeTarget(SpaceKey key, Node node)
    {
        if (!_spaces.TryGetValue(key, out var space) || !space.Tree.Contains(node))
            return null;

        if (node is Group group)
            return group.Windows.Any() ? OutlineTarget.Group(group.Windows.First(), group.Windows) : null;

        return ((Leaf)node).ActiveWindow is { } window && Registry.Get(window) is not null
            ? OutlineTarget.Window(window)
            : null;
    }
}

public sealed partial class WindowManager
{
    private void OnAction(KeyAction action)
    {
        switch (action.Kind)
        {
            case ActionKind.Focus: FocusToward(action.Direction); break;
            case ActionKind.FocusOut: WithFocused((_, space) => Selection.FocusOut(space)); break;
            case ActionKind.FocusIn: FocusIn(); break;
            case ActionKind.Move: MoveFocused(action.Direction); break;
            case ActionKind.SwapBegin: BeginSwap(); break;
            case ActionKind.SwapPick: SwapPick(action.Direction); break;
            case ActionKind.SwapPickOut: SwapPickOut(); break;
            case ActionKind.SwapPickIn: SwapPickIn(); break;
            case ActionKind.SwapCommit: CommitSwap(); break;
            case ActionKind.SwapCancel: _swap = null; break;
            case ActionKind.ResizeStep: ResizeFocused(action.Direction, action.AmountPx); break;
            case ActionKind.ToggleOrientation: ToggleOrientation(); break;
            case ActionKind.ToggleStacking: Restack(dissolve: false); break;
            case ActionKind.DissolveStack: Restack(dissolve: true); break;
            case ActionKind.NextTab: CycleTab(+1); break;
            case ActionKind.PrevTab: CycleTab(-1); break;
            case ActionKind.ToggleTiling: ToggleTiling(); break;
            case ActionKind.ToggleFloating: ToggleFloating(); break;
            case ActionKind.ToggleMaximize:
                WithFocused((t, space) => Emit(new SetMaximized(t.Id, !space.IsMaximized(t.Id))));
                break;
            case ActionKind.Close: WithFocused((t, _) => Emit(new CloseWindow(t.Id))); break;
            case ActionKind.PreviousWorkspace:
            case ActionKind.NextWorkspace:
            case ActionKind.SwipePrepareWorkspaces:
            case ActionKind.SwipePreviousWorkspace:
            case ActionKind.SwipeNextWorkspace:
            case ActionKind.SwipeCleanup:
            case ActionKind.GoToWorkspace:
            case ActionKind.GoToLastWorkspace:
            case ActionKind.MoveToPreviousWorkspace:
            case ActionKind.MoveToNextWorkspace:
            case ActionKind.MoveToWorkspace:
            case ActionKind.MoveToLastWorkspace:
                Workspace(action);
                break;
            case ActionKind.FocusMonitor: FocusMonitor(action.Direction); break;
            case ActionKind.MoveToMonitor: MoveToMonitor(action.Direction); break;
            case ActionKind.LaunchTerminal: Launch(LaunchKind.Terminal); break;
            case ActionKind.LaunchBrowser: Launch(LaunchKind.Browser); break;
            case ActionKind.LaunchFiles: Launch(LaunchKind.Files); break;
            case ActionKind.OpenTaskView: OpenTaskView(); break;
        }
    }

    // Empty workspaces are removed first so Task View does not list them; the launch waits for the removal.
    private void OpenTaskView()
    {
        var plan = _drag is null && _policy.IsSettled
            ? _policy.Cleanup(_layout, Occupancy(), _caps)
            : WorkspacePlan.None;
        if (plan.IsEmpty)
            Emit(new LaunchApp(LaunchKind.TaskView, LaunchOverrides.None));
        else
            Emit(new RunDesktopPlan(plan, LaunchKind.TaskView));
    }

    // CDWM holds no foreground right when a hotkey starts an app, so the window it opens is activated explicitly.
    private void Launch(LaunchKind kind)
    {
        _launchedAt = _time.GetUtcNow();
        Emit(new LaunchApp(kind, _settings.Launch));
    }

    // The focused managed window, only while its desktop is on screen.
    private TrackedWindow? FocusedOnScreen() =>
        _focused is { } id && Registry.Get(id) is { Space: { } key } tracked && key.DesktopId == CurrentDesktop
            ? tracked
            : null;

    private void WithFocused(Action<TrackedWindow, Space> act)
    {
        if (FocusedOnScreen() is { } tracked)
            act(tracked, SpaceOf(tracked));
    }

    private Node? FocusedNode(TrackedWindow tracked, Space space) =>
        space.Selection is { } selected && space.Tree.Contains(selected) ? selected : space.Tree.LeafOf(tracked.Id);

    private void FocusToward(Direction dir)
    {
        if (FocusedOnScreen() is not { } tracked)
            return;

        var space = SpaceOf(tracked);
        var order = space.Focus.Windows.Concat(space.Tree.Windows).Distinct().ToList();
        var rows = order.Select(window =>
        {
            var leaf = space.Tree.LeafOf(window);
            var visible = leaf?.LastRect ?? Registry.Get(window)?.Frame ?? default;
            return new Tiling.Navigation.FocusWindow(
                window, visible, leaf is not null, Minimized: space.IsMinimized(window),
                Maximized: space.IsMaximized(window), ActiveInStack: leaf?.ActiveWindow == window || leaf is null);
        });

        var candidates = GeometricFocus.Candidates(rows);
        var origin = FocusedNode(tracked, space) is { } node ? node.LastRect : tracked.Frame;
        if (space.Selection is Group group && space.Tree.Contains(group))
        {
            var inside = group.Windows.ToHashSet();
            candidates = candidates.Where(c => !inside.Contains(c.id)).ToList();
        }

        if (GeometricFocus.Next(origin, dir, candidates, tracked.Id) is { } target)
            Emit(new FocusWindowCommand(target));
    }

    private void FocusIn()
    {
        WithFocused((_, space) =>
        {
            if (Selection.FocusIn(space) is Leaf { ActiveWindow: { } window })
                Emit(new FocusWindowCommand(window));
        });
    }

    private void MoveFocused(Direction dir)
    {
        WithFocused((tracked, space) =>
        {
            if (space.IsMaximized(tracked.Id) && !UnmaximizeToMove(tracked, space))
                return;
            if (FocusedNode(tracked, space) is not { } node)
            {
                // No slot to move within, so the only move left is to the neighbouring workspace.
                if (dir is Direction.Left or Direction.Right)
                {
                    Workspace(new KeyAction(
                        dir == Direction.Left ? ActionKind.MoveToPreviousWorkspace : ActionKind.MoveToNextWorkspace));
                }

                return;
            }

            if (node is Leaf { Stack.Windows.Count: > 1 } stack)
            {
                MoveTab(space, stack, dir);
                return;
            }

            var context = new MoveContext(
                AreaOf(space.Key), CurrentGaps, _constraints, TabBarPixels(ScaleOf(Monitor(space.Key.MonitorId))));
            space.Tree.Layout(context.Area, context.Gaps);
            var plan = MovePlanner.Plan(space.Tree, node, dir, context);
            var outcome = MovePlanner.Execute(space.Tree, node, dir, plan, context);
            switch (outcome.Kind)
            {
                case MoveOutcomeKind.Moved:
                    Relayout(space.Key);
                    if (outcome.Focus is { } focus)
                        Emit(new FocusWindowCommand(focus));
                    break;
                case MoveOutcomeKind.Leave:
                    Workspace(new KeyAction(
                        dir == Direction.Left ? ActionKind.MoveToPreviousWorkspace : ActionKind.MoveToNextWorkspace));
                    break;
            }
        });
    }

    private void MoveTab(Space space, Leaf stack, Direction dir)
    {
        var result = StackTabs.MoveTab(space.Tree, stack, dir);
        if (result.Kind is MoveStepKind.None or MoveStepKind.Further)
            return;

        Relayout(space.Key);
        if (result.Focus is { } focus)
            Emit(new FocusWindowCommand(focus));
    }

    // Only a window that left a tiled slot goes back into it; full-screen and floating ones stay as they are.
    private bool UnmaximizeToMove(TrackedWindow tracked, Space space)
    {
        var id = tracked.Id;
        if (tracked.Fullscreen || !space.Restore.ContainsKey(id))
            return false;

        space.Unmaximize(id, AreaOf(space.Key));
        if (space.Tree.LeafOf(id) is null)
            return false;

        _out.RestoreFirst(id);
        Relayout(space.Key);
        return true;
    }

    private void BeginSwap()
    {
        _swap = null;
        WithFocused((tracked, space) =>
        {
            if (space.IsMaximized(tracked.Id))
                return;
            _swap = SwapSession.Begin(space, FocusedNode(tracked, space));
            _swapFocus = tracked.Id;
        });
    }

    // The target moves without touching the real focus; it may cross to any monitor of the current desktop.
    private void SwapPick(Direction dir)
    {
        if (_swap is not { IsActive: true } swap)
            return;

        var origin = swap.Target?.LastRect ?? AreaOf(swap.TargetSpace);
        var inside = swap.Target?.Windows.ToHashSet() ?? [];
        var visible = new List<(WindowId Window, Space Space, Leaf Leaf)>();
        foreach (var (key, space) in _spaces)
        {
            if (key.DesktopId != CurrentDesktop || Monitor(key.MonitorId) is null || !space.TilingEnabled)
                continue;
            foreach (var leaf in space.Tree.Root?.Leaves() ?? [])
            {
                if (leaf.ActiveWindow is { } window && !inside.Contains(window) && !leaf.LastRect.IsEmpty)
                    visible.Add((window, space, leaf));
            }
        }

        var candidates = visible
            .OrderByDescending(v => Registry.Get(v.Window)?.FocusStamp ?? 0)
            .Select(v => (v.Window, v.Leaf.LastRect))
            .ToList();
        if (GeometricFocus.Next(origin, dir, candidates) is { } next)
        {
            var hit = visible.First(v => v.Window == next);
            swap.Retarget(hit.Space, hit.Leaf);
            return;
        }

        if (Monitor(swap.TargetSpace.MonitorId) is not { } current)
            return;
        var beside = MonitorNavigator.Next(current.Bounds, dir, _monitors.Select(m => (m.Id, m.Bounds)).ToList());
        if (beside is not null)
            swap.Retarget(SpaceFor(new SpaceKey(CurrentDesktop, beside)), null);
    }

    private void SwapPickOut()
    {
        if (_swap is not { IsActive: true, Target: { } target } swap
            || !_spaces.TryGetValue(swap.TargetSpace, out var space)
            || space.Tree.ParentOf(target) is not { } parent)
        {
            return;
        }

        parent.FocusPath.RemoveAll(entry => ReferenceEquals(entry, target));
        parent.FocusPath.Add(target);
        swap.Retarget(space, parent);
    }

    private void SwapPickIn()
    {
        if (_swap is not { IsActive: true, Target: Group { Children.Count: > 0 } group } swap
            || !_spaces.TryGetValue(swap.TargetSpace, out var space))
        {
            return;
        }

        var remembered = group.FocusPath.LastOrDefault(entry => group.Children.Contains(entry, ReferenceEqualityComparer.Instance));
        swap.Retarget(space, remembered ?? group.Children[0]);
    }

    private void CommitSwap()
    {
        if (_swap is not { } swap)
            return;
        _swap = null;

        var result = swap.Commit(SpaceFor, (window, key) =>
        {
            if (Registry.Get(window) is { } moved)
                moved.Space = key;
        });
        if (result.Kind == SwapOutcome.Nothing)
            return;

        foreach (var key in result.Changed)
            Relayout(key);

        // Focus stays on the marked node, wherever it now lives.
        if (_swapFocus is { } focus && Registry.Get(focus) is { Space: not null } tracked
            && SpaceOf(tracked).Tree.LeafOf(focus) is not null)
        {
            Touch(tracked);
            Emit(new FocusWindowCommand(focus));
        }
    }

    private void ResizeFocused(Direction dir, int amount)
    {
        WithFocused((tracked, space) =>
        {
            if (FocusedNode(tracked, space) is not { } node || Monitor(space.Key.MonitorId) is not { } monitor)
                return;

            var gaps = CurrentGaps;
            var bar = TabBarPixels(ScaleOf(monitor));
            space.Tree.Layout(monitor.WorkArea, gaps);
            if (Resizer.Step(space.Tree, node, dir, amount, monitor.WorkArea, gaps, bar, _constraints))
                Relayout(space.Key);
        });
    }

    private void ToggleOrientation()
    {
        WithFocused((tracked, space) =>
        {
            if (FocusedNode(tracked, space) is not { } node)
                return;
            space.Tree.ToggleOrientation(node);
            Relayout(space.Key);
        });
    }

    // The focused window's own node is stacked or unstacked; a selected group is ignored and cleared.
    private void Restack(bool dissolve)
    {
        WithFocused((tracked, space) =>
        {
            if (space.Tree.LeafOf(tracked.Id) is not { } leaf)
                return;

            var area = AreaOf(space.Key);
            var focus = dissolve ? space.Tree.Dissolve(leaf, area) : space.Tree.ToggleStacking(leaf, area);
            if (focus is null)
                return;

            Selection.Clear(space);
            Relayout(space.Key);
            if (focus.ActiveWindow is { } window && window != tracked.Id)
                Emit(new FocusWindowCommand(window));
        });
    }

    private void CycleTab(int step)
    {
        WithFocused((tracked, space) =>
        {
            if (space.Tree.LeafOf(tracked.Id) is { } leaf && StackTabs.Cycle(leaf, step) is { } active)
                Emit(new FocusWindowCommand(active));
        });
    }

    private void ToggleFloating()
    {
        WithFocused((tracked, space) =>
        {
            var id = tracked.Id;
            var wasMaximized = space.IsMaximized(id);
            switch (space.ToggleFloating(id, AreaOf(space.Key)))
            {
                case FloatingToggle.Floated:
                    if (space.FloatingRects.TryGet(id, out var rect))
                        Place(id, rect, restoreFirst: wasMaximized);
                    Relayout(space.Key);
                    break;
                case FloatingToggle.Tiled:
                    if (wasMaximized)
                        _out.RestoreFirst(id);
                    UnmaximizeOthers(space, id);
                    Relayout(space.Key);
                    break;
            }
        });
    }

    private void Workspace(KeyAction action)
    {
        var occupied = Occupancy();
        var focused = FocusedOnScreen();
        WorkspacePlan plan;
        switch (action.Kind)
        {
            case ActionKind.PreviousWorkspace: plan = _policy.Previous(_layout, occupied, _caps); break;
            case ActionKind.NextWorkspace: plan = _policy.Next(_layout, occupied, _caps); break;
            // Windows switches to an existing neighbour by itself; only the edge needs CDWM to create a workspace.
            // Fingers just landed: Windows' live swipe slides into whatever exists, so the neighbour has to exist already.
            case ActionKind.SwipePrepareWorkspaces: plan = _policy.PrepareSwipe(_layout, occupied, _caps); break;
            case ActionKind.SwipePreviousWorkspace:
                plan = _layout.CurrentIndex == 0 ? _policy.Previous(_layout, occupied, _caps) : WorkspacePlan.None;
                break;
            case ActionKind.SwipeNextWorkspace:
                plan = _layout.CurrentIndex == _layout.Desktops.Count - 1
                    ? _policy.Next(_layout, occupied, _caps)
                    : WorkspacePlan.None;
                break;
            // A vertical swipe opens Task View, so the workspaces made ready for a horizontal one will not be used.
            case ActionKind.SwipeCleanup: plan = _policy.CleanupNow(_layout, occupied, _caps); break;
            case ActionKind.GoToWorkspace: plan = _policy.GoTo(action.Number, _layout, occupied, _caps); break;
            case ActionKind.GoToLastWorkspace: plan = _policy.GoToLast(_layout, occupied, _caps); break;
            default:
                if (focused is null)
                    return;
                plan = MoveFocusedPlan(action, focused, occupied);
                if (!plan.IsEmpty)
                    plan = MoveAhead(focused, plan, ArrivalSide(action.Kind));
                break;
        }

        if (!plan.IsEmpty)
            EmitDesktopPlan(plan);
    }

    private WorkspacePlan MoveFocusedPlan(KeyAction action, TrackedWindow focused, IReadOnlySet<Guid> occupied)
    {
        var id = focused.Id;
        var alone = !Registry.All.Any(w => w.Id != id && (w.Space is not null || w.Denied)
            && w.Classification.Disposition != WindowDisposition.Ignore && DesktopOf(w) == CurrentDesktop);
        return action.Kind switch
        {
            ActionKind.MoveToPreviousWorkspace => _policy.MoveWindowPrevious(id, alone, _layout, occupied, _caps),
            ActionKind.MoveToNextWorkspace => _policy.MoveWindowNext(id, alone, _layout, occupied, _caps),
            ActionKind.MoveToWorkspace => _policy.MoveWindowTo(action.Number, id, _layout, occupied, _caps),
            _ => _policy.MoveWindowToLast(id, alone, _layout, occupied, _caps),
        };
    }

    private static Direction? ArrivalSide(ActionKind kind) => kind switch
    {
        ActionKind.MoveToNextWorkspace => Direction.Right,
        ActionKind.MoveToPreviousWorkspace => Direction.Left,
        _ => null,
    };

    // Both spaces are laid out before the plan runs; the window's own rect is written by the plan once it is off
    // screen. A desktop the plan creates has no id yet, so the window waits in a holding space until it is reported.
    private WorkspacePlan MoveAhead(TrackedWindow tracked, WorkspacePlan plan, Direction? from)
    {
        var id = tracked.Id;
        if (plan.Ops.OfType<MoveWindowToDesktop>().FirstOrDefault(m => m.Window == id) is not { } move)
            return plan;

        var key = tracked.Space!.Value;
        var created = move.Target is not DesktopRef.Existing;
        var target = key with { DesktopId = move.Target is DesktopRef.Existing existing ? existing.Id : Guid.NewGuid() };
        Relocate(tracked, target, from);
        if (created)
        {
            _departures[id] = new Departure(target);
            _timers.ArmNoLaterThan(new TimerKey(TimerKind.Reconcile), _time.GetUtcNow() + WorkspacePolicy.RequestTimeout);
        }

        LayOutAway(target);
        var moved = new List<DesktopOp>();
        if (SpaceFor(target).Tree.LeafOf(id) is not null)
            TakeIntoPlan(tracked, moved);

        // A console resized while its desktop is hidden loses its cursor position (the shell then fails to draw), so
        // the windows already waiting on the target are laid out again, on screen, once the switch has shown them.
        var waiting = SpaceFor(target).Tree.Windows.Where(w => w != id).ToList();
        foreach (var other in waiting)
            _out.TryTake(other, out _);
        if (waiting.Count > 0)
            _dirty.Add(target);

        if (moved.Count == 0)
            return plan;

        var ops = new List<DesktopOp>(plan.Ops.Count + moved.Count);
        foreach (var op in plan.Ops)
        {
            ops.Add(op);
            if (ReferenceEquals(op, move))
                ops.AddRange(moved);
        }

        return new WorkspacePlan(ops);
    }

    private void TakeIntoPlan(TrackedWindow tracked, List<DesktopOp> places)
    {
        if (!_out.TryTake(tracked.Id, out var rect))
            return;
        NotePlacedInPlan(tracked, rect);
        places.Add(new PlaceWindowOp(tracked.Id, rect, _out.IsRestoreFirst(tracked.Id)));
    }

    private void LayOutAway(SpaceKey key)
    {
        if (!_spaces.TryGetValue(key, out var space) || Monitor(key.MonitorId) is not { } monitor)
            return;

        _dirty.Remove(key);
        if (!space.TilingEnabled || space.Tree.Root is null)
            return;

        ClampAndLayout(space.Tree, monitor);
        WantSlots(space);
    }

    private void NotePlacedInPlan(TrackedWindow tracked, Rect rect)
    {
        var now = _time.GetUtcNow();
        NotePlaced(tracked, rect, now);
        tracked.Frame = rect;
        _gate.NoteApplied(tracked.Id, rect);
        _echoes.Expect(tracked.Id, rect, now);
        _echoes.Land(tracked.Id);
    }

    private MonitorInfo? MonitorToward(Direction dir)
    {
        if (Monitor(SpaceOnScreenKey().MonitorId) is not { } current)
            return null;
        var id = MonitorNavigator.Next(current.Bounds, dir, _monitors.Select(m => (m.Id, m.Bounds)).ToList());
        return id is null ? null : Monitor(id);
    }

    private void FocusMonitor(Direction dir)
    {
        if (MonitorToward(dir) is not { } target
            || !_spaces.TryGetValue(new SpaceKey(CurrentDesktop, target.Id), out var space))
        {
            return;
        }

        if (space.Focus.MostRecent(w => !space.IsMinimized(w) && Registry.Get(w) is { Unmanaged: false }) is { } window)
            Emit(new FocusWindowCommand(window));
    }

    private void MoveToMonitor(Direction dir)
    {
        if (FocusedOnScreen() is not { } tracked || MonitorToward(dir) is not { } target)
            return;

        Relocate(tracked, new SpaceKey(CurrentDesktop, target.Id), dir);
        Emit(new FocusWindowCommand(tracked.Id));
    }
}
