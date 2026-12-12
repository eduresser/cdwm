using Cdwm.Core.Geometry;
using Cdwm.Core.Tiling;

namespace Cdwm.Core.Tests.Tiling;

public class SpaceTests
{
    private static readonly Rect Area = new(0, 0, 1920, 1080);
    private static readonly Gaps NoGaps = new(0, 0);
    private static readonly WindowId A = new(1);
    private static readonly WindowId B = new(2);
    private static readonly WindowId C = new(3);
    private static readonly WindowId D = new(4);

    private static Space NewSpace(bool tiling = true) => new(default, tiling, (_, _) => new Size(1000, 600));

    private static Space Tiled(params WindowId[] windows)
    {
        var space = NewSpace();
        foreach (var window in windows)
        {
            space.Tree.Insert(window, space.Anchor(), Area);
            space.Focus.Touch(window);
            space.Tree.Layout(Area, NoGaps);
        }

        return space;
    }

    private static Rect FloatingRect(Space space, WindowId window)
    {
        Assert.True(space.FloatingRects.TryGet(window, out var rect));
        return rect;
    }

    [Fact]
    public void A_window_floated_again_returns_to_its_last_floating_rect_and_its_sibling_takes_the_slot()
    {
        var space = Tiled(A, B);

        Assert.Equal(FloatingToggle.Floated, space.ToggleFloating(B, Area));
        Assert.Equal(new Rect(460, 240, 1000, 600), FloatingRect(space, B));
        space.NoteFloatingMoved(B, new Rect(100, 100, 800, 600));
        Assert.Equal(FloatingToggle.Tiled, space.ToggleFloating(B, Area));
        Assert.Contains(B, space.Tree.Windows);

        Assert.Equal(FloatingToggle.Floated, space.ToggleFloating(B, Area));

        Assert.Equal([A], space.Tree.Windows);
        Assert.Same(space.Tree.LeafOf(A), space.Tree.Root);
        Assert.Contains(B, space.Floating);
        Assert.Equal(new Rect(100, 100, 800, 600), FloatingRect(space, B));
    }

    [Fact]
    public void Floating_toggle_does_nothing_while_tiling_is_off()
    {
        var space = NewSpace(tiling: false);
        space.Floating.Add(A);

        Assert.Equal(FloatingToggle.None, space.ToggleFloating(A, Area));
        Assert.Contains(A, space.Floating);
        Assert.Null(space.Tree.Root);
    }

    [Fact]
    public void A_window_put_back_into_tiling_splits_the_focused_window_instead_of_its_old_slot()
    {
        var space = Tiled(B, A);
        Assert.Equal(B, ((Leaf)((Group)space.Tree.Root!).Children[0]).Window);
        space.ToggleFloating(B, Area);
        space.Focus.Touch(A);
        space.Tree.Layout(Area, NoGaps);

        Assert.Equal(FloatingToggle.Tiled, space.ToggleFloating(B, Area));

        var root = Assert.IsType<Group>(space.Tree.Root);
        Assert.Equal(Axis.Row, root.Axis);
        Assert.Equal([A, B], root.Children.Select(n => ((Leaf)n).Window!.Value));
        Assert.DoesNotContain(B, space.Floating);
    }

    [Fact]
    public void Switching_tiling_off_floats_every_window_at_its_remembered_or_current_rect()
    {
        var space = Tiled(A, B, C);
        space.FloatingRects.Remember(B, new Rect(100, 100, 800, 600));
        var tiledRects = space.Tree.Layout(Area, new Gaps(8, 0)).ToDictionary(p => p.Leaf.Window!.Value, p => p.Rect);

        Assert.True(space.SetTiling(false, Area, _ => false));

        Assert.False(space.TilingEnabled);
        Assert.Null(space.Tree.Root);
        Assert.Equal([A, B, C], space.Floating.OrderBy(w => w.Value));
        Assert.Equal(new Rect(100, 100, 800, 600), FloatingRect(space, B));
        Assert.Equal(tiledRects[A], FloatingRect(space, A));
        Assert.Equal(tiledRects[C], FloatingRect(space, C));
        Assert.Equal(new Rect(8, 8, 948, 1064), FloatingRect(space, A));
    }

    [Fact]
    public void Switching_tiling_on_inserts_least_recent_first_and_leaves_always_floating_windows_alone()
    {
        var space = NewSpace(tiling: false);
        foreach (var window in new[] { A, B, C, D })
            space.Floating.Add(window);
        space.Focus.Touch(B);
        space.Focus.Touch(A);
        space.Focus.Touch(C);

        Assert.True(space.SetTiling(true, Area, window => window == D));

        // B (least recent) is root, A splits it side by side, C (most recent) splits A's tall half.
        var root = Assert.IsType<Group>(space.Tree.Root);
        Assert.Equal(Axis.Row, root.Axis);
        Assert.Equal(B, ((Leaf)root.Children[0]).Window);
        var right = Assert.IsType<Group>(root.Children[1]);
        Assert.Equal(Axis.Column, right.Axis);
        Assert.Equal([A, C], right.Children.Select(n => ((Leaf)n).Window!.Value));
        Assert.Equal([D], space.Floating);
        Assert.True(space.TilingEnabled);
    }

    [Fact]
    public void Tiling_off_and_on_brings_a_maximized_window_back_into_the_new_tree_only_when_it_unmaximizes()
    {
        var space = Tiled(A, B);
        space.Maximize(B);
        Assert.Equal([A], space.Tree.Windows);

        space.SetTiling(false, Area, _ => false);
        space.SetTiling(true, Area, _ => false);

        Assert.Equal([A], space.Tree.Windows);
        Assert.True(space.IsMaximized(B));

        space.Unmaximize(B, Area);

        Assert.Equal([A, B], space.Tree.Windows);
        Assert.Empty(space.Floating);
    }

    [Fact]
    public void A_minimized_maximized_window_returns_to_its_slot_only_after_both_states_end()
    {
        var space = Tiled(A, B, C);

        space.Maximize(B);
        space.Minimize(B);
        space.Unminimize(B, Area);
        Assert.Null(space.Tree.LeafOf(B));
        Assert.Equal([A, C], space.Tree.Windows);

        space.Unmaximize(B, Area);

        var column = Assert.IsType<Group>(space.Tree.ParentOf(space.Tree.LeafOf(B)!));
        Assert.Equal(Axis.Column, column.Axis);
        Assert.Equal([A, B, C], space.Tree.Windows);
        Assert.Empty(space.Restore);
    }
}
