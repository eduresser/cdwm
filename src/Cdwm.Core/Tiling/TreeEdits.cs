using Cdwm.Core.Geometry;

namespace Cdwm.Core.Tiling;

public static class TreeEdits
{
    // A selected group flips its parent, not itself, like cosmic-comp.
    public static bool ToggleOrientation(TilingTree tree, Node focused)
    {
        if (tree.ParentOf(focused) is not { } parent)
            return false;

        parent.Axis = parent.Axis.Other();
        var length = parent.LastRect.IsEmpty ? parent.Sizes.Sum() : parent.LastRect.Extent(parent.Axis);
        if (parent.Sizes.Count == parent.Children.Count)
            SizeVector.Rescale(parent.Sizes, length);
        return true;
    }
}
