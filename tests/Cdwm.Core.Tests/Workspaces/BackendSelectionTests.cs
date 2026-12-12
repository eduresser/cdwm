using Cdwm.Core.Workspaces;

namespace Cdwm.Core.Tests.Workspaces;

public class BackendSelectionTests
{
    [Theory]
    [InlineData(19041, DesktopBackendKind.Windows10)]
    [InlineData(19045, DesktopBackendKind.Windows10)]
    [InlineData(18363, DesktopBackendKind.Unsupported)]
    [InlineData(22631, DesktopBackendKind.Unsupported)]
    [InlineData(26100, DesktopBackendKind.Windows11_24H2)]
    [InlineData(26200, DesktopBackendKind.Windows11_24H2)]
    [InlineData(19046, DesktopBackendKind.Unsupported)]
    [InlineData(26099, DesktopBackendKind.Unsupported)]
    public void Backend_is_chosen_from_the_windows_build(int build, DesktopBackendKind expected)
    {
        Assert.Equal(expected, BackendSelection.Select(build));
    }
}
