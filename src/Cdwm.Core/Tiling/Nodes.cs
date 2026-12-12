using Cdwm.Core.Geometry;

namespace Cdwm.Core.Tiling;

public abstract class Node
{
    private protected Node()
    {
    }

    // Groups keep the rect before gap insets; leaves keep the rect after them.
    public Rect LastRect { get; set; }

    public abstract IEnumerable<WindowId> Windows { get; }

    public IEnumerable<Leaf> Leaves()
    {
        var pending = new Stack<Node>();
        pending.Push(this);
        while (pending.TryPop(out var node))
        {
            switch (node)
            {
                case Leaf leaf:
                    yield return leaf;
                    break;
                case Group group:
                    for (var i = group.Children.Count - 1; i >= 0; i--)
                        pending.Push(group.Children[i]);
                    break;
            }
        }
    }
}

public sealed class Group : Node
{
    public Group(Axis axis, IEnumerable<Node> children, IEnumerable<int> sizes)
    {
        Axis = axis;
        Children = [.. children];
        Sizes = [.. sizes];
    }

    public Axis Axis { get; set; }

    public List<Node> Children { get; }

    // Absolute pixel lengths along Axis, one per child, summing to the group's length.
    public List<int> Sizes { get; }

    public List<Node> FocusPath { get; } = [];

    public override IEnumerable<WindowId> Windows => Leaves().SelectMany(leaf => leaf.Windows);

    public static Group Pair(Axis axis, Node first, Node second, Rect slot) =>
        new(axis, [first, second], SizeVector.Even(slot.Extent(axis), 2)) { LastRect = slot };
}

public sealed class Leaf : Node
{
    public Leaf(WindowId window) => Window = window;

    public Leaf(Stack stack) => Stack = stack;

    public WindowId? Window { get; set; }

    public Stack? Stack { get; set; }

    public bool IsStack => Stack is not null;

    public WindowId? ActiveWindow => Stack is { } stack ? stack.ActiveWindow : Window;

    public override IEnumerable<WindowId> Windows =>
        Stack is { } stack ? stack.Windows : Window is { } window ? [window] : [];
}

public sealed class Stack
{
    public Stack(IEnumerable<WindowId> windows, int active = 0)
    {
        Windows = [.. windows];
        Active = active;
    }

    public List<WindowId> Windows { get; }

    public int Active { get; set; }

    public WindowId? ActiveWindow =>
        Windows.Count == 0 ? null : Windows[Math.Clamp(Active, 0, Windows.Count - 1)];
}
