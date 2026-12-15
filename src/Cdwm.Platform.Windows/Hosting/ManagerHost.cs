using System.Collections.Concurrent;
using System.Diagnostics;
using Cdwm.Core.Geometry;
using Cdwm.Core.Input;
using Cdwm.Core.Manager;
using Cdwm.Platform.Windows.Events;
using Cdwm.Platform.Windows.Input;
using Cdwm.Platform.Windows.Interop;
using Cdwm.Platform.Windows.VirtualDesktops;
using Cdwm.Platform.Windows.Windowing;

namespace Cdwm.Platform.Windows.Hosting;

// The window manager's only thread. Hook, keyboard, desktop poller and UI threads just enqueue and wake it.
public sealed class ManagerHost : IDisposable
{
    private const string Area = "host";
    private const int MaxRawBatch = 512;
    private const int MaxChainedEvents = 256;
    private const int SlowStepMs = 100;
    private static readonly TimeSpan DisplaySettle = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan FollowInterval = TimeSpan.FromMilliseconds(8);

    // Lets the location events of the last step reach the queue before the end of the move does.
    private static readonly TimeSpan FollowSettle = TimeSpan.FromMilliseconds(40);

    // Bug reports: every event and the commands it produced, without titles.
    private static readonly bool Trace = Environment.GetEnvironmentVariable("CDWM_TRACE") == "1";

    private readonly WindowManager _manager;
    private readonly IManagerUi _ui;
    private readonly TimeProvider _time;
    private readonly ILog _log;
    private readonly VirtualDesktopService _desktops;
    private readonly WinEventSource _events;
    private readonly KeyActionRing _keys;
    private readonly KeyboardHookThread _keyboard;
    private readonly DesktopPoller _poller;
    private readonly StartupEnumerator _enumerator;
    private readonly EventTranslator _translator;
    private readonly CommandExecutor _executor;
    private readonly WindowAnimator _animator;
    private readonly MinimumProbeWorker _minimumWorker;
    private readonly SwitchFollowUp _switchFollowUp;
    private readonly AutoResetEvent _wake = new(false);
    private readonly ConcurrentQueue<RawEvent> _raw = new();
    private readonly ConcurrentQueue<object> _inbox = new();
    private readonly Queue<CoreEvent> _chain = new();
    private readonly List<CoreEvent> _translated = [];
    private readonly List<CoreEvent> _followUps = [];
    private readonly List<RawEvent> _batch = [];
    private readonly object _lifecycle = new();

    private Thread? _owner;
    private Task? _bridge;
    private bool _started;
    private int _following;
    private volatile bool _stopping;
    private DateTimeOffset? _monitorsDue;

    public ManagerHost(
        WindowManager manager,
        IManagerUi ui,
        Action<Action> postToUi,
        ILog log,
        TimeProvider? time = null,
        Keymap? keymap = null)
    {
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentNullException.ThrowIfNull(postToUi);
        ArgumentNullException.ThrowIfNull(log);
        _manager = manager;
        _ui = ui;
        _log = log;
        _time = time ?? TimeProvider.System;

        Monitors = new MonitorService(log);
        var minimums = new MinimumProbe(log.WarnTo("minimums"));
        var reader = new WindowSnapshotReader(log.WarnTo("snapshot"), minimums);
        _desktops = new VirtualDesktopService(log.WarnTo("desktops")) { AnimationsOn = manager.View.Settings.AnimationsOn };
        var settings = manager.View.Settings;
        _events = new WinEventSource(log, hookCreate: settings.DisableOpenAnimation);
        _keys = new KeyActionRing(Wake);
        _keyboard = new KeyboardHookThread(keymap ?? Keymap.Default, _keys, log.WarnTo("keyboard"));
        _poller = new DesktopPoller(_desktops, (layout, capabilities) => Post(new DesktopsChanged(layout, capabilities)), log.WarnTo("desktops"));
        _enumerator = new StartupEnumerator(reader, _desktops, Monitors.Read, log, minimums, manager.WouldManage);
        _switchFollowUp = new SwitchFollowUp(postToUi, log, _time);
        _translator = new EventTranslator(
            reader, minimums, _desktops, manager.IsTracked, manager.IsManaged, _poller.RequestPoll, Post,
            settings.DisableOpenAnimation, log);
        var placer = new WindowPlacer(log);
        _animator = new WindowAnimator(placer, log);
        _minimumWorker = new MinimumProbeWorker(minimums, reader, Post, log);
        _executor = new CommandExecutor(
            placer,
            _animator,
            _minimumWorker,
            new Focuser(log),
            _desktops,
            new ShellLauncher(log.WarnTo("launcher")),
            _switchFollowUp,
            ui,
            postToUi,
            Describe,
            log);
    }

    // Shared with the composition root (panel placement) so monitors are read one way only.
    public MonitorService Monitors { get; }

    public bool KeyboardActive { get; private set; }

    // False when the window event hooks could not be installed: nothing would ever be tiled.
    public async Task<bool> StartAsync()
    {
        lock (_lifecycle)
        {
            ObjectDisposedException.ThrowIf(_stopping, this);
            if (_started)
                return true;
            _started = true;
        }

        await _desktops.StartAsync().ConfigureAwait(false);

        // Hooked before the enumeration so nothing that opens meanwhile is missed; the owner applies the
        // start-up snapshot before any of those events.
        var hooked = _events.Start();
        if (!hooked)
            _log.Error(Area, "window event hooks unavailable; windows will not be managed");
        _bridge = Task.Run(BridgeAsync);

        _inbox.Enqueue(await _enumerator.EnumerateAsync(probeMinimums: true).ConfigureAwait(false));
        _owner = new Thread(OwnerLoop) { IsBackground = true, Name = "cdwm-manager" };
        _owner.Start();

        KeyboardActive = _keyboard.Start();
        if (!KeyboardActive)
            _log.Error(Area, "keyboard hook unavailable; shortcuts are disabled");
        _poller.Start();
        return hooked;
    }

    // Thread-safe entry for events raised outside the hook threads (panel, settings, desktop poller).
    public void Post(CoreEvent e)
    {
        ArgumentNullException.ThrowIfNull(e);
        Enqueue(e);
    }

    public void ActivateWindow(WindowId window) => Enqueue(new Action(() => _executor.Activate(window)));

    public void CloseWindow(WindowId window) => Enqueue(new Action(() => _executor.Close(window)));

    // Tab tear-off and stack-handle drags; the pointer is still down. Windows ignores a move started on a window whose
    // own thread never saw the button go down, so CDWM moves the window itself until the button is released and
    // reports it as a native move.
    public void StartDrag(WindowId window, Point cursor)
    {
        if (_stopping || Interlocked.Exchange(ref _following, 1) == 1)
            return;

        try
        {
            new Thread(() => FollowPointer(window, cursor)) { IsBackground = true, Name = "cdwm-pointer-drag" }.Start();
        }
        catch (Exception ex)
        {
            Volatile.Write(ref _following, 0);
            _log.Error(Area, "starting a pointer drag failed", ex);
        }
    }

    // Queued ahead of the drag start, so the manager knows the move is a tear-off before Windows reports it.
    public void TearOffTab(WindowId window, Point cursor)
    {
        Enqueue(new TabTearOffRequested(window));
        StartDrag(window, cursor);
    }

    // Windows stay where they are (nothing is restored or re-placed on the way out).
    public void Dispose()
    {
        lock (_lifecycle)
        {
            if (_stopping)
                return;
            _stopping = true;
        }

        Stop("keyboard hook", _keyboard.Dispose);
        Stop("desktop poller", _poller.Dispose);
        Stop("window events", _events.Dispose);
        Wake();
        if (_owner is not null && _owner != Thread.CurrentThread && !_owner.Join(StopTimeout))
            _log.Warn(Area, "manager thread did not stop in time");
        Stop("event bridge", () => _bridge?.Wait(StopTimeout));
        Stop("desktop service", _desktops.Dispose);
        Stop("window animator", _animator.Dispose);
        Stop("minimum probe", _minimumWorker.Dispose);
        Stop("overlays", _executor.HideOverlays);
    }

    private void Enqueue(object item)
    {
        if (_stopping)
            return;
        _inbox.Enqueue(item);
        Wake();
    }

    private void Wake()
    {
        try
        {
            _wake.Set();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void Stop(string what, Action stop)
    {
        try
        {
            stop();
        }
        catch (Exception ex)
        {
            _log.Error(Area, $"stopping {what} failed", ex);
        }
    }

    private async Task BridgeAsync()
    {
        try
        {
            var reader = _events.Events;
            while (await reader.WaitToReadAsync().ConfigureAwait(false))
            {
                while (reader.TryRead(out var raw))
                    _raw.Enqueue(raw);
                Wake();
            }
        }
        catch (Exception ex)
        {
            _log.Error(Area, "window event bridge stopped", ex);
        }
    }

    private void OwnerLoop()
    {
        while (!_stopping)
        {
            try
            {
                DrainInbox();
                DrainKeys();
                DrainRaw();
                RunMonitorRead();
                RunManagerTimers();
            }
            catch (Exception ex)
            {
                _log.Error(Area, "manager loop iteration failed", ex);
            }

            try
            {
                _wake.WaitOne(NextWait());
            }
            catch (Exception ex)
            {
                _log.Error(Area, "manager loop wait failed", ex);
                Thread.Sleep(50);
            }
        }
    }

    private void DrainInbox()
    {
        while (!_stopping && _inbox.TryDequeue(out var item))
        {
            switch (item)
            {
                case CoreEvent e:
                    Process(e);
                    break;
                case Action work:
                    RunWork(work);
                    break;
            }
        }
    }

    private void RunWork(Action work)
    {
        try
        {
            work();
        }
        catch (Exception ex)
        {
            _log.Error(Area, "tab bar request failed", ex);
        }
    }

    private void DrainKeys()
    {
        while (!_stopping && _keys.TryTake(out var action))
            Process(new ActionRequested(action));

        var dropped = _keys.TakeDroppedCount();
        if (dropped > 0)
            _log.Warn(Area, $"{dropped} keyboard actions dropped (manager busy)");
    }

    private void DrainRaw()
    {
        while (!_stopping && !_raw.IsEmpty)
        {
            _batch.Clear();
            while (_batch.Count < MaxRawBatch && _raw.TryDequeue(out var raw))
            {
                if (raw.Kind == RawEventKind.DisplayChanged)
                    _monitorsDue ??= _time.GetUtcNow() + DisplaySettle;
                else
                    _batch.Add(raw);
            }

            _translator.Coalesce(_batch);
            foreach (var raw in _batch)
            {
                _translated.Clear();
                var started = Stopwatch.GetTimestamp();
                _translator.Translate(raw, _translated);
                NoteSlow(started, () => $"reading {raw.Kind} of {Describe(raw.Window)}");
                foreach (var e in _translated)
                    Process(e);
            }
        }
    }

    // Display, work-area and DPI broadcasts come in bursts; one re-read after they settle covers them all.
    private void RunMonitorRead()
    {
        if (_monitorsDue is not { } due || due > _time.GetUtcNow())
            return;

        _monitorsDue = null;
        IReadOnlyList<MonitorInfo> monitors;
        try
        {
            monitors = Monitors.Read();
        }
        catch (Exception ex)
        {
            _log.Error(Area, "re-reading monitors failed", ex);
            return;
        }

        if (monitors.Count == 0)
            _log.Warn(Area, "no monitor reported after a display change; keeping the previous layout");
        else
            Process(new MonitorsChanged(monitors));
    }

    private void RunManagerTimers()
    {
        if (_manager.NextDue is { } due && due <= _time.GetUtcNow())
            Run(nameof(WindowManager.Tick), _manager.Tick);
    }

    private TimeSpan NextWait()
    {
        var now = _time.GetUtcNow();
        var wait = MaxWait;
        if (_manager.NextDue is { } due && due - now < wait)
            wait = due - now;
        if (_monitorsDue is { } monitorsDue && monitorsDue - now < wait)
            wait = monitorsDue - now;
        return wait < TimeSpan.Zero ? TimeSpan.Zero : wait;
    }

    private void Process(CoreEvent e)
    {
        Observe(e);
        Run(e, () => _manager.Handle(e));
    }

    // Follow-ups (placement failures, reconcile snapshots) are handled before the next queued event, in order.
    private void Run(object origin, Func<IReadOnlyList<Command>> step)
    {
        var reconciled = false;
        var steps = 0;
        Execute(origin, step, ref reconciled);
        while (_chain.TryDequeue(out var next))
        {
            if (++steps > MaxChainedEvents)
            {
                _log.Warn(Area, $"dropping {_chain.Count + 1} chained events after {Describe(origin)}");
                _chain.Clear();
                break;
            }

            Observe(next);
            Execute(next, () => _manager.Handle(next), ref reconciled);
        }
    }

    private void Execute(object origin, Func<IReadOnlyList<Command>> step, ref bool reconciled)
    {
        IReadOnlyList<Command> commands;
        var started = Stopwatch.GetTimestamp();
        try
        {
            commands = step();
        }
        catch (Exception ex)
        {
            _log.Error(Area, $"handling {Describe(origin)} failed; requesting a reconcile", ex);
            commands = [new CollectReconcileSnapshot()];
        }

        NoteSlow(started, () => $"handling {Describe(origin)}");
        if (Trace)
            TraceStep(origin, commands);

        _followUps.Clear();
        var reconcile = _executor.Execute(commands, _followUps);
        foreach (var followUp in _followUps)
            _chain.Enqueue(followUp);

        // One snapshot per chain: a reconcile that fails again waits for the periodic one instead of looping.
        if (reconcile && !reconciled)
        {
            reconciled = true;
            var collecting = Stopwatch.GetTimestamp();
            if (CollectReconcile() is { } snapshot)
                _chain.Enqueue(snapshot);
            NoteSlow(collecting, () => "collecting the reconcile snapshot");
        }
    }

    // The manager's thread must never wait on an app; a step this slow names the call that did.
    private void NoteSlow(long started, Func<string> what)
    {
        var elapsedMs = (int)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        if (elapsedMs >= SlowStepMs)
            _log.Warn("slow", $"{what()} took {elapsedMs} ms");
    }

    private ReconcileSnapshot? CollectReconcile()
    {
        try
        {
            var alive = _enumerator.EnumerateAsync().GetAwaiter().GetResult();
            var foreground = Native.GetForegroundWindow();
            return new ReconcileSnapshot(alive.BottomToTop, alive.DesktopOf, LeftButtonDown(),
                foreground == 0 ? null : new WindowId(foreground));
        }
        catch (Exception ex)
        {
            _log.Error(Area, "collecting the reconcile snapshot failed", ex);
            return null;
        }
    }

    // Keeps the maximize detection in step with what the manager was told by snapshots, and lets every desktop
    // switch move CDWM's own windows before the manager's overlay updates for it are shown.
    private void Observe(CoreEvent e)
    {
        if (_switchFollowUp.Observe(e) is { } refocus)
            _executor.Activate(refocus);

        switch (e)
        {
            case Startup startup:
                foreach (var snapshot in startup.BottomToTop)
                    _translator.Remember(snapshot);
                break;
            case ReconcileSnapshot reconcile:
                foreach (var snapshot in reconcile.Alive)
                    _translator.Remember(snapshot);
                break;
        }
    }

    private void FollowPointer(WindowId window, Point grab)
    {
        var hwnd = (nint)window.Value;
        var started = false;
        try
        {
            if (!Native.IsWindow(hwnd) || !Native.GetWindowRect(hwnd, out var origin))
                return;

            Enqueue(new Action(() => _executor.Activate(window)));
            RaiseRaw(RawEventKind.MoveSizeStart, window);
            started = true;

            var last = grab;
            while (!_stopping && LeftButtonDown() && Native.IsWindow(hwnd))
            {
                if (Native.GetCursorPos(out var cursor) && cursor.ToPoint() != last)
                {
                    last = cursor.ToPoint();
                    Native.SetWindowPos(hwnd, 0, origin.Left + last.X - grab.X, origin.Top + last.Y - grab.Y, 0, 0,
                        Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER |
                        Native.SWP_ASYNCWINDOWPOS);
                }

                Thread.Sleep(FollowInterval);
            }

            Thread.Sleep(FollowSettle);
        }
        catch (Exception ex)
        {
            _log.Error(Area, $"following the pointer with window {window} failed", ex);
        }
        finally
        {
            if (started)
                RaiseRaw(RawEventKind.MoveSizeEnd, window);
            Volatile.Write(ref _following, 0);
        }
    }

    private void RaiseRaw(RawEventKind kind, WindowId window)
    {
        _raw.Enqueue(new RawEvent(kind, window, Environment.TickCount64));
        Wake();
    }

    private static bool LeftButtonDown()
    {
        var key = Native.GetSystemMetrics(Native.SM_SWAPBUTTON) != 0 ? Native.VK_RBUTTON : Native.VK_LBUTTON;
        return (Native.GetAsyncKeyState(key) & 0x8000) != 0;
    }

    private void TraceStep(object origin, IReadOnlyList<Command> commands)
    {
        if (origin is LocationChanged or DragMoved && commands.Count == 0)
            return;

        var line = origin switch
        {
            WindowShown x => $"WindowShown {Snapshot(x.Window)}",
            CloakChanged x => $"CloakChanged {Snapshot(x.Window)}",
            ForegroundChanged { Window: { } w } => $"ForegroundChanged {Snapshot(w)}",
            MinimizeEnded x => $"MinimizeEnded {Snapshot(x.Window)}",
            MaximizeChanged x => $"MaximizeChanged {Snapshot(x.Window)}",
            TitleChanged x => $"TitleChanged {Snapshot(x.Window)}",
            ActionRequested x => $"ActionRequested {x.Action}",
            LocationChanged x => $"LocationChanged {Describe(x.Window)} {x.VisibleFrame}",
            PlacementFailed x => $"PlacementFailed {Describe(x.Window)} {x.Error}",
            Startup x => $"Startup monitors [{string.Join("; ", x.Monitors)}] layout {x.Layout} windows " +
                string.Join(" | ", x.BottomToTop.Select(w => $"{Snapshot(w)} desktop {x.DesktopOf.GetValueOrDefault(w.Id)}")),
            ReconcileSnapshot x => $"ReconcileSnapshot ({x.Alive.Count} windows)",
            _ => Describe(origin),
        };
        var produced = string.Join("; ", commands.Select(c => c switch
        {
            UpdateOverlays { Model: OverlayScene scene } => $"UpdateOverlays(stacks {scene.Stacks.Count})",
            UpdateOverlays => "UpdateOverlays",
            PersistSettings => "PersistSettings",
            _ => c.ToString(),
        }));
        _log.Info("trace", $"{line} -> [{produced}]");
    }

    private static string Snapshot(Core.Windows.WindowSnapshot s) =>
        $"window {s.Id} ({s.ProcessName}, {s.ClassName}, frame {s.VisibleFrame}, style {s.Style}, ex {s.ExStyle}, " +
        $"owner {s.Owner}, cloak {s.Cloak}, min {s.IsMinimized}, max {s.IsMaximized}, elevated {s.IsElevated})";

    private string Describe(object origin) => origin switch
    {
        CoreEvent e when WindowOf(e) is { } window => $"{e.GetType().Name} for {Describe(window)}",
        CoreEvent e => e.GetType().Name,
        _ => origin.ToString() ?? string.Empty,
    };

    // Process and class only: titles never reach the log.
    private string Describe(WindowId window) =>
        _manager.View.Windows.Get(window)?.Snapshot is { } s
            ? $"window {window} ({s.ProcessName}, {s.ClassName})"
            : $"window {window}";

    private static WindowId? WindowOf(CoreEvent e) => e switch
    {
        WindowShown x => x.Window.Id,
        WindowHidden x => x.Window,
        WindowDestroyed x => x.Window,
        CloakChanged x => x.Window.Id,
        ForegroundChanged x => x.Window?.Id,
        MinimizeStarted x => x.Window,
        MinimizeEnded x => x.Window.Id,
        MaximizeChanged x => x.Window.Id,
        MoveSizeStarted x => x.Window,
        MoveSizeEnded x => x.Window,
        DragMoved x => x.Window,
        TabTearOffRequested x => x.Window,
        LocationChanged x => x.Window,
        TitleChanged x => x.Window.Id,
        WindowDesktopChanged x => x.Window,
        PlacementFailed x => x.Window,
        _ => null,
    };
}
