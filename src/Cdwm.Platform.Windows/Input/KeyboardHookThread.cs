using System.Runtime.InteropServices;
using Cdwm.Core.Input;
using Cdwm.Platform.Windows.Interop;

namespace Cdwm.Platform.Windows.Input;

// Owns the low-level keyboard hook, the raw-input watchdog and the resize repeat timer on one dedicated thread
// with its own message loop. The hook callback must stay allocation-, lock- and I/O-free: Windows removes hooks
// that answer late.
public sealed class KeyboardHookThread : IDisposable
{
    private const string WindowClassName = "CdwmKeyboardHook";
    private const nuint ResizeTimerId = 1;
    private const nuint WatchdogTimerId = 2;
    private const uint WM_CALLBACK_FAULT = Native.WM_APP + 1;
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(5);

    private static KeyboardHookThread? s_active;

    private readonly ChordMachine _machine;
    private readonly TouchpadSwipeSource _touchpad;
    private readonly Action<string> _log;
    private readonly HookWatchdog _watchdog = new();
    private readonly ManualResetEventSlim _ready = new(false);
    private readonly object _startLock = new();

    private Thread? _thread;
    private uint _threadId;
    private nint _instance;
    private nint _window;
    private nint _hook;
    private bool _rawInputRegistered;
    private bool _touchpadRegistered;
    private bool _hidSeen;
    private bool _installed;
    private volatile bool _stopping;
    private Exception? _callbackFault;
    private long _callbackFaults;

    public KeyboardHookThread(Keymap keymap, IKeyActionSink sink, Action<string>? log = null)
    {
        ArgumentNullException.ThrowIfNull(keymap);
        ArgumentNullException.ThrowIfNull(sink);
        _machine = new ChordMachine(keymap, sink);
        _touchpad = new TouchpadSwipeSource(sink, log ?? (_ => { }));
        _log = log ?? (_ => { });
    }

    public long WatchdogReinstalls => _watchdog.ReinstallCount;

    // Blocks until the hook is installed; false when it could not be (already logged).
    public bool Start()
    {
        lock (_startLock)
        {
            ObjectDisposedException.ThrowIf(_stopping, this);
            if (_thread is not null)
                return _installed;

            if (Interlocked.CompareExchange(ref s_active, this, null) is not null)
                throw new InvalidOperationException("Only one keyboard hook thread can run at a time.");

            _thread = new Thread(Run)
            {
                IsBackground = true,
                Name = "cdwm-keyboard",
                Priority = ThreadPriority.Highest,
            };
            _thread.Start();
        }

        if (!_ready.Wait(StartTimeout))
            _log("keyboard hook: thread did not start in time");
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

        if (_thread is null)
            return;

        _ready.Wait(StartTimeout);
        if (_threadId != 0 && !Native.PostThreadMessageW(_threadId, Native.WM_QUIT, 0, 0))
            _log($"keyboard hook: could not stop thread (error {Marshal.GetLastPInvokeError()})");
        if (_thread != Thread.CurrentThread)
            _thread.Join(TimeSpan.FromSeconds(2));
    }

    private void Run()
    {
        try
        {
            _threadId = Native.GetCurrentThreadId();
            _instance = Native.GetModuleHandleNull(0);
            _window = CreateMessageWindow();
            _rawInputRegistered = _window != 0 && RegisterRawInput(_window, Native.RIDEV_INPUTSINK);
            if (!_rawInputRegistered)
                _log($"keyboard hook: raw input unavailable, watchdog disabled (error {Marshal.GetLastPInvokeError()})");

            _touchpadRegistered = _window != 0 && TouchpadSwipeSource.Register(_window, Native.RIDEV_INPUTSINK);
            _log(_touchpadRegistered
                ? "touchpad: raw input registered"
                : $"touchpad: raw input registration failed (error {Marshal.GetLastPInvokeError()})");
            _installed = InstallHook();
            _ready.Set();
            if (_installed)
                Pump();
        }
        catch (Exception ex)
        {
            _log($"keyboard hook: thread failed ({ex.GetType().Name}: {ex.Message})");
        }
        finally
        {
            Cleanup();
            _ready.Set();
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
                _log($"keyboard hook: message loop failed (error {Marshal.GetLastPInvokeError()})");
                return;
            }

            Native.DispatchMessageW(in msg);
        }
    }

    private unsafe bool InstallHook()
    {
        _hook = Native.SetWindowsHookExW(Native.WH_KEYBOARD_LL, &HookProc, _instance, 0);
        if (_hook != 0)
            return true;

        _log($"keyboard hook: install failed (error {Marshal.GetLastPInvokeError()})");
        return false;
    }

    private void Reinstall()
    {
        if (_hook != 0)
            Native.UnhookWindowsHookEx(_hook);
        _hook = 0;
        ResyncMachine();
        if (InstallHook())
        {
            _log($"keyboard hook: stopped responding, reinstalled ({_watchdog.ReinstallCount} so far; "
                + $"unseen key 0x{_watchdog.LastTriggerVk:X2})");
        }
    }

    private void ResyncMachine()
    {
        var dueBefore = _machine.NextDueMs;
        _machine.Resync(IsPhysicallyDown);
        if (_machine.NextDueMs != dueBefore)
            ArmResizeTimer(Environment.TickCount64);
    }

    private static bool IsPhysicallyDown(ushort vk) => (Native.GetAsyncKeyState(vk) & 0x8000) != 0;

    private void ResetMachine()
    {
        _machine.Reset();
        if (_window != 0)
            Native.KillTimer(_window, ResizeTimerId);
    }

    private void Cleanup()
    {
        try
        {
            if (_hook != 0)
                Native.UnhookWindowsHookEx(_hook);
            _hook = 0;
            if (_rawInputRegistered)
                RegisterRawInput(0, Native.RIDEV_REMOVE);
            if (_touchpadRegistered)
                TouchpadSwipeSource.Register(0, Native.RIDEV_REMOVE);
            _touchpad.Dispose();
            if (_window != 0)
            {
                Native.KillTimer(_window, ResizeTimerId);
                Native.KillTimer(_window, WatchdogTimerId);
                Native.DestroyWindow(_window);
                Native.UnregisterClassW(WindowClassName, _instance);
            }

            _window = 0;
        }
        catch (Exception ex)
        {
            _log($"keyboard hook: cleanup failed ({ex.GetType().Name}: {ex.Message})");
        }
        finally
        {
            Interlocked.CompareExchange(ref s_active, null, this);
        }
    }

    private unsafe nint CreateMessageWindow()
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
                _log($"keyboard hook: window class registration failed (error {Marshal.GetLastPInvokeError()})");
                return 0;
            }
        }

        var window = Native.CreateWindowExW(
            0, WindowClassName, null, 0, 0, 0, 0, 0, Native.HWND_MESSAGE, 0, _instance, 0);
        if (window == 0)
            _log($"keyboard hook: message window creation failed (error {Marshal.GetLastPInvokeError()})");
        return window;
    }

    private static unsafe bool RegisterRawInput(nint window, uint flags)
    {
        var device = new Native.RAWINPUTDEVICE
        {
            usUsagePage = Native.HID_USAGE_PAGE_GENERIC,
            usUsage = Native.HID_USAGE_GENERIC_KEYBOARD,
            dwFlags = flags,
            hwndTarget = window,
        };
        return Native.RegisterRawInputDevices(&device, 1, (uint)sizeof(Native.RAWINPUTDEVICE));
    }

    [UnmanagedCallersOnly]
    private static nint HookProc(int code, nint wParam, nint lParam)
    {
        var self = s_active;
        if (code < 0 || self is null)
            return Native.CallNextHookEx(0, code, wParam, lParam);
        return self.OnKey(code, wParam, lParam);
    }

    private unsafe nint OnKey(int code, nint wParam, nint lParam)
    {
        try
        {
            var info = (Native.KBDLLHOOKSTRUCT*)lParam;
            var now = Environment.TickCount64;
            _watchdog.NoteHook(info->vkCode, now);

            var vk = info->vkCode > ushort.MaxValue ? ushort.MaxValue : (ushort)info->vkCode;
            var keyEvent = new KeyEvent(
                vk, (info->flags & Native.LLKHF_UP) != 0, MaskKeyInjector.IsOurs(info->dwExtraInfo), now);

            var dueBefore = _machine.NextDueMs;
            var decision = _machine.Handle(in keyEvent);
            if (decision.InjectMaskFirst)
                MaskKeyInjector.Inject();
            if (_machine.NextDueMs != dueBefore)
                ArmResizeTimer(now);
            if (decision.Swallow)
                return 1;
        }
        catch (Exception ex)
        {
            NoteCallbackFault(ex);
        }

        return Native.CallNextHookEx(0, code, wParam, lParam);
    }

    // Logging is not allowed inside the hook callback: record the fault and log it from the message loop.
    private void NoteCallbackFault(Exception ex)
    {
        try
        {
            ResetMachine();
            _callbackFault = ex;
            _callbackFaults++;
            Native.PostMessageW(_window, WM_CALLBACK_FAULT, 0, 0);
        }
        catch (Exception)
        {
            _machine.Reset();
        }
    }

    private void ArmResizeTimer(long nowMs)
    {
        var due = _machine.NextDueMs;
        if (due == long.MaxValue)
        {
            Native.KillTimer(_window, ResizeTimerId);
            return;
        }

        Native.SetTimer(_window, ResizeTimerId, DelayUntil(due, nowMs), 0);
    }

    private static uint DelayUntil(long dueMs, long nowMs) =>
        (uint)Math.Clamp(dueMs - nowMs, Native.USER_TIMER_MINIMUM, int.MaxValue);

    [UnmanagedCallersOnly]
    private static nint WindowProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        var self = s_active;
        if (self is not null && hwnd == self._window)
        {
            try
            {
                if (self.OnMessage(msg, wParam, lParam))
                    return 0;
            }
            catch (Exception ex)
            {
                self.LogSafely($"keyboard hook: message 0x{msg:X4} failed ({ex.GetType().Name}: {ex.Message})");
            }
        }

        return Native.DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    private bool OnMessage(uint msg, nint wParam, nint lParam)
    {
        switch (msg)
        {
            case Native.WM_TIMER when (nuint)wParam == ResizeTimerId:
                OnResizeTimer();
                return true;
            case Native.WM_TIMER when (nuint)wParam == WatchdogTimerId:
                OnWatchdogTimer();
                return true;
            case Native.WM_INPUT:
                OnRawInput(lParam);
                return false;
            case WM_CALLBACK_FAULT:
                var fault = _callbackFault;
                LogSafely($"keyboard hook: callback failed, state reset ({_callbackFaults} so far; "
                    + $"{fault?.GetType().Name}: {fault?.Message})");
                return true;
            default:
                return false;
        }
    }

    private void OnResizeTimer()
    {
        Native.KillTimer(_window, ResizeTimerId);
        var now = Environment.TickCount64;
        try
        {
            _machine.Tick(now);
        }
        catch (Exception ex)
        {
            ResetMachine();
            LogSafely($"keyboard hook: resize repeat failed, state reset ({ex.GetType().Name}: {ex.Message})");
            return;
        }

        ArmResizeTimer(now);
    }

    private void OnWatchdogTimer()
    {
        Native.KillTimer(_window, WatchdogTimerId);
        var now = Environment.TickCount64;
        if (_watchdog.ShouldReinstall(now))
            Reinstall();
        ArmWatchdogTimer(now);
    }

    private void ArmWatchdogTimer(long nowMs)
    {
        var due = _watchdog.NextCheckMs;
        if (due != long.MaxValue)
            Native.SetTimer(_window, WatchdogTimerId, DelayUntil(due, nowMs), 0);
    }

    private unsafe void OnRawInput(nint rawInput)
    {
        var header = default(Native.RAWINPUTHEADER);
        var headerBytes = (uint)sizeof(Native.RAWINPUTHEADER);
        if (Native.GetRawInputData(rawInput, Native.RID_HEADER, &header, ref headerBytes, headerBytes) == uint.MaxValue)
            return;
        if (header.dwType == Native.RIM_TYPEHID)
        {
            if (!_hidSeen)
            {
                _hidSeen = true;
                LogSafely("touchpad: first HID report received");
            }

            try
            {
                _touchpad.OnRawInput(rawInput, header.hDevice);
            }
            catch (Exception ex)
            {
                LogSafely($"touchpad: swipe reading failed ({ex.GetType().Name}: {ex.Message})");
            }

            return;
        }

        const int BufferSize = 64;
        var buffer = stackalloc byte[BufferSize];
        var size = (uint)BufferSize;
        var read = Native.GetRawInputData(
            rawInput, Native.RID_INPUT, buffer, ref size, (uint)sizeof(Native.RAWINPUTHEADER));
        if (read == uint.MaxValue || read < sizeof(Native.RAWINPUTKEYBOARD))
            return;

        ref readonly var data = ref *(Native.RAWINPUTKEYBOARD*)buffer;
        if (data.header.dwType != Native.RIM_TYPEKEYBOARD || (data.keyboard.Flags & Native.RI_KEY_BREAK) != 0)
            return;

        var now = Environment.TickCount64;
        var hadPending = _watchdog.NextCheckMs != long.MaxValue;
        _watchdog.NoteRawKeyDown(data.keyboard.VKey, now);
        if (!hadPending)
            ArmWatchdogTimer(now);
    }

    private void LogSafely(string message)
    {
        try
        {
            _log(message);
        }
        catch (Exception)
        {
        }
    }
}
