namespace Cdwm.Core.Workspaces;

public enum DesktopBackendKind
{
    Unsupported,
    Windows10,
    Windows11_24H2,
}

public static class BackendSelection
{
    private const int FirstWindows10Build = 19041;
    private const int LastWindows10Build = 19045;
    private const int FirstWindows11_24H2Build = 26100;

    public static DesktopBackendKind Select(int build) => build switch
    {
        >= FirstWindows10Build and <= LastWindows10Build => DesktopBackendKind.Windows10,
        >= FirstWindows11_24H2Build => DesktopBackendKind.Windows11_24H2,
        _ => DesktopBackendKind.Unsupported,
    };
}
