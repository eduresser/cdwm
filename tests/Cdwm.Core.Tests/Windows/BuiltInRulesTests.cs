using Cdwm.Core.Geometry;
using Cdwm.Core.Windows;

namespace Cdwm.Core.Tests.Windows;

public class BuiltInRulesTests
{
    private const WindowStyles AppStyle =
        WindowStyles.Visible | WindowStyles.Caption | WindowStyles.ThickFrame | WindowStyles.SysMenu;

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

    private static Classification Classify(WindowSnapshot s) => new WindowClassifier(BuiltInRules.All, false).Classify(s);

    [Fact]
    public void Every_built_in_pattern_compiles_and_matches_the_whole_value_only()
    {
        var patterns = BuiltInRules.All
            .SelectMany(r => new[] { r.ProcessPattern, r.ClassPattern, r.ClassNotPattern, r.TitlePattern })
            .Where(p => p is not null)
            .ToList();

        Assert.Equal(19, BuiltInRules.All.Count);
        Assert.Equal(BuiltInRules.All.Count, BuiltInRules.All.Select(r => r.Name).Distinct().Count());
        Assert.All(patterns, p => Assert.NotNull(ExceptionRule.Compile(p)));

        Assert.Equal(WindowDisposition.Tile, Classify(App("MySearchHost.exe", "Window")).Disposition);
        Assert.Equal(WindowDisposition.Tile, Classify(App("notepad.exe", "WorkerWindow")).Disposition);
        Assert.Equal(WindowDisposition.Tile, Classify(App("notepad.exe", "Progman2")).Disposition);
    }

    public static TheoryData<string, string, string> ShellSurfaces => new()
    {
        { "StartMenuExperienceHost.exe", "Windows.UI.Core.CoreWindow", "shell-experience" },
        { "SearchHost.exe", "Windows.UI.Core.CoreWindow", "windows-search" },
        { "searchapp.exe", "Windows.UI.Core.CoreWindow", "windows-search" },
        { "ShellExperienceHost.exe", "Windows.UI.Core.CoreWindow", "shell-experience" },
        { "LockApp.exe", "Windows.UI.Core.CoreWindow", "lock-app" },
        { "ScreenClippingHost.exe", "Windows.UI.Core.CoreWindow", "screen-clipping" },
        { "chrome.exe", "Chrome_RenderWidgetHostHWND", "chromium-render-surface" },
        { "explorer.exe", "Shell_TrayWnd", "desktop-surfaces" },
        { "explorer.exe", "Shell_SecondaryTrayWnd", "desktop-surfaces" },
        { "explorer.exe", "XamlExplorerHostIslandWindow", "desktop-surfaces" },
    };

    [Theory]
    [MemberData(nameof(ShellSurfaces))]
    public void Windows_shell_surfaces_are_ignored(string process, string cls, string rule)
    {
        Assert.Equal(
            new Classification(WindowDisposition.Ignore, ClassificationReason.BuiltInIgnore, rule),
            Classify(App(process, cls)));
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

    public static TheoryData<string, string, string, WindowDisposition, string?> AppDecisions => new()
    {
        { "Taskmgr.exe", "TaskManagerWindow", "Task Manager", WindowDisposition.Tile, null },
        { "EXCEL.EXE", "XLMAIN", "Book1", WindowDisposition.Tile, null },
        { "excel.exe", "EXCEL7", "Book1", WindowDisposition.Ignore, "office-excel-secondary" },
        { "steam.exe", "SDL_app", "Sign in to Steam", WindowDisposition.Float, "steam-login" },
        { "steam.exe", "SDL_app", "Steam", WindowDisposition.Tile, null },
        { "idea64.exe", "SunAwtFrame", "Welcome to IntelliJ IDEA", WindowDisposition.Float, "jetbrains-welcome" },
        { "msedge.exe", "Chrome_WidgetWin_1", "Picture in picture", WindowDisposition.Ignore, "picture-in-picture" },
        { "msedge.exe", "Chrome_WidgetWin_1", "News - Microsoft Edge", WindowDisposition.Tile, null },
    };

    [Theory]
    [MemberData(nameof(AppDecisions))]
    public void Built_in_rules_target_only_the_listed_app_windows(
        string process, string cls, string title, WindowDisposition disposition, string? rule)
    {
        var result = Classify(App(process, cls, title));

        Assert.Equal(disposition, result.Disposition);
        Assert.Equal(rule, result.RuleName);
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

    [Theory]
    [InlineData("FIREFOX.EXE", AppQuirk.HidesToTray | AppQuirk.ShowsOnTitleChange | AppQuirk.SlowFirstLayout)]
    [InlineData("steam.exe", AppQuirk.HidesToTray | AppQuirk.ShowsOnTitleChange)]
    [InlineData("chrome.exe", AppQuirk.HidesToTray)]
    [InlineData("notepad.exe", AppQuirk.None)]
    [InlineData(null, AppQuirk.None)]
    public void App_quirks_are_looked_up_by_process_name_ignoring_case(string? process, AppQuirk quirks)
    {
        Assert.Equal(quirks, AppQuirks.For(process));
    }
}
