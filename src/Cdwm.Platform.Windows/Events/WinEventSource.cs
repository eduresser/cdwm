using System.Runtime.InteropServices;
using System.Threading.Channels;
using Cdwm.Core.Geometry;
using Cdwm.Core.Manager;
using Cdwm.Platform.Windows.Interop;

namespace Cdwm.Platform.Windows.Events;

// Owns the WinEvent hooks and a hidden top-level window (display/work-area/DPI broadcasts) on one thread with its
// own message loop. Callbacks only copy into the channel: snapshot reads happen on the host's thread.
public sealed class WinEventSource : IDisposable
{
    private const string Area = "events";
    private const string WindowClassName = "CdwmEventSource";
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(5);

    private readonly (uint Min, uint Max)[] _ranges;

    private static WinEventSource? s_active;

    private readonly ILog _log;
    private readonly Channel<RawEvent> _channel =
        Channel.CreateUnbounded<RawEvent>(new UnboundedChannelOptions { SingleReader = true });
    private readonly nint[] _hooks;
    private readonly ManualResetEventSlim _ready = new(false);
    private readonly object _startLock = new();

    private Thread? _thread;
    private uint _threadId;
    private nint _instance;
    private nint _window;
    private bool _installed;
    private volatile bool _stopping;

    // Creation events are many (every child window too) and only the open-animation experiment needs them.
    public WinEventSource(ILog log, bool hookCreate = false)
    {
        ArgumentNullException.ThrowIfNull(log);
        _log = log;
        _ranges =
        [
            (Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_MINIMIZEEND),
            (hookCreate ? Native.EVENT_OBJECT_CREATE : Native.EVENT_OBJECT_DESTROY, Native.EVENT_OBJECT_NAMECHANGE),
            (Native.EVENT_OBJECT_CLOAKED, Native.EVENT_OBJECT_UNCLOAKED),
        ];
        _hooks = new nint[_ranges.Length];
    }

    public ChannelReader<RawEvent> Events => _channel.Reader;

    // Blocks until the hooks are installed; false when they could not be (already logged).
    public bool Start()
    {
        lock (_startLock)
        {
            ObjectDisposedException.ThrowIf(_stopping, this);
            if (_thread is not null)
                return _installed;

            if (Interlocked.CompareExchange(ref s_active, this, null) is not null)
                throw new InvalidOperationException("Only one WinEvent source can run at a time.");

            _thread = new Thread(Run)
            {
                IsBackground = true,
                Name = "cdwm-winevents",
                Priority = ThreadPriority.AboveNormal,
            };
            _thread.Start();
        }

        if (!_ready.Wait(StartTimeout))
            LogSafely("thread did not start in time");
        return _installed;
    }

    public void Dispose()
    {
        lock (_startLock)
        {
            if (_stopping)
                return;
            _stopping = true;
        }

        if (_thread is not null)
        {
            _ready.Wait(StartTimeout);
            if (_threadId != 0 && !Native.PostThreadMessageW(_threadId, Native.WM_QUIT, 0, 0))
                LogSafely($"could not stop thread (error {Marshal.GetLastPInvokeError()})");
            if (_thread != Thread.CurrentThread)
                _thread.Join(TimeSpan.FromSeconds(2));
        }

        _channel.Writer.TryComplete();
    }

    private void Run()
    {
        try
        {
            _threadId = Native.GetCurrentThreadId();
            _instance = Native.GetModuleHandleNull(0);
            _window = CreateBroadcastWindow();
            _installed = InstallHooks();
            _ready.Set();
            if (_installed)
                Pump();
        }
        catch (Exception ex)
        {
            LogSafely($"thread failed ({ex.GetType().Name}: {ex.Message})");
        }
        finally
        {
            Cleanup();
            _ready.Set();
            _channel.Writer.TryComplete();
        }
    }

    private void Pump()
    {
        while (true)
        {
            var result = Native.GetMessageW(out var msg, 0, 0, 0);
            if (result == 0)
                return;
            if (result < 0)
            {
                LogSafely($"message loop failed (error {Marshal.GetLastPInvokeError()})");
                return;
            }

            Native.DispatchMessageW(in msg);
        }
    }

    private unsafe bool InstallHooks()
    {
        for (var i = 0; i < _ranges.Length; i++)
        {
            var (min, max) = _ranges[i];
            _hooks[i] = Native.SetWinEventHook(
                min, max, 0, &WinEventProc, 0, 0, Native.WINEVENT_OUTOFCONTEXT | Native.WINEVENT_SKIPOWNPROCESS);
            if (_hooks[i] == 0)
            {
                LogSafely($"hook 0x{min:X4}-0x{max:X4} failed (error {Marshal.GetLastPInvokeError()})");
                return false;
            }
        }

        return true;
    }

    private void Cleanup()
    {
        try
        {
            for (var i = 0; i < _hooks.Length; i++)
            {
                if (_hooks[i] != 0)
                    Native.UnhookWinEvent(_hooks[i]);
                _hooks[i] = 0;
            }

            if (_window != 0)
            {
                Native.DestroyWindow(_window);
                Native.UnregisterClassW(WindowClassName, _instance);
            }

            _window = 0;
        }
        catch (Exception ex)
        {
            LogSafely($"cleanup failed ({ex.GetType().Name}: {ex.Message})");
        }
        finally
        {
            Interlocked.CompareExchange(ref s_active, null, this);
        }
    }

    // Broadcasts (display and setting changes) reach only top-level windows, so this is not a message-only window.
    private unsafe nint CreateBroadcastWindow()
    {
        fixed (char* className = WindowClassName)
        {
            var windowClass = new Native.WNDCLASSEXW
            {
                cbSize = (uint)sizeof(Native.WNDCLASSEXW),
                lpfnWndProc = &WindowProc,
                hInstance = _instance,
                lpszClassName = className,
            };
            if (Native.RegisterClassExW(in windowClass) == 0)
            {
                LogSafely($"window class registration failed (error {Marshal.GetLastPInvokeError()})");
                return 0;
            }
        }

        var window = Native.CreateWindowExW(
            Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE, WindowClassName, null, Native.WS_POPUP,
            0, 0, 0, 0, 0, 0, _instance, 0);
        if (window == 0)
            LogSafely($"window creation failed, monitor changes will not be seen (error {Marshal.GetLastPInvokeError()})");
        return window;
    }

    [UnmanagedCallersOnly]
    private static void WinEventProc(
        nint hook, uint winEvent, nint hwnd, int idObject, int idChild, uint eventThread, uint eventTimeMs)
    {
        if (idObject != Native.OBJID_WINDOW || idChild != Native.CHILDID_SELF || hwnd == 0)
            return;

        var self = s_active;
        if (self is null)
            return;

        try
        {
            if (RawEvent.TryKindOf(winEvent, out var kind))
                self.Post(kind, hwnd);
        }
        catch (Exception ex)
        {
            self.LogSafely($"callback for event 0x{winEvent:X4} hwnd 0x{hwnd:X} failed ({ex.GetType().Name}: {ex.Message})");
        }
    }

    [UnmanagedCallersOnly]
    private static nint WindowProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        var self = s_active;
        if (self is not null && hwnd == self._window)
        {
            try
            {
                if (IsDisplayChange(msg, wParam))
                    self.Post(RawEventKind.DisplayChanged, 0);
            }
            catch (Exception ex)
            {
                self.LogSafely($"message 0x{msg:X4} failed ({ex.GetType().Name}: {ex.Message})");
            }
        }

        return Native.DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    private static bool IsDisplayChange(uint msg, nint wParam) =>
        msg == Native.WM_DISPLAYCHANGE
        || msg == Native.WM_DPICHANGED
        || (msg == Native.WM_SETTINGCHANGE && wParam == Native.SPI_SETWORKAREA);

    private void Post(RawEventKind kind, nint hwnd) =>
        _channel.Writer.TryWrite(new RawEvent(kind, new WindowId(hwnd), Environment.TickCount64));

    private void LogSafely(string message)
    {
        try
        {
            _log.Warn(Area, message);
        }
        catch (Exception)
        {
        }
    }
}
