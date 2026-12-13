using Cdwm.Core.Settings;

namespace Cdwm.Core.Tests.Settings;

public class ActivationCommandTests
{
    [Fact]
    public void Second_launch_sends_open_quit_or_open_by_argument()
    {
        Assert.Equal("open", ActivationCommand.FromArgs([]).Line);
        Assert.Equal("quit", ActivationCommand.FromArgs(["--quit"]).Line);
        Assert.Equal("open", ActivationCommand.FromArgs(["--frobnicate"]).Line);
        Assert.Same(ActivationCommand.RestoreTaskbar, ActivationCommand.FromArgs(["--restore-taskbar"]));
    }

    [Theory]
    [InlineData("open", "open")]
    [InlineData("quit\r\n", "quit")]
    [InlineData(" open\n", "open")]
    public void Known_pipe_lines_are_accepted(string line, string expected)
    {
        Assert.True(ActivationCommand.TryParseLine(line, out var command));
        Assert.Equal(expected, command.Line);
    }

    [Theory]
    [InlineData("")]
    [InlineData("exit")]
    [InlineData("--quit")]
    [InlineData("restore-taskbar")]
    [InlineData("open please")]
    [InlineData(null)]
    public void Any_other_pipe_message_is_ignored(string? line)
    {
        Assert.False(ActivationCommand.TryParseLine(line, out _));
    }
}
