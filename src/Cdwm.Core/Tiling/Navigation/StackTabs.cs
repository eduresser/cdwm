using Cdwm.Core.Geometry;

namespace Cdwm.Core.Tiling.Navigation;

public static class StackTabs
{
    // Returns the newly active window; null for a plain window or a stack of one.
    public static WindowId? Cycle(Leaf stack, int step)
    {
        ArgumentNullException.ThrowIfNull(stack);
        if (stack.Stack is not { Windows.Count: > 1 } members)
            return null;

        var count = members.Windows.Count;
        var active = Math.Clamp(members.Active, 0, count - 1);
        var next = ((active + step) % count + count) % count;
        Stacking.SetActive(stack, next);
        return members.Windows[next];
    }

    public static MoveStepResult MoveTab(TilingTree tree, Leaf stack, Direction dir)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(stack);
        return stack.Stack is { Windows.Count: > 1 }
            ? MoveStep.Apply(tree, stack, dir)
            : MoveStepResult.None;
    }
}
