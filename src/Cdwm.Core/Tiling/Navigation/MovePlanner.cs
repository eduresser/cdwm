using Cdwm.Core.Geometry;
using Cdwm.Core.Tiling.Sizing;

namespace Cdwm.Core.Tiling.Navigation;

public readonly record struct MoveContext(Rect Area, Gaps Gaps, IConstraintSource Minimums, int TabBarHeight);

public enum MovePlanKind
{
    Nothing,
    Grow,
    Steps,
    StepsThenHalf,
    StepsThenLeave,
}

public readonly record struct MovePlan(MovePlanKind Kind, int Count = 0)
{
    public static MovePlan Nothing => new(MovePlanKind.Nothing);

    public static MovePlan Grow => new(MovePlanKind.Grow);

    public static MovePlan Steps(int count) => new(MovePlanKind.Steps, count);

    public static MovePlan StepsThenHalf(int count) => new(MovePlanKind.StepsThenHalf, count);

    public static MovePlan StepsThenLeave(int count) => new(MovePlanKind.StepsThenLeave, count);
}

public enum MoveOutcomeKind
{
    Nothing,
    Moved,
    Leave,
}

// Leave: the window goes to the neighbouring workspace in the move's direction; the tree is untouched.
public readonly record struct MoveOutcome(MoveOutcomeKind Kind, WindowId? Focus = null)
{
    public static MoveOutcome Nothing => new(MoveOutcomeKind.Nothing);

    public static MoveOutcome Leave => new(MoveOutcomeKind.Leave);

    public static MoveOutcome Moved(WindowId? focus = null) => new(MoveOutcomeKind.Moved, focus);
}

// One key press of a move: steps that change nothing on screen are merged, steps that cannot fit the minimums
// are skipped, Up/Down out of a row grows across, and the strip edge takes half the work area before leaving.
public static class MovePlanner
{
    public const int MaxHops = 16;

    public static MovePlan Plan(TilingTree tree, Node node, Direction dir, MoveContext context)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(node);

        if (!tree.Contains(node))
            return MovePlan.Nothing;

        // A selected group moves one step at a time; so does a tab, whose reorders never change its rect.
        if (node is not Leaf leaf || leaf.Stack is { Windows.Count: > 1 })
            return MovePlan.Steps(1);

        // A layout that already breaks the minimums cannot judge the steps.
        if (!Fits(tree, context))
            return MovePlan.Steps(1);

        var leaves = dir.ToAxis() == Axis.Row;
        if (!leaves)
        {
            var trial = CloneWith(tree, node, out var grown);
            if (grown is not null && GrowAcross.Apply(trial, grown, dir) && Fits(trial, context))
                return MovePlan.Grow;
        }

        var simulated = CloneWith(tree, node, out var moving);
        if (moving is null)
            return MovePlan.Steps(1);

        var window = leaf.ActiveWindow;
        var start = window is { } id ? SettledRect(simulated, id, context) : null;
        for (var k = 1; k <= MaxHops; k++)
        {
            var result = MoveStep.Apply(simulated, moving, dir);
            switch (result.Kind)
            {
                case MoveStepKind.None:
                    return k == 1 ? MovePlan.Nothing : MovePlan.Steps(1);
                case MoveStepKind.Further when !leaves:
                    return MovePlan.Nothing;
                case MoveStepKind.Further:
                    return HalveAtEdge.TryApply(simulated, moving, dir, context)
                        ? MovePlan.StepsThenHalf(k - 1)
                        : MovePlan.StepsThenLeave(k - 1);
                case MoveStepKind.ShiftFocus:
                    return MovePlan.Steps(k);
            }

            if (window is { } moved && SettledRect(simulated, moved, context) == start)
                continue;
            if (Fits(simulated, context))
                return MovePlan.Steps(k);
            if (!leaves)
                return MovePlan.Nothing;
        }

        return MovePlan.Nothing;
    }

    public static MoveOutcome Execute(TilingTree tree, Node node, Direction dir, MovePlan plan, MoveContext context)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(node);

        switch (plan.Kind)
        {
            case MovePlanKind.Grow:
                return GrowAcross.Apply(tree, node, dir) ? MoveOutcome.Moved() : MoveOutcome.Nothing;
            case MovePlanKind.StepsThenLeave:
                // The skipped steps never fitted; the window leaves from where it is.
                return CanLeave(node, dir) ? MoveOutcome.Leave : MoveOutcome.Nothing;
            case MovePlanKind.Steps or MovePlanKind.StepsThenHalf:
                break;
            default:
                return MoveOutcome.Nothing;
        }

        var moved = false;
        WindowId? focus = null;
        for (var i = 0; i < plan.Count; i++)
        {
            var result = MoveStep.Apply(tree, node, dir);
            if (result.Kind == MoveStepKind.Further && !moved)
                return CanLeave(node, dir) ? MoveOutcome.Leave : MoveOutcome.Nothing;
            if (result.Kind is MoveStepKind.None or MoveStepKind.Further)
                break;

            moved = true;
            if (result is { Kind: MoveStepKind.ShiftFocus, Focus: { } shifted })
                focus = shifted;
        }

        if (plan.Kind == MovePlanKind.StepsThenHalf && HalveAtEdge.TryApply(tree, node, dir, context))
            moved = true;
        return moved ? MoveOutcome.Moved(focus) : MoveOutcome.Nothing;
    }

    // A copy of the tree and the node's counterpart in it (null when the node is not in the tree).
    internal static TilingTree CloneWith(TilingTree tree, Node node, out Node? copy)
    {
        var path = new List<int>();
        for (var current = node; tree.ParentOf(current) is { } parent; current = parent)
            path.Add(parent.Children.IndexOf(current));

        var clone = tree.Clone();
        copy = null;
        if (!tree.Contains(node))
            return clone;

        var at = clone.Root;
        for (var i = path.Count - 1; i >= 0 && at is Group group; i--)
            at = group.Children[path[i]];
        copy = at;
        return clone;
    }

    private static bool CanLeave(Node node, Direction dir) => node is Leaf && dir.ToAxis() == Axis.Row;

    private static bool Fits(TilingTree tree, MoveContext context) =>
        Clamp.Fits(tree, context.Area, context.Gaps, context.Minimums, context.TabBarHeight);

    // Where the window lands once the clamp has settled: neighbours resizing around a window that stays put
    // read as a press that did nothing.
    private static Rect? SettledRect(TilingTree tree, WindowId window, MoveContext context)
    {
        var copy = tree.Clone();
        Clamp.Run(copy, context.Area, context.Gaps, context.Minimums, context.TabBarHeight);
        return copy.LeafOf(window)?.LastRect;
    }
}
