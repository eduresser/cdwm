using Cdwm.Core.Geometry;
using Cdwm.Core.Tiling;

namespace Cdwm.Core.Tests.Tiling;

public class TreeAuditTests
{
    private static readonly WindowId A = new(1);
    private static readonly WindowId B = new(2);
    private static readonly WindowId C = new(3);
    private static readonly WindowId D = new(4);
    private static readonly WindowId Dead = new(9);

    [Fact]
    public void Audit_repairs_one_child_groups_bad_sizes_dead_leaves_and_duplicates()
    {
        var lonelyChild = new Leaf(A);
        var lonely = new Group(Axis.Column, [lonelyChild], [1000]);
        var badSizes = new Group(Axis.Column, [new Leaf(B), new Leaf(C), new Leaf(Dead)], [700, 301]);
        var duplicate = new Leaf(B);
        var root = new Group(Axis.Row, [lonely, badSizes, duplicate], [600, 900, 500]);
        var tree = new TilingTree(default, root);

        var result = tree.Audit(new HashSet<WindowId> { A, B, C });

        Assert.True(result.Changed);
        Assert.Empty(result.Orphans);
        Assert.Same(root, tree.Root);
        Assert.Equal([lonelyChild, badSizes], root.Children);
        Assert.Equal([800, 1200], root.Sizes);
        Assert.Equal([B, C], badSizes.Windows);
        Assert.Equal([500, 501], badSizes.Sizes);
        Assert.Equal([A, B, C], tree.Windows);
    }

    [Fact]
    public void Bad_size_vector_is_split_evenly_over_its_length()
    {
        var group = new Group(Axis.Row, [new Leaf(A), new Leaf(B), new Leaf(C)], [700, 300]);
        var tree = new TilingTree(default, group);

        var result = tree.Audit(new HashSet<WindowId> { A, B, C });

        Assert.True(result.Changed);
        Assert.Equal([333, 333, 334], group.Sizes);
    }

    [Fact]
    public void Healthy_tree_is_left_unchanged_and_untracked_windows_are_reported()
    {
        var stack = new Leaf(new Stack([B, C], active: 1));
        var root = new Group(Axis.Row, [new Leaf(A), stack], [1000, 1000]);
        var tree = new TilingTree(default, root);

        var result = tree.Audit(new HashSet<WindowId> { A, B, C, D });

        Assert.False(result.Changed);
        Assert.Equal([D], result.Orphans);
        Assert.Equal([1000, 1000], root.Sizes);
    }

    [Fact]
    public void Dead_stack_members_are_dropped_and_the_active_tab_is_kept()
    {
        var stack = new Leaf(new Stack([Dead, B, C], active: 2));
        var root = new Group(Axis.Row, [new Leaf(A), stack], [1000, 1000]);
        var tree = new TilingTree(default, root);

        var result = tree.Audit(new HashSet<WindowId> { A, B, C });

        Assert.True(result.Changed);
        Assert.Equal([B, C], stack.Stack!.Windows);
        Assert.Equal(C, stack.ActiveWindow);
    }

    [Fact]
    public void Group_left_with_a_single_child_after_removals_collapses_to_the_root_leaf()
    {
        var survivor = new Leaf(A);
        var root = new Group(Axis.Row, [survivor, new Leaf(new Stack([Dead]))], [1000, 1000]);
        var tree = new TilingTree(default, root);

        var result = tree.Audit(new HashSet<WindowId> { A });

        Assert.True(result.Changed);
        Assert.Same(survivor, tree.Root);
    }
}
