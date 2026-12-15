using Cdwm.Core.Geometry;
using Cdwm.Core.Windows;

namespace Cdwm.Core.Tests.Windows;

public class WindowClassifierTests
{
    private const WindowStyles AppStyle =
        WindowStyles.Visible | WindowStyles.Caption | WindowStyles.ThickFrame | WindowStyles.SysMenu |
        WindowStyles.MinimizeBox | WindowStyles.MaximizeBox;

    private static readonly Rect Monitor = new(0, 0, 1920, 1080);

    private static readonly ExceptionRule ExcelSecondary =
        new("office-excel-secondary", WindowDisposition.Ignore, @"EXCEL\.EXE", null, "XLMAIN", null);

    private static WindowSnapshot App(string process = "notepad.exe", string cls = "Notepad") => new(
        Id: new WindowId(0x1234),
        ClassName: cls,
        ProcessName: process,
        HostedProcessName: null,
        Title: "Untitled",
        Style: AppStyle,
        ExStyle: WindowExStyles.WindowEdge | WindowExStyles.AppWindow,
        Owner: null,
        IsTopLevel: true,
        Cloak: CloakState.None,
        IsMinimized: false,
        IsMaximized: false,
        VisibleFrame: new Rect(100, 100, 800, 600),
        MonitorBounds: Monitor,
        DeclaredLimits: null,
        IsElevated: false,
        IsOwnProcess: false);

    private static Classification Classify(WindowSnapshot? s, bool cdwmElevated = false, params ExceptionRule[] rules) =>
        new WindowClassifier(rules, cdwmElevated).Classify(s);

    [Fact]
    public void Normal_resizable_app_window_is_tiled()
    {
        Assert.Equal(new Classification(WindowDisposition.Tile, ClassificationReason.Eligible, null), Classify(App()));
    }

    [Fact]
    public void Window_cloaked_only_by_the_shell_is_still_tiled_but_app_cloaked_is_ignored()
    {
        Assert.Equal(WindowDisposition.Tile, Classify(App() with { Cloak = CloakState.Shell }).Disposition);
        Assert.Equal(ClassificationReason.AppCloaked,
            Classify(App() with { Cloak = CloakState.App | CloakState.Inherited }).Reason);
    }

    public static TheoryData<string, ClassificationReason> IgnoredShapes => new()
    {
        { "child", ClassificationReason.NotTopLevel },
        { "not-root", ClassificationReason.NotTopLevel },
        { "tool", ClassificationReason.ToolWindow },
        { "no-activate", ClassificationReason.NoActivate },
        { "no-caption", ClassificationReason.NoCaption },
        { "owned-no-caption", ClassificationReason.MenuLikePopup },
        { "invisible", ClassificationReason.Invisible },
    };

    [Theory]
    [MemberData(nameof(IgnoredShapes))]
    public void Menus_tooltips_tool_windows_and_children_are_ignored(string shape, ClassificationReason reason)
    {
        var app = App();
        var s = shape switch
        {
            "child" => app with { Style = AppStyle | WindowStyles.Child },
            "not-root" => app with { IsTopLevel = false },
            "tool" => app with { ExStyle = WindowExStyles.ToolWindow },
            "no-activate" => app with { ExStyle = WindowExStyles.NoActivate },
            "no-caption" => app with { Style = WindowStyles.Visible | WindowStyles.Popup },
            "owned-no-caption" => app with { Style = WindowStyles.Visible | WindowStyles.Popup, Owner = new WindowId(7) },
            "invisible" => app with { Style = AppStyle & ~WindowStyles.Visible },
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };

        Assert.Equal(new Classification(WindowDisposition.Ignore, reason, null), Classify(s));
    }

    [Fact]
    public void Layered_window_is_tiled_unless_it_is_click_through()
    {
        var console = App("powershell.exe", "ConsoleWindowClass") with { ExStyle = WindowExStyles.Layered };
        var overlay = App() with { ExStyle = WindowExStyles.Layered | WindowExStyles.Transparent };

        Assert.Equal(WindowDisposition.Tile, Classify(console).Disposition);
        Assert.Equal(new Classification(WindowDisposition.Ignore, ClassificationReason.Layered, null), Classify(overlay));
    }

    [Fact]
    public void Unreadable_window_is_ignored_without_throwing()
    {
        Assert.Equal(new Classification(WindowDisposition.Ignore, ClassificationReason.Unreadable, null), Classify(null));
        Assert.Equal(ClassificationReason.Unreadable, Classify(App() with { ClassName = "" }).Reason);
        Assert.Equal(ClassificationReason.Unreadable, Classify(App() with { ProcessName = "" }).Reason);
    }

    [Fact]
    public void Fixed_size_windows_float_but_unknown_limits_do_not()
    {
        var noFrame = App() with { Style = AppStyle & ~WindowStyles.ThickFrame };
        var minEqualsMax = App() with { DeclaredLimits = new SizeLimits(new Size(400, 300), new Size(400, 300)) };
        var unknownMax = App() with { DeclaredLimits = new SizeLimits(default, default) };

        Assert.Equal(new Classification(WindowDisposition.Float, ClassificationReason.FixedSize, null), Classify(noFrame));
        Assert.Equal(ClassificationReason.FixedSize, Classify(minEqualsMax).Reason);
        Assert.Equal(WindowDisposition.Tile, Classify(unknownMax).Disposition);
    }

    [Fact]
    public void Resizable_window_without_a_maximize_box_floats_unless_a_rule_says_otherwise()
    {
        var progress = App("explorer.exe", "OperationStatusWindow") with { Style = AppStyle & ~WindowStyles.MaximizeBox };
        var force = new ExceptionRule("force-tile", WindowDisposition.Tile, @"explorer\.exe", "OperationStatusWindow", null, null);

        Assert.Equal(new Classification(WindowDisposition.Float, ClassificationReason.NoMaximizeBox, null), Classify(progress));
        Assert.Equal(WindowDisposition.Tile, Classify(progress, false, force).Disposition);
    }

    public static TheoryData<string, ClassificationReason> DialogShapes => new()
    {
        { "#32770", ClassificationReason.Dialog },
        { "modal-frame", ClassificationReason.Dialog },
        { "owned", ClassificationReason.OwnedWindow },
    };

    [Theory]
    [MemberData(nameof(DialogShapes))]
    public void Dialogs_float(string shape, ClassificationReason reason)
    {
        var app = App();
        var s = shape switch
        {
            "modal-frame" => app with { ExStyle = WindowExStyles.DlgModalFrame },
            "owned" => app with { Owner = new WindowId(7) },
            _ => app with { ClassName = shape },
        };

        Assert.Equal(new Classification(WindowDisposition.Float, reason, null), Classify(s));
    }

    [Fact]
    public void Rule_with_class_not_pattern_ignores_secondary_windows_but_tiles_the_main_one()
    {
        var main = App("excel.exe", "XLMAIN");
        var secondary = App("EXCEL.EXE", "bosa_sdm_XL9");

        Assert.Equal(WindowDisposition.Tile, Classify(main, rules: ExcelSecondary).Disposition);
        Assert.Equal(
            new Classification(WindowDisposition.Ignore, ClassificationReason.BuiltInIgnore, "office-excel-secondary"),
            Classify(secondary, rules: ExcelSecondary));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(null)]
    public void Elevated_window_is_ignored_when_cosmicdwm_is_not_elevated(bool? elevated)
    {
        var s = App() with { IsElevated = elevated };

        Assert.Equal(new Classification(WindowDisposition.Ignore, ClassificationReason.Elevated, null), Classify(s));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(null)]
    public void Elevated_window_is_tiled_when_cosmicdwm_is_elevated(bool? elevated)
    {
        var s = App() with { IsElevated = elevated };

        Assert.Equal(WindowDisposition.Tile, Classify(s, cdwmElevated: true).Disposition);
    }

    [Fact]
    public void Only_a_captionless_window_covering_its_monitor_is_full_screen()
    {
        var covering = App() with
        {
            Style = WindowStyles.Visible | WindowStyles.Popup,
            VisibleFrame = new Rect(1, 0, 1918, 1080),
        };

        Assert.True(WindowClassifier.IsFullscreen(covering));
        Assert.False(WindowClassifier.IsFullscreen(covering with { Style = AppStyle }));
        Assert.False(WindowClassifier.IsFullscreen(covering with { VisibleFrame = new Rect(2, 0, 1918, 1080) }));
    }
}
