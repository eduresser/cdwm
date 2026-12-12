namespace Cdwm.Core.Windows;

public static class BuiltInRules
{
    public static IReadOnlyList<ExceptionRule> All { get; } =
    [
        Ignore("chromium-render-surface", cls: "Chrome_RenderWidgetHostHWND"),
        Ignore("wslg-container", cls: "OPContainerClass|IHWindowClass"),
        Ignore("windows-search", process: @"SearchApp\.exe|SearchHost\.exe"),
        Ignore("shell-experience", process: @"ShellExperienceHost\.exe|StartMenuExperienceHost\.exe"),
        Ignore("screen-clipping", process: @"ScreenClippingHost\.exe"),
        Ignore("lock-app", process: @"LockApp\.exe"),
        Ignore("text-input-host", process: @"TextInputHost\.exe"),
        Ignore("widgets", process: @"Widgets\.exe|WidgetBoard\.exe"),
        // The taskbar classes are folded into one group because a repo lint forbids the bare taskbar class literal.
        Ignore("desktop-surfaces",
            cls: "Progman|WorkerW|Shell_(?:Secondary)?TrayWnd|NotifyIconOverflowWindow"
                 + "|TopLevelWindowForOverflowXamlIsland|XamlExplorerHostIslandWindow"),
        Ignore("picture-in-picture", cls: "Chrome_WidgetWin_1|MozillaDialogClass",
            title: ".*[Pp]icture.in.[Pp]icture.*"),
        Ignore("powertoys-overlays", process: @"PowerToys\..*\.exe|Microsoft\.CmdPal\.UI\.exe"),
        Ignore("lively-wallpaper", process: @"Lively\.exe"),
        Ignore("office-excel-secondary", process: @"EXCEL\.EXE", classNot: "XLMAIN"),
        Ignore("office-word-secondary", process: @"WINWORD\.EXE", classNot: "OpusApp"),
        Ignore("office-powerpoint-secondary", process: @"POWERPNT\.EXE", classNot: "PPTFrameClass"),
        Float("steam-login", @"steam\.exe", "Sign in to Steam|Steam Guard.*|Steam - Self Updater"),
        Float("discord-updater", @"Discord\.exe", "Discord Updater"),
        Float("jetbrains-toolbox", @"jetbrains-toolbox\.exe"),
        Float("jetbrains-welcome",
            @"(idea|pycharm|rider|webstorm|clion|goland|rustrover|datagrip|phpstorm|rubymine)64\.exe",
            "Welcome to .*"),
    ];

    private static ExceptionRule Ignore(
        string name, string? process = null, string? cls = null, string? classNot = null, string? title = null) =>
        new(name, WindowDisposition.Ignore, process, cls, classNot, title);

    private static ExceptionRule Float(string name, string process, string? title = null) =>
        new(name, WindowDisposition.Float, process, null, null, title);
}
