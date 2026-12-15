using Cdwm.Core.Geometry;

namespace Cdwm.Core.Input;

public sealed class Keymap
{
    private const int ModifierCombinations = 16;
    private const int KeyCount = 256;

    private static readonly Direction[] Directions = [Direction.Left, Direction.Right, Direction.Up, Direction.Down];

    private readonly KeyAction[] _actions = new KeyAction[ModifierCombinations * KeyCount];
    private readonly bool[] _bound = new bool[ModifierCombinations * KeyCount];

    public static Keymap Default { get; } = CreateDefault();

    private Keymap()
    {
    }

    public bool TryResolve(Modifiers mods, ushort vk, out KeyAction action)
    {
        if (vk >= KeyCount || (int)mods >= ModifierCombinations)
        {
            action = default;
            return false;
        }

        var index = IndexOf(mods, vk);
        action = _actions[index];
        return _bound[index];
    }

    private static int IndexOf(Modifiers mods, ushort vk) => ((int)mods * KeyCount) + vk;

    private void Bind(Modifiers mods, ushort vk, KeyAction action)
    {
        var index = IndexOf(mods, vk);
        if (_bound[index])
        {
            throw new InvalidOperationException($"Chord {mods}+0x{vk:X2} is bound twice.");
        }

        _actions[index] = action;
        _bound[index] = true;
    }

    private void BindArrows(Modifiers mods, ActionKind kind)
    {
        foreach (var direction in Directions)
        {
            Bind(mods, ArrowOf(direction), new KeyAction(kind, direction));
        }
    }

    private void BindDigits(Modifiers mods, ActionKind numbered, ActionKind last)
    {
        for (var n = 1; n <= 9; n++)
        {
            Bind(mods, (ushort)(VirtualKeys.D0 + n), new KeyAction(numbered, Number: n));
            Bind(mods, (ushort)(VirtualKeys.NumPad0 + n), new KeyAction(numbered, Number: n));
        }

        Bind(mods, VirtualKeys.D0, new KeyAction(last));
        Bind(mods, VirtualKeys.NumPad0, new KeyAction(last));
    }

    private void BindWorkspaceArrows(Modifiers mods, ActionKind previous, ActionKind next)
    {
        Bind(mods, VirtualKeys.Left, new KeyAction(previous));
        Bind(mods, VirtualKeys.Up, new KeyAction(previous));
        Bind(mods, VirtualKeys.Right, new KeyAction(next));
        Bind(mods, VirtualKeys.Down, new KeyAction(next));
    }

    private static ushort ArrowOf(Direction direction) => direction switch
    {
        Direction.Left => VirtualKeys.Left,
        Direction.Right => VirtualKeys.Right,
        Direction.Up => VirtualKeys.Up,
        Direction.Down => VirtualKeys.Down,
        _ => throw new ArgumentOutOfRangeException(nameof(direction), direction, null),
    };

    private static Keymap CreateDefault()
    {
        const Modifiers super = Modifiers.Super;
        const Modifiers superShift = Modifiers.Super | Modifiers.Shift;
        const Modifiers superCtrl = Modifiers.Super | Modifiers.Ctrl;
        const Modifiers superCtrlShift = Modifiers.Super | Modifiers.Ctrl | Modifiers.Shift;
        const Modifiers superAlt = Modifiers.Super | Modifiers.Alt;
        const Modifiers superShiftAlt = Modifiers.Super | Modifiers.Shift | Modifiers.Alt;

        var map = new Keymap();

        map.BindArrows(super, ActionKind.Focus);
        map.Bind(super, VirtualKeys.Letter('U'), new KeyAction(ActionKind.FocusOut));
        map.Bind(super, VirtualKeys.Letter('I'), new KeyAction(ActionKind.FocusIn));
        map.BindArrows(superShift, ActionKind.Move);
        map.Bind(super, VirtualKeys.Letter('X'), new KeyAction(ActionKind.SwapBegin));
        map.Bind(super, VirtualKeys.Letter('R'), new KeyAction(ActionKind.ResizeBegin));
        map.Bind(super, VirtualKeys.Letter('O'), new KeyAction(ActionKind.ToggleOrientation));
        map.Bind(super, VirtualKeys.Letter('S'), new KeyAction(ActionKind.ToggleStacking));
        map.Bind(superShift, VirtualKeys.Letter('S'), new KeyAction(ActionKind.DissolveStack));
        map.Bind(super, VirtualKeys.OemPeriod, new KeyAction(ActionKind.NextTab));
        map.Bind(super, VirtualKeys.OemComma, new KeyAction(ActionKind.PrevTab));
        map.Bind(super, VirtualKeys.Letter('Y'), new KeyAction(ActionKind.ToggleTiling));
        map.Bind(superShift, VirtualKeys.Letter('G'), new KeyAction(ActionKind.ToggleFloating));
        map.Bind(super, VirtualKeys.Letter('M'), new KeyAction(ActionKind.ToggleMaximize));
        map.Bind(super, VirtualKeys.Letter('Q'), new KeyAction(ActionKind.Close));
        map.BindWorkspaceArrows(superCtrl, ActionKind.PreviousWorkspace, ActionKind.NextWorkspace);
        map.BindWorkspaceArrows(superCtrlShift, ActionKind.MoveToPreviousWorkspace, ActionKind.MoveToNextWorkspace);
        map.BindDigits(super, ActionKind.GoToWorkspace, ActionKind.GoToLastWorkspace);
        map.BindDigits(superShift, ActionKind.MoveToWorkspace, ActionKind.MoveToLastWorkspace);
        map.BindArrows(superAlt, ActionKind.FocusMonitor);
        map.BindArrows(superShiftAlt, ActionKind.MoveToMonitor);
        map.Bind(super, VirtualKeys.Letter('T'), new KeyAction(ActionKind.LaunchTerminal));
        map.Bind(super, VirtualKeys.Letter('B'), new KeyAction(ActionKind.LaunchBrowser));
        map.Bind(super, VirtualKeys.Letter('F'), new KeyAction(ActionKind.LaunchFiles));
        map.Bind(super, VirtualKeys.Tab, new KeyAction(ActionKind.OpenTaskView));
        map.Bind(super, VirtualKeys.Letter('W'), new KeyAction(ActionKind.OpenTaskView));

        return map;
    }
}
