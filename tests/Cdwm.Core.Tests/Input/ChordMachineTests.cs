using Cdwm.Core.Geometry;
using Cdwm.Core.Input;

namespace Cdwm.Core.Tests.Input;

public class ChordMachineTests
{
    private sealed class RecordingSink : IKeyActionSink
    {
        public List<KeyAction> Actions { get; } = [];

        public void Post(in KeyAction action) => Actions.Add(action);
    }

    private readonly RecordingSink _sink = new();
    private readonly ChordMachine _machine;

    public ChordMachineTests()
    {
        _machine = new ChordMachine(Keymap.Default, _sink);
    }

    private KeyDecision Down(ushort vk, long t = 0) => _machine.Handle(new KeyEvent(vk, false, false, t));

    private KeyDecision Up(ushort vk, long t = 0) => _machine.Handle(new KeyEvent(vk, true, false, t));

    private static ushort Key(char c) => VirtualKeys.Letter(c);

    private static KeyAction Step(Direction direction, int px) => new(ActionKind.ResizeStep, direction, AmountPx: px);

    [Fact]
    public void Super_tab_opens_task_view_once_swallows_tab_and_masks_the_super_release()
    {
        Assert.Equal(KeyDecision.Pass, Down(VirtualKeys.LWin));

        Assert.Equal(KeyDecision.Swallowed, Down(VirtualKeys.Tab, 0));
        Assert.Equal(KeyDecision.Swallowed, Down(VirtualKeys.Tab, 500));
        Assert.Equal(KeyDecision.Swallowed, Down(VirtualKeys.Tab, 533));
        Assert.Equal(KeyDecision.Swallowed, Up(VirtualKeys.Tab, 600));

        Assert.Equal(KeyDecision.MaskThenPass, Up(VirtualKeys.LWin));
        Assert.Equal([new KeyAction(ActionKind.OpenTaskView)], _sink.Actions);
    }

    [Fact]
    public void Held_chord_fires_once_and_every_key_event_of_it_is_swallowed()
    {
        Assert.Equal(KeyDecision.Pass, Down(VirtualKeys.LWin));
        Assert.Equal(KeyDecision.Pass, Down(VirtualKeys.LShift));

        Assert.Equal(KeyDecision.Swallowed, Down(VirtualKeys.Right, 0));
        Assert.Equal(KeyDecision.Swallowed, Down(VirtualKeys.Right, 500));
        Assert.Equal(KeyDecision.Swallowed, Down(VirtualKeys.Right, 533));
        Assert.Equal(KeyDecision.Swallowed, Down(VirtualKeys.Right, 566));
        Assert.Equal(KeyDecision.Swallowed, Up(VirtualKeys.Right, 600));

        Assert.Equal(KeyDecision.Pass, Up(VirtualKeys.LShift));
        Assert.Equal([new KeyAction(ActionKind.Move, Direction.Right)], _sink.Actions);
    }

    [Fact]
    public void Releasing_super_after_a_chord_requests_the_mask_key_but_a_lone_tap_does_not()
    {
        Down(VirtualKeys.LWin);
        Down(Key('Q'));
        Up(Key('Q'));
        Assert.Equal(new KeyDecision(Swallow: false, InjectMaskFirst: true), Up(VirtualKeys.LWin));

        Assert.Equal(KeyDecision.Pass, Down(VirtualKeys.LWin));
        Assert.Equal(KeyDecision.Pass, Up(VirtualKeys.LWin));

        Down(VirtualKeys.RWin);
        Assert.Equal(KeyDecision.Pass, Down(Key('E')));
        Assert.Equal(KeyDecision.Pass, Up(Key('E')));
        Assert.Equal(KeyDecision.Pass, Up(VirtualKeys.RWin));
    }

    [Fact]
    public void Releasing_alt_after_a_monitor_chord_requests_its_own_mask()
    {
        Down(VirtualKeys.LWin);
        Down(VirtualKeys.LMenu);
        Down(VirtualKeys.Right);
        Up(VirtualKeys.Right);

        Assert.Equal(KeyDecision.MaskThenPass, Up(VirtualKeys.LMenu));
        Assert.Equal(KeyDecision.MaskThenPass, Up(VirtualKeys.LWin));
        Assert.Equal([new KeyAction(ActionKind.FocusMonitor, Direction.Right)], _sink.Actions);
    }

    [Fact]
    public void Chord_key_released_after_super_is_still_swallowed()
    {
        Down(VirtualKeys.LWin);
        Assert.Equal(KeyDecision.Swallowed, Down(Key('Q')));
        Assert.Equal(KeyDecision.MaskThenPass, Up(VirtualKeys.LWin));
        Assert.Equal(KeyDecision.Swallowed, Up(Key('Q')));

        Assert.Equal(KeyDecision.Pass, Down(Key('Q')));
        Assert.Equal(KeyDecision.Pass, Up(Key('Q')));
        Assert.Equal([new KeyAction(ActionKind.Close)], _sink.Actions);
    }

    [Fact]
    public void Events_injected_by_cdwm_pass_through_without_touching_state()
    {
        Down(VirtualKeys.LWin);
        Down(Key('X'));

        KeyEvent[] injected =
        [
            new(VirtualKeys.MaskKey, false, true, 0),
            new(VirtualKeys.MaskKey, true, true, 0),
            new(VirtualKeys.Right, false, true, 0),
            new(VirtualKeys.Escape, false, true, 0),
            new(Key('X'), true, true, 0),
            new(VirtualKeys.LWin, true, true, 0),
        ];
        foreach (var e in injected)
            Assert.Equal(KeyDecision.Pass, _machine.Handle(e));

        Assert.Equal([new KeyAction(ActionKind.SwapBegin)], _sink.Actions);

        Assert.Equal(KeyDecision.Swallowed, Down(VirtualKeys.Left));
        Assert.Equal(KeyDecision.Swallowed, Up(Key('X')));
        Assert.Equal(KeyDecision.MaskThenPass, Up(VirtualKeys.LWin));
        Assert.Equal(
            [new KeyAction(ActionKind.SwapBegin), new KeyAction(ActionKind.SwapPick, Direction.Left), new KeyAction(ActionKind.SwapCommit)],
            _sink.Actions);
    }

    [Fact]
    public void Injected_native_workspace_shortcut_fires_nothing_and_passes_through()
    {
        KeyEvent[] injected =
        [
            new(VirtualKeys.LWin, false, true, 0),
            new(VirtualKeys.LControl, false, true, 0),
            new(VirtualKeys.Right, false, true, 0),
            new(VirtualKeys.Right, true, true, 0),
            new(VirtualKeys.LControl, true, true, 0),
            new(VirtualKeys.LWin, true, true, 0),
        ];
        foreach (var e in injected)
            Assert.Equal(KeyDecision.Pass, _machine.Handle(e));

        Assert.Empty(_sink.Actions);
        Assert.Equal(Modifiers.None, _machine.CurrentModifiers);
        Assert.Equal(KeyDecision.Pass, Down(VirtualKeys.Right));
    }

    [Fact]
    public void Injected_arrow_while_super_and_ctrl_are_physically_held_fires_nothing_and_passes_through()
    {
        Down(VirtualKeys.LWin);
        Down(VirtualKeys.LControl);
        Assert.Equal(KeyDecision.Swallowed, Down(VirtualKeys.Right));
        Assert.Equal(KeyDecision.Swallowed, Up(VirtualKeys.Right));
        Assert.Equal([new KeyAction(ActionKind.NextWorkspace)], _sink.Actions);

        Assert.Equal(KeyDecision.Pass, _machine.Handle(new KeyEvent(VirtualKeys.Left, false, true, 0)));
        Assert.Equal(KeyDecision.Pass, _machine.Handle(new KeyEvent(VirtualKeys.Left, true, true, 0)));

        Assert.Equal([new KeyAction(ActionKind.NextWorkspace)], _sink.Actions);
        Assert.Equal(Modifiers.Super | Modifiers.Ctrl, _machine.CurrentModifiers);
    }

    [Fact]
    public void Swap_mode_picks_while_held_and_commits_on_release()
    {
        Down(VirtualKeys.LWin);
        Assert.Equal(KeyDecision.Swallowed, Down(Key('X')));
        Assert.Equal(KeyDecision.Swallowed, Down(VirtualKeys.Right));
        Up(VirtualKeys.Right);
        Assert.Equal(KeyDecision.Swallowed, Down(Key('Q')));
        Up(Key('Q'));
        Assert.Equal(KeyDecision.Swallowed, Down(Key('U')));
        Up(Key('U'));
        Assert.Equal(KeyDecision.Swallowed, Up(Key('X')));
        Up(VirtualKeys.LWin);

        Assert.Equal(
            [
                new KeyAction(ActionKind.SwapBegin),
                new KeyAction(ActionKind.SwapPick, Direction.Right),
                new KeyAction(ActionKind.SwapPickOut),
                new KeyAction(ActionKind.SwapCommit),
            ],
            _sink.Actions);
    }

    [Fact]
    public void Escape_cancels_swap_mode_and_the_release_commits_nothing()
    {
        Down(VirtualKeys.LWin);
        Down(Key('X'));
        Down(VirtualKeys.Right);
        Up(VirtualKeys.Right);
        Assert.Equal(KeyDecision.Swallowed, Down(VirtualKeys.Escape));
        Assert.Equal(KeyDecision.Swallowed, Up(VirtualKeys.Escape));
        Assert.Equal(KeyDecision.Swallowed, Up(Key('X')));
        Up(VirtualKeys.LWin);

        Assert.Equal(
            [new KeyAction(ActionKind.SwapBegin), new KeyAction(ActionKind.SwapPick, Direction.Right), new KeyAction(ActionKind.SwapCancel)],
            _sink.Actions);
    }

    [Fact]
    public void Releasing_super_first_also_commits_the_swap()
    {
        Down(VirtualKeys.LWin);
        Down(Key('X'));
        Down(Key('I'));
        Assert.Equal(KeyDecision.MaskThenPass, Up(VirtualKeys.LWin));
        Assert.Equal(KeyDecision.Swallowed, Up(Key('X')));

        Assert.Equal(
            [new KeyAction(ActionKind.SwapBegin), new KeyAction(ActionKind.SwapPickIn), new KeyAction(ActionKind.SwapCommit)],
            _sink.Actions);
    }

    [Fact]
    public void Held_resize_arrow_repeats_with_cosmic_timing_and_restarts_after_release()
    {
        Down(VirtualKeys.LWin);
        Down(Key('R'), 0);
        Down(VirtualKeys.Right, 0);

        var ticks = new List<long>();
        while (_machine.NextDueMs <= 310)
        {
            ticks.Add(_machine.NextDueMs);
            _machine.Tick(_machine.NextDueMs);
            Down(VirtualKeys.Right, _machine.NextDueMs - 1);
        }

        Up(VirtualKeys.Right, 310);
        Assert.Equal(long.MaxValue, _machine.NextDueMs);
        _machine.Tick(400);
        Assert.Equal([200L, 225, 250, 275, 300], ticks);

        Down(VirtualKeys.Down, 500);

        Assert.Equal(
            [
                new KeyAction(ActionKind.ResizeBegin),
                Step(Direction.Right, 12),
                Step(Direction.Right, 14),
                Step(Direction.Right, 16),
                Step(Direction.Right, 18),
                Step(Direction.Right, 20),
                Step(Direction.Right, 20),
                Step(Direction.Down, 12),
            ],
            _sink.Actions);
    }

    [Fact]
    public void Late_tick_emits_at_most_four_steps_and_does_not_burst_afterwards()
    {
        Down(VirtualKeys.LWin);
        Down(Key('R'), 0);
        Down(VirtualKeys.Left, 0);

        _machine.Tick(1000);
        Assert.Equal(1025, _machine.NextDueMs);
        _machine.Tick(1025);

        Assert.Equal(
            [
                new KeyAction(ActionKind.ResizeBegin),
                Step(Direction.Left, 12),
                Step(Direction.Left, 14),
                Step(Direction.Left, 16),
                Step(Direction.Left, 18),
                Step(Direction.Left, 20),
                Step(Direction.Left, 20),
            ],
            _sink.Actions);
    }

    [Fact]
    public void Switching_arrow_resets_the_amount_and_releasing_the_old_arrow_keeps_repeating()
    {
        Down(VirtualKeys.LWin);
        Down(Key('R'), 0);
        Down(VirtualKeys.Right, 0);
        _machine.Tick(200);
        Down(VirtualKeys.Down, 210);
        Up(VirtualKeys.Right, 220);
        Assert.Equal(410, _machine.NextDueMs);
        _machine.Tick(410);

        Assert.Equal(
            [
                new KeyAction(ActionKind.ResizeBegin),
                Step(Direction.Right, 12),
                Step(Direction.Right, 14),
                Step(Direction.Down, 12),
                Step(Direction.Down, 14),
            ],
            _sink.Actions);
    }

    [Theory]
    [InlineData(VirtualKeys.LShift)]
    [InlineData(VirtualKeys.RControl)]
    [InlineData(VirtualKeys.LMenu)]
    [InlineData(VirtualKeys.Escape)]
    public void Resize_mode_ends_on_extra_modifier_or_escape(ushort vk)
    {
        Down(VirtualKeys.LWin);
        Down(Key('R'), 0);
        Down(VirtualKeys.Up, 0);
        Down(vk, 50);
        _machine.Tick(1000);
        Up(VirtualKeys.Up, 1000);
        Up(Key('R'), 1000);

        Assert.Equal(long.MaxValue, _machine.NextDueMs);
        Assert.Equal(
            [new KeyAction(ActionKind.ResizeBegin), Step(Direction.Up, 12), new KeyAction(ActionKind.ResizeEnd)],
            _sink.Actions);
    }

    [Fact]
    public void Releasing_r_keeps_resize_mode_while_super_is_held()
    {
        Down(VirtualKeys.LWin);
        Down(Key('R'), 0);
        Up(Key('R'), 10);
        Assert.Equal(KeyDecision.Swallowed, Down(VirtualKeys.Left, 20));
        Up(VirtualKeys.Left, 30);
        Assert.Equal(KeyDecision.MaskThenPass, Up(VirtualKeys.LWin, 40));

        Assert.Equal(
            [new KeyAction(ActionKind.ResizeBegin), Step(Direction.Left, 12), new KeyAction(ActionKind.ResizeEnd)],
            _sink.Actions);
    }

    [Fact]
    public void Releasing_x_keeps_swap_mode_and_pressing_x_again_commits()
    {
        Down(VirtualKeys.LWin);
        Down(Key('X'));
        Down(Key('X'));
        Up(Key('X'));
        Assert.Equal(KeyDecision.Swallowed, Down(VirtualKeys.Left));
        Up(VirtualKeys.Left);
        Assert.Equal(KeyDecision.Swallowed, Down(Key('X')));
        Assert.Equal(KeyDecision.Swallowed, Up(Key('X')));
        Down(VirtualKeys.Right);

        Assert.Equal(
            [
                new KeyAction(ActionKind.SwapBegin),
                new KeyAction(ActionKind.SwapPick, Direction.Left),
                new KeyAction(ActionKind.SwapCommit),
                new KeyAction(ActionKind.Focus, Direction.Right),
            ],
            _sink.Actions);
    }

    [Fact]
    public void Resync_while_super_is_held_keeps_swap_mode_and_the_mask()
    {
        Down(VirtualKeys.LWin);
        Down(Key('X'));
        Up(Key('X'));
        Down(VirtualKeys.Left);
        Up(VirtualKeys.Left);

        _machine.Resync(vk => vk == VirtualKeys.LWin);

        Assert.Equal(KeyDecision.Swallowed, Down(VirtualKeys.Up));
        Up(VirtualKeys.Up);
        Assert.Equal(KeyDecision.MaskThenPass, Up(VirtualKeys.LWin));
        Assert.Equal(
            [
                new KeyAction(ActionKind.SwapBegin),
                new KeyAction(ActionKind.SwapPick, Direction.Left),
                new KeyAction(ActionKind.SwapPick, Direction.Up),
                new KeyAction(ActionKind.SwapCommit),
            ],
            _sink.Actions);
    }

    [Fact]
    public void Resync_after_super_was_released_unseen_ends_the_mode_and_stops_the_repeat()
    {
        Down(VirtualKeys.LWin);
        Down(Key('R'));
        Up(Key('R'));
        Down(VirtualKeys.Right, 1000);

        _machine.Resync(_ => false);

        Assert.Equal(long.MaxValue, _machine.NextDueMs);
        Assert.Equal(KeyDecision.Pass, Down(VirtualKeys.Left));
        Assert.Equal(
            [new KeyAction(ActionKind.ResizeBegin), Step(Direction.Right, ChordMachine.FirstResizeStepPx), new KeyAction(ActionKind.ResizeEnd)],
            _sink.Actions);
    }
}
