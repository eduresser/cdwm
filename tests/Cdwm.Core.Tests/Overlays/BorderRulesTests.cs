using Cdwm.Core.Geometry;
using Cdwm.Core.Overlays;

namespace Cdwm.Core.Tests.Overlays;

public class BorderRulesTests
{
    private const uint Accent = 0xFF0078D4;
    private static readonly WindowId Notepad = new(0x100);
    private static readonly WindowId Terminal = new(0x200);
    private static readonly WindowId Browser = new(0x300);

    private static OutlineTarget Tiled(WindowId window) => OutlineTarget.Window(window);

    private static OutlineInput Input(OutlineTarget? selection, OutlineTarget? origin = null, OutlineSettings? settings = null) =>
        new(settings ?? OutlineSettings.Default, Accent, selection, origin);

    [Fact]
    public void Focused_window_gets_the_accent_and_the_user_colour_wins()
    {
        var plan = BorderRules.Plan(Input(Tiled(Notepad)));
        Assert.Equal([Notepad], plan.Windows.Items);
        Assert.Equal(Accent, plan.Argb);

        var custom = BorderRules.Plan(Input(Tiled(Notepad), settings: OutlineSettings.Default with { Color = 0xFFFF0000 }));
        Assert.Equal(0xFFFF0000, custom.Argb);
    }

    [Fact]
    public void Selected_group_colours_every_window_in_it()
    {
        var group = OutlineTarget.Group(Notepad, [Notepad, Terminal, Browser]);

        var plan = BorderRules.Plan(Input(group));

        Assert.Equal([Notepad, Terminal, Browser], plan.Windows.Items);
    }

    [Fact]
    public void Swap_mode_colours_both_nodes_once_each()
    {
        var group = OutlineTarget.Group(Notepad, [Notepad, Terminal]);

        var plan = BorderRules.Plan(Input(Tiled(Terminal), origin: group));

        Assert.Equal([Terminal, Notepad], plan.Windows.Items);
    }

    [Fact]
    public void Nothing_is_coloured_with_the_hint_off_or_no_selection()
    {
        var off = OutlineSettings.Default with { ActiveHint = false };

        Assert.Equal(BorderPlan.Hidden, BorderRules.Plan(Input(Tiled(Notepad), settings: off)));
        Assert.Equal(BorderPlan.Hidden, BorderRules.Plan(Input(null)));
    }

    // The presenter skips equal plans; plans rebuilt from a new scene must compare equal.
    [Fact]
    public void Plans_built_twice_from_the_same_scene_are_equal()
    {
        var group = OutlineTarget.Group(Notepad, [Notepad, Terminal]);
        var again = OutlineTarget.Group(Notepad, [Notepad, Terminal]);

        Assert.Equal(group, again);
        Assert.Equal(BorderRules.Plan(Input(group)), BorderRules.Plan(Input(again)));
        Assert.NotEqual(BorderRules.Plan(Input(group)), BorderRules.Plan(Input(Tiled(Notepad))));
    }
}
