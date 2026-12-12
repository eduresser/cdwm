using Cdwm.Core.Workspaces;

namespace Cdwm.Platform.Windows.VirtualDesktops;

// Desktop notifications do not reach an elevated process, so the layout is polled instead.
public sealed class DesktopPoller : IDisposable
{
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromMilliseconds(250);

    private static readonly DesktopLayout NoLayout = new(Array.Empty<DesktopInfo>(), -1);

    private readonly VirtualDesktopService _service;
    private readonly Action<DesktopLayout, DesktopCapabilities> _post;
    private readonly Action<string> _log;
    private readonly TimeSpan _interval;
    private readonly AutoResetEvent _wake = new(false);
    private readonly object _startLock = new();

    private Thread? _thread;
    private volatile bool _stopping;
    private DesktopLayout? _lastLayout;
    private DesktopCapabilities? _lastCapabilities;

    public DesktopPoller(
        VirtualDesktopService service,
        Action<DesktopLayout, DesktopCapabilities> post,
        Action<string>? log = null,
        TimeSpan? interval = null)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(post);
        _service = service;
        _post = post;
        _log = log ?? (_ => { });
        _interval = interval ?? DefaultInterval;
        if (_interval <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(interval), _interval, "Poll interval must be positive.");
    }

    public void Start()
    {
        lock (_startLock)
        {
            ObjectDisposedException.ThrowIf(_stopping, this);
            if (_thread is not null)
                return;

            _service.LayoutMayHaveChanged += RequestPoll;
            _thread = new Thread(Loop) { IsBackground = true, Name = "cdwm-desktop-poll" };
            _thread.Start();
        }
    }

    // Called after every foreground change and every executed plan.
    public void RequestPoll()
    {
        if (!_stopping)
            _wake.Set();
    }

    public void Dispose()
    {
        lock (_startLock)
        {
            if (_stopping)
                return;
            _stopping = true;
        }

        _service.LayoutMayHaveChanged -= RequestPoll;
        _wake.Set();
        if (_thread is not null && _thread != Thread.CurrentThread)
            _thread.Join(TimeSpan.FromSeconds(2));
    }

    private void Loop()
    {
        while (!_stopping)
        {
            PollOnce();
            if (!_stopping)
                _wake.WaitOne(_interval);
        }
    }

    private void PollOnce()
    {
        try
        {
            var layout = _service.PollAsync().GetAwaiter().GetResult();
            var capabilities = _service.Capabilities;
            var layoutChanged = layout is not null && !SameLayout(layout, _lastLayout);
            if (!layoutChanged && capabilities == _lastCapabilities)
                return;

            if (layout is not null)
                _lastLayout = layout;
            _lastCapabilities = capabilities;
            _post(_lastLayout ?? NoLayout, capabilities);
        }
        catch (Exception ex)
        {
            _log($"desktop poller: poll failed ({ex.GetType().Name}: 0x{ex.HResult:X8})");
        }
    }

    private static bool SameLayout(DesktopLayout a, DesktopLayout? b)
    {
        if (b is null || a.CurrentIndex != b.CurrentIndex || a.Desktops.Count != b.Desktops.Count)
            return false;
        for (var i = 0; i < a.Desktops.Count; i++)
        {
            if (a.Desktops[i] != b.Desktops[i])
                return false;
        }

        return true;
    }
}
