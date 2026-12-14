namespace Cdwm.Platform.Windows.Input;

// Windows silently drops a low-level hook that once exceeded its timeout. Raw input keeps arriving, so a raw
// key-down the hook never saw means the hook is gone.
internal sealed class HookWatchdog
{
    public const long ResponseWindowMs = 500;

    // Raw input also reports keys the hook is not allowed to see (an elevated window while CDWM is not elevated);
    // this bounds the reinstall rate in that case.
    public const long MinReinstallIntervalMs = 1000;

    private const int KeyCount = 256;

    // Raw input reports keys without a virtual key as 0xFF: the fake shifts laptop keyboards wrap around arrows
    // and other navigation keys, and Fn scancodes. The hook never sees those, so they say nothing about it.
    private const ushort NoVirtualKey = 0xFF;

    private readonly long[] _lastHookMs = new long[KeyCount];
    private bool _pending;
    private ushort _pendingVk;
    private long _pendingSinceMs;
    private long _lastReinstallMs = long.MinValue / 2;

    public HookWatchdog()
    {
        Array.Fill(_lastHookMs, long.MinValue / 2);
    }

    public long ReinstallCount { get; private set; }

    public ushort LastTriggerVk { get; private set; }

    public long NextCheckMs => _pending ? _pendingSinceMs + ResponseWindowMs : long.MaxValue;

    public void NoteHook(uint vk, long nowMs)
    {
        if (vk >= KeyCount)
            return;

        _lastHookMs[vk] = nowMs;
        // The hook reports left/right modifiers, raw input the generic one.
        if (Generic(vk) is { } generic)
            _lastHookMs[generic] = nowMs;
    }

    private static uint? Generic(uint vk) => vk switch
    {
        0xA0 or 0xA1 => 0x10,
        0xA2 or 0xA3 => 0x11,
        0xA4 or 0xA5 => 0x12,
        _ => null,
    };

    public void NoteRawKeyDown(ushort vk, long nowMs)
    {
        if (vk >= KeyCount || vk == NoVirtualKey || _pending || HookSaw(vk, nowMs))
            return;

        _pending = true;
        _pendingVk = vk;
        _pendingSinceMs = nowMs;
    }

    public bool ShouldReinstall(long nowMs)
    {
        if (!_pending || nowMs < NextCheckMs)
            return false;

        _pending = false;
        if (HookSaw(_pendingVk, _pendingSinceMs) || nowMs - _lastReinstallMs < MinReinstallIntervalMs)
            return false;

        _lastReinstallMs = nowMs;
        LastTriggerVk = _pendingVk;
        ReinstallCount++;
        return true;
    }

    public void Reset() => _pending = false;

    private bool HookSaw(ushort vk, long rawMs) => _lastHookMs[vk] >= rawMs - ResponseWindowMs;
}
