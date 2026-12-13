using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Cdwm.Core.Geometry;
using Cdwm.Core.Workspaces;
using Cdwm.Platform.Windows.Input;
using Cdwm.Platform.Windows.Interop;
using Cdwm.Platform.Windows.VirtualDesktops.Win10;
using Cdwm.Platform.Windows.VirtualDesktops.Win11;
using Cdwm.Platform.Windows.Windowing;

namespace Cdwm.Platform.Windows.VirtualDesktops;

// Owns the only thread that touches the virtual desktop COM objects; callers enqueue work and await it.
public sealed class VirtualDesktopService : IDisposable
{
    public const int UnavailableAfterFailures = 20;

    internal const string InterfacesChangedReason = "Windows desktop interfaces changed after an update";
    internal const string NotRespondingReason = "Windows virtual desktops are not responding";

    private const int RPC_E_DISCONNECTED = unchecked((int)0x80010108);
    private const int RPC_S_SERVER_UNAVAILABLE = unchecked((int)0x800706BA);
    private const int CO_E_OBJNOTCONNECTED = unchecked((int)0x800401FD);
    private const int E_NOINTERFACE = unchecked((int)0x80004002);
    private const int REGDB_E_CLASSNOTREG = unchecked((int)0x80040154);

    private static readonly TimeSpan NativeSwitchTimeout = TimeSpan.FromSeconds(1);
    private const int NativeSwitchPollMs = 15;

    private readonly int _build;
    private readonly Func<DesktopBackendKind, IVirtualDesktopBackend?> _factory;
    private readonly Action<string> _log;
    private readonly ConcurrentQueue<Action> _work = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly object _startLock = new();
    private readonly ManualResetEvent _pause = new(false);

    private Thread? _thread;
    private volatile bool _stopping;
    private volatile DesktopCapabilities _capabilities;
    private volatile bool _animationsOn;
    private DesktopCapabilities? _supported;
    private IVirtualDesktopBackend? _backend;
    private bool _connected;
    private int _failures;
    private string? _lastFailure;

    public VirtualDesktopService(Action<string>? log = null)
        : this(Environment.OSVersion.Version.Build, log)
    {
    }

    public VirtualDesktopService(int build, Action<string>? log = null)
        : this(build, CreateBackend, log)
    {
    }

    internal VirtualDesktopService(
        int build, Func<DesktopBackendKind, IVirtualDesktopBackend?> factory, Action<string>? log)
    {
        ArgumentNullException.ThrowIfNull(factory);
        _build = build;
        _factory = factory;
        _log = log ?? (_ => { });
        Kind = BackendSelection.Select(build);
        _capabilities = DesktopCapabilities.Unavailable(UnsupportedReason(build));
    }

    public DesktopBackendKind Kind { get; }

    public DesktopCapabilities Capabilities => _capabilities;

    // CDWM's own animation setting; Windows' "Animation effects" switch is read at each switch.
    public bool AnimationsOn
    {
        get => _animationsOn;
        set => _animationsOn = value;
    }

    // Raised after every executed plan (success or failure) so the poller re-reads the layout at once.
    public event Action? LayoutMayHaveChanged;

    public Task<DesktopCapabilities> StartAsync()
    {
        lock (_startLock)
        {
            ObjectDisposedException.ThrowIf(_stopping, this);
            if (_thread is null)
            {
                _thread = new Thread(Pump) { IsBackground = true, Name = "cdwm-desktops" };
                _thread.SetApartmentState(ApartmentState.STA);
                _thread.Start();
            }
        }

        return InvokeAsync(Probe, _capabilities);
    }

    // Reads the layout; null when it cannot be read. Drives the retry, degrade and recover rules.
    public Task<DesktopLayout?> PollAsync() => InvokeAsync(PollCore, null);

    public Task<bool> ExecuteAsync(
        WorkspacePlan plan, Action<WindowId>? focus = null, Action<PlaceWindowOp>? place = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.IsEmpty)
            return Task.FromResult(true);
        return InvokeAsync(() => ExecuteCore(plan, focus, place), false);
    }

    public Task<Guid?> GetWindowDesktopIdAsync(WindowId window) => InvokeAsync(() => DesktopOf(window), null);

    public void Dispose()
    {
        lock (_startLock)
        {
            if (_stopping)
                return;
            _stopping = true;
        }

        _wake.Set();
        _pause.Set();
        if (_thread is not null && _thread != Thread.CurrentThread)
            _thread.Join(TimeSpan.FromSeconds(2));
    }

    private static IVirtualDesktopBackend? CreateBackend(DesktopBackendKind kind) => kind switch
    {
        DesktopBackendKind.Windows10 => new Win10Backend(),
        DesktopBackendKind.Windows11_24H2 => new Win11Backend(),
        _ => null,
    };

    private static string UnsupportedReason(int build) => $"Windows build {build} is not supported";

    private Task<T> InvokeAsync<T>(Func<T> work, T fallback)
    {
        if (_thread is null || _stopping)
            return Task.FromResult(fallback);

        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _work.Enqueue(() =>
        {
            try
            {
                completion.TrySetResult(work());
            }
            catch (Exception ex)
            {
                _log($"virtual desktops: unexpected {ex.GetType().Name} (0x{ex.HResult:X8})");
                completion.TrySetResult(fallback);
            }
        });
        _wake.Set();
        if (_stopping)
            completion.TrySetResult(fallback);
        return completion.Task;
    }

    // A managed wait on an STA thread pumps COM and window messages while idle.
    private void Pump()
    {
        try
        {
            while (!_stopping)
            {
                while (_work.TryDequeue(out var item))
                    item();
                if (!_stopping)
                    _wake.WaitOne();
            }
        }
        catch (Exception ex)
        {
            _log($"virtual desktops: thread stopped ({ex.GetType().Name}: 0x{ex.HResult:X8})");
        }
        finally
        {
            DisposeBackend();
            _capabilities = DesktopCapabilities.Unavailable(NotRespondingReason);
            while (_work.TryDequeue(out var item))
                SafeRun(item);
        }
    }

    private void SafeRun(Action item)
    {
        try
        {
            item();
        }
        catch (Exception ex)
        {
            _log($"virtual desktops: work item failed after stop ({ex.GetType().Name})");
        }
    }

    private DesktopCapabilities Probe()
    {
        _log($"virtual desktops: Windows build {_build}, backend {Kind}");
        if (Kind == DesktopBackendKind.Unsupported)
            return Degrade(UnsupportedReason(_build));

        _backend ??= _factory(Kind);
        if (_backend is null)
            return Degrade(UnsupportedReason(_build));

        _supported = new DesktopCapabilities(true, _backend.CanReorder, _backend.AnimatedSwitch, null);
        try
        {
            ConnectBackend();
            var layout = _backend.ReadLayout();
            _capabilities = _supported;
            _failures = 0;
            _lastFailure = null;
            _log($"virtual desktops: probe ok ({layout.Desktops.Count} desktops)");
        }
        catch (Exception ex)
        {
            _connected = false;
            _log($"virtual desktops: probe failed ({Describe(ex)})");
            _lastFailure = Describe(ex);
            Degrade(ReasonFor(ex));
        }

        return _capabilities;
    }

    private DesktopCapabilities Degrade(string reason)
    {
        _capabilities = DesktopCapabilities.Unavailable(reason);
        _log($"virtual desktops: unavailable — {reason}");
        return _capabilities;
    }

    private DesktopLayout? PollCore()
    {
        if (_backend is null || _supported is null)
            return null;

        try
        {
            var layout = Call("read layout", b => b.ReadLayout());
            if (!_capabilities.Available)
                _log("virtual desktops: available again");
            _capabilities = _supported;
            _failures = 0;
            _lastFailure = null;
            return layout;
        }
        catch (Exception ex)
        {
            _connected = false;
            _failures++;
            var description = Describe(ex);
            if (description != _lastFailure)
                _log($"virtual desktops: read layout failed ({description}), retrying every poll");
            _lastFailure = description;
            if (_failures >= UnavailableAfterFailures && _capabilities.Available)
                Degrade(NotRespondingReason);
            return null;
        }
    }

    private bool ExecuteCore(WorkspacePlan plan, Action<WindowId>? focus, Action<PlaceWindowOp>? place)
    {
        try
        {
            if (_backend is null || !_capabilities.Available)
                return false;

            Guid? created = null;
            foreach (var op in plan.Ops)
            {
                try
                {
                    created = Run(op, created, focus, place);
                }
                catch (Exception ex)
                {
                    if (IsStale(ex) || ex is InvalidComObjectException)
                        _connected = false;
                    _log($"virtual desktops: {op.GetType().Name} failed ({Describe(ex)}), plan stopped");
                    return false;
                }
            }

            return true;
        }
        finally
        {
            RaiseLayoutMayHaveChanged();
        }
    }

    private Guid? Run(DesktopOp op, Guid? created, Action<WindowId>? focus, Action<PlaceWindowOp>? place)
    {
        switch (op)
        {
            case RemoveDesktop remove:
                Call("remove desktop", b => b.RemoveDesktop(remove.Id, remove.Fallback));
                return created;

            case CreateDesktop create:
                var id = Call("create desktop", b => b.CreateDesktop());
                if (create.Index == 0)
                    Call("move desktop", b => b.MoveDesktop(id, 0));
                return id;

            case MoveWindowToDesktop move:
                var target = Resolve(move.Target, created);
                var hwnd = (nint)move.Window.Value;
                var own = IsOwnWindow(hwnd);
                Call("move window", b => b.MoveWindowToDesktop(hwnd, target, own));
                return created;

            case SwitchDesktop switchTo:
                var desktop = Resolve(switchTo.Target, created);
                if (!TrySwitchNatively(desktop))
                {
                    var animated = _capabilities.AnimatedSwitch;
                    Call("switch desktop", b => b.SwitchDesktop(desktop, animated));
                }

                return created;

            case PlaceWindowOp placeWindow:
                place?.Invoke(placeWindow);
                return created;

            case FocusWindow focusWindow:
                focus?.Invoke(focusWindow.Window);
                return created;

            default:
                throw new NotSupportedException($"Unknown desktop op {op.GetType().Name}.");
        }
    }

    // False when the API switch must run: not a neighbour, animations off, input blocked or Windows did not follow.
    private bool TrySwitchNatively(Guid desktop)
    {
        var windows10 = Kind == DesktopBackendKind.Windows10;
        var animationsOn = _animationsOn && WindowAnimator.EffectsOn();
        if (!windows10 || !animationsOn)
            return false;

        var layout = Call("read layout", b => b.ReadLayout());
        var direction = NativeSwitch.Direction(layout.CurrentIndex, IndexOf(layout, desktop), animationsOn, windows10);
        if (direction is not { } step)
            return false;

        if (!WorkspaceShortcutInjector.Inject(step))
        {
            _log("virtual desktops: native switch shortcut could not be sent, using the API switch");
            return false;
        }

        var deadline = Environment.TickCount64 + (long)NativeSwitchTimeout.TotalMilliseconds;
        while (Environment.TickCount64 < deadline && !_stopping)
        {
            // A managed wait keeps the STA thread pumping while Windows plays the slide.
            _pause.WaitOne(NativeSwitchPollMs);
            if (Call("read layout", b => b.ReadLayout()).Current?.Id == desktop)
                return true;
        }

        _log("virtual desktops: native switch did not arrive in time, using the API switch");
        return false;
    }

    private static int IndexOf(DesktopLayout layout, Guid desktop)
    {
        for (var i = 0; i < layout.Desktops.Count; i++)
        {
            if (layout.Desktops[i].Id == desktop)
                return i;
        }

        return -1;
    }

    private Guid? DesktopOf(WindowId window)
    {
        if (_backend is null || !_capabilities.Available)
            return null;
        try
        {
            return Call("window desktop", b => b.GetWindowDesktopId((nint)window.Value));
        }
        catch (Exception ex)
        {
            _log($"virtual desktops: window desktop failed ({Describe(ex)})");
            return null;
        }
    }

    // Explorer restarts leave dead proxies behind: re-create them and retry the call once.
    private T Call<T>(string operation, Func<IVirtualDesktopBackend, T> call)
    {
        var backend = _backend ?? throw new InvalidOperationException("No virtual desktop backend.");
        if (!_connected)
            ConnectBackend();

        try
        {
            return call(backend);
        }
        catch (Exception ex) when (IsStale(ex) || ex is InvalidComObjectException)
        {
            _log($"virtual desktops: {operation} hit a stale connection ({Describe(ex)}), reconnecting");
            _connected = false;
            ConnectBackend();
            return call(backend);
        }
    }

    private void Call(string operation, Action<IVirtualDesktopBackend> call) =>
        Call(operation, b =>
        {
            call(b);
            return true;
        });

    private void ConnectBackend()
    {
        _backend!.Connect();
        _connected = true;
    }

    private void DisposeBackend()
    {
        try
        {
            _backend?.Dispose();
        }
        catch (Exception ex)
        {
            _log($"virtual desktops: release failed ({ex.GetType().Name})");
        }

        _backend = null;
        _connected = false;
    }

    private void RaiseLayoutMayHaveChanged()
    {
        try
        {
            LayoutMayHaveChanged?.Invoke();
        }
        catch (Exception ex)
        {
            _log($"virtual desktops: layout change listener failed ({ex.GetType().Name})");
        }
    }

    private static Guid Resolve(DesktopRef target, Guid? created) => target switch
    {
        DesktopRef.Existing existing => existing.Id,
        DesktopRef.Created when created is { } id => id,
        _ => throw new InvalidOperationException("Plan references a created desktop before creating one."),
    };

    private static bool IsOwnWindow(nint hwnd)
    {
        Native.GetWindowThreadProcessId(hwnd, out var processId);
        return processId == (uint)Environment.ProcessId;
    }

    private static bool IsStale(Exception ex) =>
        ex.HResult is RPC_E_DISCONNECTED or RPC_S_SERVER_UNAVAILABLE or CO_E_OBJNOTCONNECTED;

    private static string ReasonFor(Exception ex) =>
        ex is InvalidCastException || ex.HResult is E_NOINTERFACE or REGDB_E_CLASSNOTREG
            ? InterfacesChangedReason
            : NotRespondingReason;

    private static string Describe(Exception ex) => $"{ex.GetType().Name}: 0x{ex.HResult:X8}";
}
