using Cdwm.Core.Workspaces;

namespace Cdwm.Core.Tests.Workspaces;

public class NativeSwitchTests
{
    [Theory]
    [InlineData(1, 2, 1)]
    [InlineData(1, 0, -1)]
    [InlineData(0, 1, 1)]
    public void Neighbour_on_windows_10_with_animations_uses_the_native_shortcut(int current, int target, int expected)
    {
        Assert.Equal(expected, NativeSwitch.Direction(current, target, animationsOn: true, windows10: true));
    }

    [Theory]
    [InlineData(1, 3)]
    [InlineData(3, 0)]
    [InlineData(2, 2)]
    [InlineData(-1, 0)]
    [InlineData(0, -1)]
    public void Other_targets_use_the_api_switch(int current, int target)
    {
        Assert.Null(NativeSwitch.Direction(current, target, animationsOn: true, windows10: true));
    }

    [Fact]
    public void Animations_off_uses_the_api_switch()
    {
        Assert.Null(NativeSwitch.Direction(1, 2, animationsOn: false, windows10: true));
    }

    [Fact]
    public void Windows_11_uses_the_api_switch()
    {
        Assert.Null(NativeSwitch.Direction(1, 2, animationsOn: true, windows10: false));
    }
}
