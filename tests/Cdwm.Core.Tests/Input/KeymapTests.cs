using Cdwm.Core.Geometry;
using Cdwm.Core.Input;

namespace Cdwm.Core.Tests.Input;

public class KeymapTests
{
    private const Modifiers Super = Modifiers.Super;
    private const Modifiers Shift = Modifiers.Shift;
    private const Modifiers Ctrl = Modifiers.Ctrl;
    private const Modifiers Alt = Modifiers.Alt;

    private static KeyAction? Resolve(Modifiers mods, ushort vk) =>
        Keymap.Default.TryResolve(mods, vk, out var action) ? action : null;

    [Fact]
    public void Default_chords_resolve_to_their_actions()
    {
        Assert.Equal(new KeyAction(ActionKind.MoveToWorkspace, Number: 3), Resolve(Super | Shift, (ushort)'3'));
        Assert.Equal(new KeyAction(ActionKind.GoToLastWorkspace), Resolve(Super, (ushort)'0'));
        Assert.Equal(new KeyAction(ActionKind.PreviousWorkspace), Resolve(Super | Ctrl, VirtualKeys.Up));
        Assert.Equal(new KeyAction(ActionKind.MoveToNextWorkspace), Resolve(Super | Ctrl | Shift, VirtualKeys.Down));
        Assert.Equal(new KeyAction(ActionKind.MoveToMonitor, Direction.Left), Resolve(Super | Shift | Alt, VirtualKeys.Left));
        Assert.Equal(new KeyAction(ActionKind.NextTab), Resolve(Super, VirtualKeys.OemPeriod));
        Assert.Equal(new KeyAction(ActionKind.PrevTab), Resolve(Super, VirtualKeys.OemComma));
        Assert.Equal(new KeyAction(ActionKind.DissolveStack), Resolve(Super | Shift, (ushort)'S'));
    }

    [Fact]
    public void Directional_and_mode_chords_carry_their_direction()
    {
        Assert.Equal(new KeyAction(ActionKind.Focus, Direction.Down), Resolve(Super, VirtualKeys.Down));
        Assert.Equal(new KeyAction(ActionKind.Move, Direction.Right), Resolve(Super | Shift, VirtualKeys.Right));
        Assert.Equal(new KeyAction(ActionKind.FocusMonitor, Direction.Up), Resolve(Super | Alt, VirtualKeys.Up));
        Assert.Equal(new KeyAction(ActionKind.SwapBegin), Resolve(Super, (ushort)'X'));
        Assert.Equal(new KeyAction(ActionKind.ResizeBegin), Resolve(Super, (ushort)'R'));
        Assert.Equal(new KeyAction(ActionKind.ToggleFloating), Resolve(Super | Shift, (ushort)'G'));
        Assert.Equal(new KeyAction(ActionKind.LaunchFiles), Resolve(Super, (ushort)'F'));
    }

    [Fact]
    public void Numpad_digits_match_like_top_row_digits()
    {
        Assert.Equal(new KeyAction(ActionKind.GoToWorkspace, Number: 7), Resolve(Super, (ushort)(VirtualKeys.NumPad0 + 7)));
        Assert.Equal(new KeyAction(ActionKind.MoveToLastWorkspace), Resolve(Super | Shift, VirtualKeys.NumPad0));
    }

    [Theory]
    [InlineData((ushort)'H')]
    [InlineData((ushort)'J')]
    [InlineData((ushort)'K')]
    [InlineData((ushort)0x7A)]
    public void Keys_dropped_on_windows_resolve_to_nothing(ushort vk)
    {
        Assert.Null(Resolve(Super, vk));
    }

    [Fact]
    public void Super_shift_r_resolves_to_nothing()
    {
        Assert.Null(Resolve(Super | Shift, (ushort)'R'));
    }

    [Theory]
    [InlineData((ushort)'L')]
    [InlineData((ushort)'E')]
    [InlineData((ushort)'A')]
    [InlineData((ushort)0x20)]
    [InlineData((ushort)'V')]
    [InlineData((ushort)'D')]
    [InlineData((ushort)'G')]
    public void Windows_own_super_chords_are_not_bound(ushort vk)
    {
        Assert.Null(Resolve(Super, vk));
    }

    [Fact]
    public void Super_tab_opens_task_view_and_no_other_tab_chord_is_bound()
    {
        Assert.Equal(new KeyAction(ActionKind.OpenTaskView), Resolve(Super, VirtualKeys.Tab));
        Assert.Equal(new KeyAction(ActionKind.OpenTaskView), Resolve(Super, VirtualKeys.Letter('W')));
        Assert.Null(Resolve(Super | Shift, VirtualKeys.Tab));
        Assert.Null(Resolve(Super | Ctrl, VirtualKeys.Tab));
        Assert.Null(Resolve(Super | Alt, VirtualKeys.Tab));
        Assert.Null(Resolve(Alt, VirtualKeys.Tab));
        Assert.Null(Resolve(Ctrl, VirtualKeys.Tab));
    }

    [Fact]
    public void Modifier_set_must_match_exactly()
    {
        Assert.Null(Resolve(Super | Ctrl | Alt, VirtualKeys.Right));
        Assert.Null(Resolve(Super | Shift, (ushort)'O'));
        Assert.Null(Resolve(Modifiers.None, VirtualKeys.Right));
        Assert.Null(Resolve(Ctrl | Alt, (ushort)'T'));
        Assert.Null(Resolve(Super, VirtualKeys.LWin));
    }
}
