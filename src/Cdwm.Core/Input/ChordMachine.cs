using Cdwm.Core.Geometry;

namespace Cdwm.Core.Input;

public sealed class ChordMachine
{
    public const int FirstResizeStepPx = 12;
    public const int ResizeStepIncrementPx = 2;
    public const int MaxResizeStepPx = 20;
    public const long ResizeRepeatDelayMs = 200;
    public const long ResizeRepeatIntervalMs = 25;
    public const int MaxStepsPerTick = 4;

    private const int KeyCount = 256;

    private enum Mode
    {
        Idle,
        Swap,
        Resize,
    }

    private readonly Keymap _keymap;
    private readonly IKeyActionSink _sink;
    private readonly bool[] _modifierDown = new bool[KeyCount];
    private readonly bool[] _swallowedDown = new bool[KeyCount];

    private bool _maskOnSuperUp;
    private bool _maskOnAltUp;
    private Mode _mode;
    private ushort _modeKey;
    private ushort _resizeArrow;
    private Direction _resizeDirection;
    private int _resizeAmount;

    public ChordMachine(Keymap keymap, IKeyActionSink sink)
    {
        ArgumentNullException.ThrowIfNull(keymap);
        ArgumentNullException.ThrowIfNull(sink);
        _keymap = keymap;
        _sink = sink;
        NextDueMs = long.MaxValue;
    }

    public long NextDueMs { get; private set; }

    public Modifiers CurrentModifiers
    {
        get
        {
            var mods = Modifiers.None;
            if (_modifierDown[VirtualKeys.LWin] || _modifierDown[VirtualKeys.RWin])
                mods |= Modifiers.Super;
            if (_modifierDown[VirtualKeys.Shift] || _modifierDown[VirtualKeys.LShift] || _modifierDown[VirtualKeys.RShift])
                mods |= Modifiers.Shift;
            if (_modifierDown[VirtualKeys.Control] || _modifierDown[VirtualKeys.LControl] || _modifierDown[VirtualKeys.RControl])
                mods |= Modifiers.Ctrl;
            if (_modifierDown[VirtualKeys.Menu] || _modifierDown[VirtualKeys.LMenu] || _modifierDown[VirtualKeys.RMenu])
                mods |= Modifiers.Alt;
            return mods;
        }
    }

    public KeyDecision Handle(in KeyEvent e)
    {
        if (e.IsInjectedByCdwm || e.Vk >= KeyCount)
            return KeyDecision.Pass;

        var modifier = VirtualKeys.ModifierOf(e.Vk);
        if (modifier != Modifiers.None)
            return e.IsUp ? ModifierUp(e.Vk, modifier) : ModifierDown(e.Vk, modifier);

        return e.IsUp ? KeyUp(e.Vk) : KeyDown(e.Vk, e.TimestampMs);
    }

    public void Tick(long nowMs)
    {
        var emitted = 0;
        while (_resizeArrow != 0 && NextDueMs <= nowMs && emitted < MaxStepsPerTick)
        {
            _resizeAmount = Math.Min(_resizeAmount + ResizeStepIncrementPx, MaxResizeStepPx);
            Post(new KeyAction(ActionKind.ResizeStep, _resizeDirection, AmountPx: _resizeAmount));
            NextDueMs += ResizeRepeatIntervalMs;
            emitted++;
        }

        if (_resizeArrow != 0 && NextDueMs <= nowMs)
            NextDueMs = nowMs + ResizeRepeatIntervalMs;
    }

    public void Reset()
    {
        Array.Clear(_modifierDown);
        Array.Clear(_swallowedDown);
        _maskOnSuperUp = false;
        _maskOnAltUp = false;
        _mode = Mode.Idle;
        _modeKey = 0;
        StopResizeRepeat();
    }

    // After the hook was reinstalled it may have missed key events: keep what is still physically held, so a
    // reinstall in the middle of a Super+X/R mode neither drops the mode nor lets the next arrow reach Windows.
    public void Resync(Func<ushort, bool> isDown)
    {
        ArgumentNullException.ThrowIfNull(isDown);
        for (ushort vk = 0; vk < KeyCount; vk++)
        {
            if (VirtualKeys.IsModifier(vk))
                _modifierDown[vk] = isDown(vk);
            if (_swallowedDown[vk] && !isDown(vk))
                _swallowedDown[vk] = false;
        }

        var mods = CurrentModifiers;
        if ((mods & Modifiers.Super) == 0)
        {
            _maskOnSuperUp = false;
            if (_mode != Mode.Idle)
                EndMode();
        }

        if ((mods & Modifiers.Alt) == 0)
            _maskOnAltUp = false;
        if (_resizeArrow != 0 && !isDown(_resizeArrow))
            StopResizeRepeat();
    }

    private KeyDecision ModifierDown(ushort vk, Modifiers modifier)
    {
        _modifierDown[vk] = true;
        if (_mode == Mode.Resize && modifier != Modifiers.Super)
            EndMode();

        return KeyDecision.Pass;
    }

    private KeyDecision ModifierUp(ushort vk, Modifiers modifier)
    {
        _modifierDown[vk] = false;
        var stillHeld = (CurrentModifiers & modifier) != 0;
        if (stillHeld)
            return KeyDecision.Pass;

        var mask = false;
        if (modifier == Modifiers.Super)
        {
            if (_mode != Mode.Idle)
                EndMode();
            mask = _maskOnSuperUp;
            _maskOnSuperUp = false;
        }
        else if (modifier == Modifiers.Alt)
        {
            mask = _maskOnAltUp;
            _maskOnAltUp = false;
        }

        return mask ? KeyDecision.MaskThenPass : KeyDecision.Pass;
    }

    private KeyDecision KeyUp(ushort vk)
    {
        if (vk == _resizeArrow)
            StopResizeRepeat();

        if (!_swallowedDown[vk])
            return KeyDecision.Pass;

        _swallowedDown[vk] = false;
        return KeyDecision.Swallowed;
    }

    private KeyDecision KeyDown(ushort vk, long nowMs)
    {
        if (_swallowedDown[vk])
            return Swallow(vk);

        // The mode key may come up while Super stays held: many keyboard matrices drop the
        // arrow of a Super+letter+arrow triple, so a fresh press of it leaves the mode instead.
        if (_mode != Mode.Idle && vk == _modeKey)
        {
            EndMode();
            return Swallow(vk);
        }

        switch (_mode)
        {
            case Mode.Swap:
                SwapKey(vk);
                return Swallow(vk);
            case Mode.Resize:
                ResizeKey(vk, nowMs);
                return Swallow(vk);
        }

        if (!_keymap.TryResolve(CurrentModifiers, vk, out var action))
            return KeyDecision.Pass;

        if (action.Kind == ActionKind.SwapBegin)
            BeginMode(Mode.Swap, vk);
        else if (action.Kind == ActionKind.ResizeBegin)
            BeginMode(Mode.Resize, vk);

        Post(action);
        return Swallow(vk);
    }

    private void SwapKey(ushort vk)
    {
        if (vk == VirtualKeys.Escape)
        {
            Post(new KeyAction(ActionKind.SwapCancel));
            _mode = Mode.Idle;
            _modeKey = 0;
        }
        else if (VirtualKeys.TryGetArrow(vk, out var direction))
        {
            Post(new KeyAction(ActionKind.SwapPick, direction));
        }
        else if (vk == VirtualKeys.Letter('U'))
        {
            Post(new KeyAction(ActionKind.SwapPickOut));
        }
        else if (vk == VirtualKeys.Letter('I'))
        {
            Post(new KeyAction(ActionKind.SwapPickIn));
        }
    }

    private void ResizeKey(ushort vk, long nowMs)
    {
        if (vk == VirtualKeys.Escape)
        {
            EndMode();
            return;
        }

        if (!VirtualKeys.TryGetArrow(vk, out var direction))
            return;

        _resizeArrow = vk;
        _resizeDirection = direction;
        _resizeAmount = FirstResizeStepPx;
        NextDueMs = nowMs + ResizeRepeatDelayMs;
        Post(new KeyAction(ActionKind.ResizeStep, direction, AmountPx: _resizeAmount));
    }

    private void BeginMode(Mode mode, ushort vk)
    {
        _mode = mode;
        _modeKey = vk;
    }

    private void EndMode()
    {
        var ended = _mode;
        _mode = Mode.Idle;
        _modeKey = 0;
        StopResizeRepeat();

        if (ended == Mode.Swap)
            Post(new KeyAction(ActionKind.SwapCommit));
        else if (ended == Mode.Resize)
            Post(new KeyAction(ActionKind.ResizeEnd));
    }

    private void StopResizeRepeat()
    {
        _resizeArrow = 0;
        _resizeAmount = 0;
        NextDueMs = long.MaxValue;
    }

    private KeyDecision Swallow(ushort vk)
    {
        _swallowedDown[vk] = true;
        var mods = CurrentModifiers;
        if ((mods & Modifiers.Super) != 0)
            _maskOnSuperUp = true;
        if ((mods & Modifiers.Alt) != 0)
            _maskOnAltUp = true;
        return KeyDecision.Swallowed;
    }

    private void Post(KeyAction action) => _sink.Post(in action);
}
