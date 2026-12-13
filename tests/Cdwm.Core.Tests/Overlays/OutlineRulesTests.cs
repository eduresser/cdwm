using Cdwm.Core.Geometry;
using Cdwm.Core.Overlays;
using Cdwm.Core.Windows;

namespace Cdwm.Core.Tests.Overlays;

public class OutlineRulesTests
{
    private const uint Accent = 0xFF0078D4;
    private static readonly WindowId Notepad = new(0x100);
    private static readonly Rect Frame = new(100, 100, 800, 600);

    private static OutlineTarget Tiled(Rect? frame = null) =>
        new(SelectionKind.Window, Frame, frame ?? Frame, Notepad);

    private static OutlineInput Input(
        OutlineTarget? selection, OsFamily os = OsFamily.Windows11, double scale = 1.0, OutlineSettings? settings = null) =>
        new(settings ?? OutlineSettings.Default, Accent, os, scale, selection);

    [Fact]
    public void Ring_covers_the_system_border_line_and_hugs_the_window_with_system_radius_plus_thickness()
    {
        var plan = OutlineRules.Plan(Input(Tiled()));

        Assert.Equal(1, plan.Count);
        Assert.Equal(new Ring(new Rect(99, 99, 802, 602), 2, 9, false, Accent, Notepad), plan.First);
    }

    [Fact]
    public void Ring_scales_with_monitor_dpi_and_is_square_on_windows_10()
    {
        var hiDpi = OutlineRules.Plan(Input(Tiled(), scale: 1.5)).First!.Value;
        Assert.Equal(3, hiDpi.Stroke);
        Assert.Equal(14, hiDpi.OuterRadius);
        Assert.Equal(new Rect(98, 98, 804, 604), hiDpi.Outer);

        var win10 = OutlineRules.Plan(Input(Tiled(), OsFamily.Windows10)).First!.Value;
        Assert.Equal(0, win10.OuterRadius);
        Assert.Equal(new Rect(99, 99, 802, 602), win10.Outer);
    }

    [Fact]
    public void Window_without_standard_caption_gets_the_windows_11_corner_and_user_colour_wins()
    {
        var chrome = Tiled() with { HasStandardCaption = false };
        var settings = OutlineSettings.Default with { Color = 0xFFFF0000 };

        var ring = OutlineRules.Plan(Input(chrome, scale: 1.25, settings: settings)).First!.Value;
        var win10 = OutlineRules.Plan(Input(chrome, OsFamily.Windows10, settings: settings)).First!.Value;

        Assert.Equal(3, ring.Stroke);
        Assert.Equal(10 + 3, ring.OuterRadius);
        Assert.Equal(new Rect(97, 97, 806, 606), ring.Outer);
        Assert.Equal(0xFFFF0000u, ring.Argb);
        Assert.Equal(0, win10.OuterRadius);
    }

    [Fact]
    public void Ring_follows_the_corner_style_each_window_asks_windows_for()
    {
        var small = OutlineRules.Plan(Input(Tiled() with { Corner = CornerStyle.RoundSmall })).First!.Value;
        var square = OutlineRules.Plan(Input(Tiled() with { Corner = CornerStyle.DoNotRound })).First!.Value;
        var round = OutlineRules.Plan(Input(Tiled() with { Corner = CornerStyle.Round })).First!.Value;
        var smallHiDpi = OutlineRules.Plan(Input(Tiled() with { Corner = CornerStyle.RoundSmall }, scale: 1.5)).First!.Value;
        var smallWin10 = OutlineRules.Plan(Input(Tiled() with { Corner = CornerStyle.RoundSmall }, OsFamily.Windows10)).First!.Value;

        Assert.Equal(new Ring(new Rect(99, 99, 802, 602), 2, 4 + 2 - 1, false, Accent, Notepad), small);
        Assert.Equal(0, square.OuterRadius);
        Assert.Equal(9, round.OuterRadius);
        Assert.Equal(6 + 3 - 1, smallHiDpi.OuterRadius);
        Assert.Equal(0, smallWin10.OuterRadius);
    }

    [Fact]
    public void Swap_rings_stacks_and_groups_take_their_own_corner()
    {
        var left = new OutlineTarget(SelectionKind.Window, new Rect(0, 0, 500, 500), new Rect(0, 0, 500, 500), new WindowId(1),
            Corner: CornerStyle.RoundSmall);
        var right = left with { Slot = new Rect(500, 0, 500, 500), VisibleFrame = new Rect(500, 0, 500, 500), Anchor = new WindowId(2), Corner = CornerStyle.DoNotRound };
        var squareStack = new OutlineTarget(
            SelectionKind.Stack, new Rect(0, 0, 600, 400), new Rect(0, 28, 600, 372), new WindowId(3), HasTabBar: true,
            Corner: CornerStyle.DoNotRound);
        var group = OutlineTarget.Group([new Rect(0, 0, 496, 500), new Rect(504, 0, 496, 500)], new WindowId(4)) with
        {
            Corner = CornerStyle.DoNotRound,
        };

        var swap = OutlineRules.Plan(Input(right) with { SwapOrigin = left });
        var stack = OutlineRules.Plan(Input(squareStack)).First!.Value;

        Assert.Equal(5, swap.First!.Value.OuterRadius);
        Assert.Equal(0, swap.Second!.Value.OuterRadius);
        Assert.Equal(0, stack.OuterRadius);
        Assert.True(stack.SquareTop);
        Assert.Equal(10, OutlineRules.Plan(Input(group)).First!.Value.OuterRadius);
    }

    [Fact]
    public void Window_spilling_over_its_slot_is_marked_where_it_is_drawn()
    {
        var spilling = new OutlineTarget(SelectionKind.Window, new Rect(0, 0, 500, 500), new Rect(0, 0, 700, 500), Notepad);
        var elsewhere = spilling with { VisibleFrame = new Rect(2000, 0, 300, 300) };

        Assert.Equal(new Rect(-1, -1, 702, 502), OutlineRules.Plan(Input(spilling)).First!.Value.Outer);
        Assert.Equal(new Rect(-1, -1, 502, 502), OutlineRules.Plan(Input(elsewhere)).First!.Value.Outer);
    }

    public static TheoryData<string> HiddenConditions => new()
    {
        "hint-off", "minimized", "maximized", "fullscreen", "other-desktop", "drag", "desktop-switch", "no-target",
    };

    [Theory]
    [MemberData(nameof(HiddenConditions))]
    public void No_ring_is_planned_while_a_hiding_condition_holds_and_it_returns_after(string condition)
    {
        var shown = Input(Tiled());
        var hidden = condition switch
        {
            "hint-off" => shown with { Settings = shown.Settings with { ActiveHint = false } },
            "minimized" => shown with { Selection = Tiled() with { IsMinimized = true } },
            "maximized" => shown with { Selection = Tiled() with { IsMaximized = true } },
            "fullscreen" => shown with { Selection = Tiled() with { IsFullscreen = true } },
            "other-desktop" => shown with { Selection = Tiled() with { OnCurrentDesktop = false } },
            "drag" => shown with { DragActive = true },
            "desktop-switch" => shown with { DesktopSwitchActive = true },
            _ => shown with { Selection = null },
        };

        Assert.True(OutlineRules.Plan(hidden).IsHidden);
        Assert.Equal(new Rect(99, 99, 802, 602), OutlineRules.Plan(shown).First!.Value.Outer);
    }

    [Fact]
    public void Selected_group_gets_one_ring_around_its_children_with_the_windows_11_corner()
    {
        var top = new WindowId(0x200);
        var group = OutlineTarget.Group([new Rect(0, 0, 496, 500), new Rect(504, 0, 496, 500)], top);

        var plan = OutlineRules.Plan(Input(group));

        Assert.Equal(1, plan.Count);
        Assert.Equal(new Ring(new Rect(-2, -2, 1004, 504), 2, 8 + 2, false, Accent, top), plan.First);
        Assert.Equal(0, OutlineRules.Plan(Input(group, OsFamily.Windows10)).First!.Value.OuterRadius);
    }

    [Fact]
    public void Swap_mode_marks_origin_and_target_with_the_same_style_and_collapses_when_equal()
    {
        var left = new OutlineTarget(SelectionKind.Window, new Rect(0, 0, 500, 500), new Rect(0, 0, 500, 500), new WindowId(1));
        var right = new OutlineTarget(SelectionKind.Window, new Rect(500, 0, 500, 500), new Rect(500, 0, 500, 500), new WindowId(2));

        var swap = OutlineRules.Plan(Input(right) with { SwapOrigin = left });

        Assert.Equal(2, swap.Count);
        Assert.Equal(new Ring(new Rect(-1, -1, 502, 502), 2, 9, false, Accent, new WindowId(1)), swap.First);
        Assert.Equal(new Ring(new Rect(499, -1, 502, 502), 2, 9, false, Accent, new WindowId(2)), swap.Second);

        Assert.Equal(1, OutlineRules.Plan(Input(left) with { SwapOrigin = left }).Count);
    }

    [Fact]
    public void Stack_ring_covers_tab_bar_and_active_member_with_square_top_corners()
    {
        var member = new WindowId(0x300);
        var stack = new OutlineTarget(
            SelectionKind.Stack, new Rect(0, 0, 600, 400), new Rect(0, 28, 600, 372), member, HasTabBar: true);

        var ring = OutlineRules.Plan(Input(stack)).First!.Value;

        Assert.Equal(new Ring(new Rect(-1, -1, 602, 402), 2, 9, true, Accent, member), ring);
        Assert.False(OutlineRules.Plan(Input(stack with { HasTabBar = false })).First!.Value.SquareTop);
    }
}

public class FocusFilterTests
{
    private static WindowSnapshot App() => new(
        Id: new WindowId(0x1234),
        ClassName: "Notepad",
        ProcessName: "notepad.exe",
        HostedProcessName: null,
        Title: "Untitled",
        Style: WindowStyles.Visible | WindowStyles.Caption | WindowStyles.ThickFrame | WindowStyles.SysMenu,
        ExStyle: WindowExStyles.WindowEdge | WindowExStyles.AppWindow,
        Owner: null,
        IsTopLevel: true,
        Cloak: CloakState.None,
        IsMinimized: false,
        IsMaximized: false,
        VisibleFrame: new Rect(100, 100, 800, 600),
        MonitorBounds: new Rect(0, 0, 1920, 1080),
        DeclaredLimits: null,
        IsElevated: false,
        IsOwnProcess: false);

    private static readonly ExceptionRule StartMenu =
        new("shell-experience", WindowDisposition.Ignore, @"StartMenuExperienceHost\.exe", null, null, null);

    private static readonly FocusFilter Filter = new(new WindowClassifier([StartMenu], cdwmElevated: false));

    [Fact]
    public void Menus_tooltips_shell_surfaces_and_cdwm_windows_do_not_take_the_outline()
    {
        var menu = App() with { ClassName = "#32768", Style = WindowStyles.Visible | WindowStyles.Popup, Owner = new WindowId(0x1234) };
        var tooltip = App() with { ClassName = "tooltips_class32", ExStyle = WindowExStyles.ToolWindow };
        var taskbar = App() with { ClassName = "Shell_TrayWnd", ProcessName = "explorer.exe", Style = WindowStyles.Visible | WindowStyles.Popup };
        var start = App() with { ClassName = "Windows.UI.Core.CoreWindow", ProcessName = "StartMenuExperienceHost.exe" };
        var trayPanel = App() with { ProcessName = "CosmicDWM.exe", IsOwnProcess = true };

        Assert.All(new[] { menu, tooltip, taskbar, start, trayPanel }, s => Assert.False(Filter.IsRealFocus(s)));
        Assert.False(Filter.IsRealFocus(null));
    }

    [Fact]
    public void Real_app_windows_take_the_outline_even_when_floating_or_elevated()
    {
        Assert.True(Filter.IsRealFocus(App()));
        Assert.True(Filter.IsRealFocus(App() with { ClassName = "#32770", ExStyle = WindowExStyles.DlgModalFrame }));
        Assert.True(Filter.IsRealFocus(App() with { IsElevated = true }));
    }
}
