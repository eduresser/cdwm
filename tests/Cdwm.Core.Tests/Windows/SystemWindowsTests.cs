using Cdwm.Core.Geometry;
using Cdwm.Core.Windows;

namespace Cdwm.Core.Tests.Windows;

public class SystemWindowsTests
{
    private const WindowStyles AppStyle =
        WindowStyles.Visible | WindowStyles.Caption | WindowStyles.ThickFrame | WindowStyles.SysMenu | WindowStyles.MaximizeBox;

    private static WindowSnapshot App(string process, string cls, string title = "Window", bool own = false) => new(
        Id: new WindowId(0x4242),
        ClassName: cls,
        ProcessName: process,
        HostedProcessName: null,
        Title: title,
        Style: AppStyle,
        ExStyle: WindowExStyles.WindowEdge,
        Owner: null,
        IsTopLevel: true,
        Cloak: CloakState.None,
        IsMinimized: false,
        IsMaximized: false,
        VisibleFrame: new Rect(100, 100, 800, 600),
        MonitorBounds: new Rect(0, 0, 1920, 1080),
        DeclaredLimits: null,
        IsElevated: false,
        IsOwnProcess: own);

    private static Classification Classify(WindowSnapshot s) => new WindowClassifier([], false).Classify(s);

    // Styles as Windows 10 reports them for its own surfaces.
    public static TheoryData<string, string, WindowStyles, WindowExStyles> ShellSurfaces => new()
    {
        { "explorer.exe", "Shell_TrayWnd", (WindowStyles)0x96000000, WindowExStyles.Topmost | WindowExStyles.ToolWindow },
        { "explorer.exe", "Progman", (WindowStyles)0x96000000, WindowExStyles.ToolWindow },
        { "explorer.exe", "NotifyIconOverflowWindow", (WindowStyles)0x94020000, WindowExStyles.Topmost | WindowExStyles.ToolWindow },
        { "StartMenuExperienceHost.exe", "Windows.UI.Core.CoreWindow", (WindowStyles)0x94000000, WindowExStyles.None },
        { "SearchApp.exe", "Windows.UI.Core.CoreWindow", (WindowStyles)0x94000000, WindowExStyles.None },
        { "TextInputHost.exe", "Windows.UI.Core.CoreWindow", (WindowStyles)0x94000000, WindowExStyles.None },
        { "chrome.exe", "Chrome_RenderWidgetHostHWND", (WindowStyles)0x56300000, WindowExStyles.None },
        { "explorer.exe", "tooltips_class32", (WindowStyles)0x94000003, WindowExStyles.Topmost | WindowExStyles.Transparent | WindowExStyles.ToolWindow | WindowExStyles.Layered },
    };

    [Theory]
    [MemberData(nameof(ShellSurfaces))]
    public void Windows_shell_surfaces_are_ignored_by_their_shape(string process, string cls, WindowStyles style, WindowExStyles ex)
    {
        Assert.Equal(WindowDisposition.Ignore, Classify(App(process, cls) with { Style = style, ExStyle = ex }).Disposition);
    }

    [Theory]
    [InlineData("HwndWrapper[cdwm;;outline]")]
    [InlineData("CdwmTabBar")]
    [InlineData("Chrome_RenderWidgetHostHWND")]
    public void Own_windows_are_ignored_whatever_they_look_like(string cls)
    {
        Assert.Equal(
            new Classification(WindowDisposition.Ignore, ClassificationReason.OwnWindow, null),
            Classify(App("cdwm.exe", cls, own: true)));
    }

    [Fact]
    public void Store_app_frame_is_matched_by_the_hosted_app_process()
    {
        var frame = App("ApplicationFrameHost.exe", "ApplicationFrameWindow", "Calculator")
            with { HostedProcessName = "CalculatorApp.exe" };
        var rules = new[]
        {
            new ExceptionRule("frame-host", WindowDisposition.Ignore, @"ApplicationFrameHost\.exe", null, null, null),
            new ExceptionRule("calculator", WindowDisposition.Float, @"CalculatorApp\.exe", null, null, null),
        };

        Assert.Equal(
            new Classification(WindowDisposition.Float, ClassificationReason.BuiltInFloat, "calculator"),
            new WindowClassifier(rules, false).Classify(frame));
        Assert.Equal(WindowDisposition.Tile, Classify(frame).Disposition);
    }

    [Theory]
    [InlineData(CloakState.None, CloakMeaning.Visible)]
    [InlineData(CloakState.Shell, CloakMeaning.OtherDesktop)]
    [InlineData(CloakState.Shell | CloakState.Inherited, CloakMeaning.OtherDesktop)]
    [InlineData(CloakState.Shell | CloakState.App, CloakMeaning.OtherDesktop)]
    [InlineData(CloakState.App, CloakMeaning.Hidden)]
    [InlineData(CloakState.Inherited, CloakMeaning.Hidden)]
    [InlineData(CloakState.App | CloakState.Inherited, CloakMeaning.Hidden)]
    public void Shell_cloak_means_another_desktop_and_app_cloak_means_hidden(CloakState state, CloakMeaning meaning)
    {
        Assert.Equal(meaning, CloakInterpreter.Interpret(state));
    }
}
