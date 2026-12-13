namespace Cdwm.Core.Workspaces;

// Windows 10's internal switch is instant; only its own Win+Ctrl+arrow shortcut plays the slide, and only to a neighbour.
public static class NativeSwitch
{
    // -1 (left), +1 (right) or null (use the API switch).
    public static int? Direction(int currentIndex, int targetIndex, bool animationsOn, bool windows10)
    {
        if (!windows10 || !animationsOn || currentIndex < 0 || targetIndex < 0)
            return null;

        return (targetIndex - currentIndex) switch
        {
            -1 => -1,
            1 => 1,
            _ => null,
        };
    }
}
