using Cdwm.Core.Geometry;

namespace Cdwm.Core.Tiling.Navigation;

// Up/Down out of a row inside a column: the node keeps its width and takes the full height on its side, while
// the rest of its row and the row ahead stack next to it.
public static class GrowAcross
{
    // False leaves the tree untouched.
    public static bool Apply(TilingTree tree, Node node, Direction dir)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(node);

        if (dir.ToAxis() != Axis.Column
            || tree.ParentOf(node) is not { Axis: Axis.Row } row
            || tree.ParentOf(row) is not { Axis: Axis.Column } column
            || row.Sizes.Count != row.Children.Count
            || column.Sizes.Count != column.Children.Count)
        {
            return false;
        }

        var before = dir.IsBefore();
        var rowIndex = column.Children.IndexOf(row);
        var aheadIndex = before ? rowIndex - 1 : rowIndex + 1;
        if (aheadIndex < 0 || aheadIndex >= column.Children.Count)
            return false;

        var ahead = column.Children[aheadIndex];
        var index = row.Children.IndexOf(node);
        var rowTotal = row.Sizes.Sum();
        var nodeSize = row.Sizes[index];
        var nodeFirst = index * 2 < row.Children.Count;
        var aheadSize = column.Sizes[aheadIndex];
        var rowSize = column.Sizes[rowIndex];
        var low = Math.Min(aheadIndex, rowIndex);
        var slot = row.LastRect;

        // The row loses the node's share without redistribution: the next layout rescales it.
        row.Children.RemoveAt(index);
        row.Sizes.RemoveAt(index);
        row.FocusPath.RemoveAll(entry => ReferenceEquals(entry, node));
        column.Children.Remove(ahead);
        column.Children.Remove(row);
        column.FocusPath.RemoveAll(entry => ReferenceEquals(entry, ahead) || ReferenceEquals(entry, row));
        var rest = row.Children.Count == 1 ? row.Children[0] : row;

        var pair = new Group(
            Axis.Column,
            before ? [ahead, rest] : [rest, ahead],
            before ? [aheadSize, rowSize] : [rowSize, aheadSize]) { LastRect = slot };
        var grown = new Group(
            Axis.Row,
            nodeFirst ? [node, pair] : [pair, node],
            nodeFirst ? [nodeSize, rowTotal - nodeSize] : [rowTotal - nodeSize, nodeSize]) { LastRect = slot };

        column.Children.Insert(low, grown);
        column.Sizes.RemoveRange(low, 2);
        column.Sizes.Insert(low, aheadSize + rowSize);
        if (column.Children.Count == 1)
            tree.Replace(column, grown);
        return true;
    }
}
