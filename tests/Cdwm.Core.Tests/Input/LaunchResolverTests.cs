using Cdwm.Core.Input;

namespace Cdwm.Core.Tests.Input;

public class LaunchResolverTests
{
    private sealed record FakeEnvironment(string? WindowsTerminalPath, string? HttpHandlerPath, string UserProfilePath)
        : ILaunchEnvironment;

    private static readonly FakeEnvironment Installed = new(
        @"C:\Users\ana\AppData\Local\Microsoft\WindowsApps\wt.exe",
        @"C:\Program Files\Mozilla Firefox\firefox.exe",
        @"C:\Users\ana");

    private static readonly FakeEnvironment Bare = new(null, null, @"C:\Users\ana");

    [Fact]
    public void Quoted_override_splits_executable_from_arguments()
    {
        var overrides = new LaunchOverrides(@"""C:\Tools\alacritty.exe"" --working-directory C:\", null, null);

        var command = LaunchResolver.Resolve(LaunchKind.Terminal, overrides, Installed);

        Assert.Equal(new LaunchCommand(@"C:\Tools\alacritty.exe", @"--working-directory C:\"), command);
    }

    [Fact]
    public void Unquoted_override_takes_first_token_as_executable()
    {
        var overrides = new LaunchOverrides(null, "  chrome.exe   --new-window  ", "totalcmd.exe");

        Assert.Equal(new LaunchCommand("chrome.exe", "--new-window"),
            LaunchResolver.Resolve(LaunchKind.Browser, overrides, Installed));
        Assert.Equal(new LaunchCommand("totalcmd.exe", ""),
            LaunchResolver.Resolve(LaunchKind.Files, overrides, Installed));
    }

    [Fact]
    public void Task_view_runs_the_shell_command_and_ignores_overrides()
    {
        var overrides = new LaunchOverrides("x.exe", "y.exe", "z.exe");
        var expected = new LaunchCommand("explorer.exe", "shell:::{3080F90E-D7AD-11D9-BD98-0000947B0257}");

        Assert.Equal(expected, LaunchResolver.Resolve(LaunchKind.TaskView, overrides, Installed));
        Assert.Equal(expected, LaunchResolver.Resolve(LaunchKind.TaskView, LaunchOverrides.None, Bare));
    }

    [Fact]
    public void Blank_override_falls_back_to_default()
    {
        var overrides = new LaunchOverrides("   ", "\"\"", "");

        Assert.Equal(new LaunchCommand(Installed.WindowsTerminalPath!, ""),
            LaunchResolver.Resolve(LaunchKind.Terminal, overrides, Installed));
        Assert.Equal(new LaunchCommand(Installed.HttpHandlerPath!, ""),
            LaunchResolver.Resolve(LaunchKind.Browser, overrides, Installed));
        Assert.Equal(new LaunchCommand("explorer.exe", @"""C:\Users\ana"""),
            LaunchResolver.Resolve(LaunchKind.Files, overrides, Installed));
    }

    [Fact]
    public void Defaults_fall_back_when_terminal_and_browser_are_missing()
    {
        Assert.Equal(new LaunchCommand("powershell.exe", ""),
            LaunchResolver.Resolve(LaunchKind.Terminal, LaunchOverrides.None, Bare));
        Assert.Equal(new LaunchCommand("https://", ""),
            LaunchResolver.Resolve(LaunchKind.Browser, LaunchOverrides.None, Bare));
        Assert.Equal(new LaunchCommand("explorer.exe", @"""C:\Users\ana"""),
            LaunchResolver.Resolve(LaunchKind.Files, LaunchOverrides.None, Bare));
    }
}
