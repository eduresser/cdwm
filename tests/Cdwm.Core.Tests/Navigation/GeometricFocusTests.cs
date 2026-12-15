using Cdwm.Core.Geometry;
using Cdwm.Core.Tiling.Navigation;

namespace Cdwm.Core.Tests.Navigation;

public class GeometricFocusTests
{
    private static readonly WindowId A = new(1);
    private static readonly WindowId B = new(2);
    private static readonly WindowId C = new(3);
    private static readonly WindowId D = new(4);

    [Fact]
    public void Focus_right_picks_the_window_whose_left_edge_midpoint_is_nearest()
    {
        (WindowId, Rect)[] candidates =
        [
            (C, new Rect(1000, 0, 600, 1000)),
            (A, new Rect(0, 0, 600, 1000)),
            (B, new Rect(650, 0, 300, 1000)),
        ];

        Assert.Equal(B, GeometricFocus.Next(A, Direction.Right, candidates));
    }

    [Fact]
    public void Equal_distances_go_to_the_most_recently_focused_candidate()
    {
        (WindowId, Rect)[] candidates =
        [
            (C, new Rect(0, 600, 500, 400)),
            (A, new Rect(600, 0, 600, 1000)),
            (B, new Rect(0, 0, 500, 400)),
        ];

        Assert.Equal(C, GeometricFocus.Next(A, Direction.Left, candidates));
    }

    [Fact]
    public void The_rightmost_window_has_no_neighbour_to_the_right()
    {
        (WindowId, Rect)[] candidates =
        [
            (B, new Rect(0, 0, 960, 540)),
            (C, new Rect(0, 540, 960, 540)),
            (A, new Rect(960, 0, 960, 1080)),
        ];

        Assert.Null(GeometricFocus.Next(A, Direction.Right, candidates));
        Assert.Null(GeometricFocus.Next(A, Direction.Up, candidates));
        Assert.Equal(B, GeometricFocus.Next(A, Direction.Left, candidates));
    }

    [Fact]
    public void Floating_windows_are_chosen_like_tiled_ones()
    {
        var windows = new[]
        {
            new FocusWindow(A, new Rect(0, 0, 500, 1080), Tiled: true),
            new FocusWindow(B, new Rect(600, 200, 300, 400), Tiled: false),
            new FocusWindow(C, new Rect(700, 200, 300, 400), Tiled: false, Minimized: true),
        };

        Assert.Equal(B, GeometricFocus.Next(A, Direction.Right, GeometricFocus.Candidates(windows)));
        Assert.Equal(A, GeometricFocus.Next(B, Direction.Left, GeometricFocus.Candidates(windows)));
    }

    [Fact]
    public void Minimized_maximized_and_hidden_windows_are_never_chosen()
    {
        var hidden = new[]
        {
            new FocusWindow(A, new Rect(0, 0, 500, 1080), Tiled: true),
            new FocusWindow(B, new Rect(600, 0, 300, 1080), Tiled: true, Minimized: true),
            new FocusWindow(C, new Rect(620, 0, 300, 1080), Tiled: true, Maximized: true),
            new FocusWindow(new WindowId(6), new Rect(660, 0, 300, 1080), Tiled: true, ActiveInStack: false),
            new FocusWindow(new WindowId(7), new Rect(680, 0, 300, 1080), Tiled: true, OnCurrentDesktop: false),
        };
        var withTiled = hidden.Append(new FocusWindow(D, new Rect(1400, 0, 520, 1080), Tiled: true));

        Assert.Null(GeometricFocus.Next(A, Direction.Right, GeometricFocus.Candidates(hidden)));
        Assert.Equal(D, GeometricFocus.Next(A, Direction.Right, GeometricFocus.Candidates(withTiled)));
    }

    [Fact]
    public void A_floating_or_group_origin_ranks_tiled_candidates_from_its_own_rect()
    {
        (WindowId, Rect)[] candidates =
        [
            (B, new Rect(0, 0, 960, 1080)),
            (C, new Rect(960, 0, 960, 1080)),
        ];

        Assert.Equal(C, GeometricFocus.Next(new Rect(700, 300, 400, 300), Direction.Right, candidates));
        Assert.Null(GeometricFocus.Next(A, Direction.Right, candidates));
    }
}

public class MonitorNavigatorTests
{
    private static readonly (string, Rect)[] Monitors =
    [
        ("left", new Rect(-1920, 0, 1920, 1080)),
        ("centre", new Rect(0, 0, 1920, 1080)),
        ("right", new Rect(1920, 0, 2560, 1440)),
        ("above", new Rect(0, -1080, 1920, 1080)),
    ];

    private static readonly Rect Centre = new(0, 0, 1920, 1080);

    [Fact]
    public void The_monitor_fully_on_that_side_is_chosen_and_an_empty_side_yields_nothing()
    {
        Assert.Equal("above", MonitorNavigator.Next(Centre, Direction.Up, Monitors));
        Assert.Equal("left", MonitorNavigator.Next(Centre, Direction.Left, Monitors));
        Assert.Equal("right", MonitorNavigator.Next(Centre, Direction.Right, Monitors));
        Assert.Null(MonitorNavigator.Next(Centre, Direction.Down, Monitors));
    }

    [Fact]
    public void The_nearest_centre_wins_among_monitors_on_the_same_side()
    {
        (string, Rect)[] monitors =
        [
            ("far", new Rect(3840, 0, 1920, 1080)),
            ("near", new Rect(1920, 0, 1920, 1080)),
        ];

        Assert.Equal("near", MonitorNavigator.Next(Centre, Direction.Right, monitors));
    }
}
