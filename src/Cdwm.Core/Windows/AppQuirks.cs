namespace Cdwm.Core.Windows;

[Flags]
public enum AppQuirk
{
    None = 0,
    HidesToTray = 1,
    ShowsOnTitleChange = 2,
    SlowFirstLayout = 4,
}

public static class AppQuirks
{
    private static readonly Dictionary<string, AppQuirk> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["explorer.exe"] = AppQuirk.HidesToTray,
        ["chrome.exe"] = AppQuirk.HidesToTray,
        ["ApplicationFrameHost.exe"] = AppQuirk.HidesToTray,
        ["idea64.exe"] = AppQuirk.HidesToTray | AppQuirk.ShowsOnTitleChange,
        ["steam.exe"] = AppQuirk.HidesToTray | AppQuirk.ShowsOnTitleChange,
        ["firefox.exe"] = AppQuirk.HidesToTray | AppQuirk.ShowsOnTitleChange | AppQuirk.SlowFirstLayout,
    };

    public static AppQuirk For(string? processName) =>
        processName is not null && Known.TryGetValue(processName, out var quirks) ? quirks : AppQuirk.None;
}
