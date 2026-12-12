using Cdwm.Core.Geometry;

namespace Cdwm.Core.Tiling;

public static class TreeEdits
{
    // A selected group flips itself, as in KOSMIC; a window flips its parent.
    public static bool ToggleOrientation(TilingTree tree, Node focused)
    {
        if ((focused as Group ?? tree.ParentOf(focused)) is not { } parent)
            return false;

        parent.Axis = parent.Axis.Other();
        var length = parent.LastRect.IsEmpty ? parent.Sizes.Sum() : parent.LastRect.Extent(parent.Axis);
        if (parent.Sizes.Count == parent.Children.Count)
            SizeVector.Rescale(parent.Sizes, length);
        return true;
    }
}
