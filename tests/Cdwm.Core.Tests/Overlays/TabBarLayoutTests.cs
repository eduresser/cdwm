using Cdwm.Core.Geometry;
using Cdwm.Core.Overlays;

namespace Cdwm.Core.Tests.Overlays;

public class TabBarLayoutTests
{
    [Fact]
    public void Bar_takes_the_top_strip_and_tabs_split_the_rest_after_the_icon_area()
    {
        var slot = new Rect(0, 0, 600, 400);

        var plan = TabBarLayout.Plan(slot, memberCount: 3, activeIndex: 1, enabled: true, height: 28, scale: 1.0);

        Assert.Equal(new Rect(0, 0, 600, 28), plan.Bar);
        Assert.Equal(new Rect(0, 28, 600, 372), plan.MemberRect);
        Assert.Equal(plan.MemberRect, TabBarLayout.MemberRect(slot, true, 28, 1.0));
        Assert.Equal(new Rect(0, 0, 64, 28), plan.IconArea);
        Assert.False(plan.Scrollable);
        Assert.Equal(0, plan.ScrollOffset);
        Assert.Equal([new Rect(64, 0, 179, 28), new Rect(243, 0, 179, 28), new Rect(422, 0, 178, 28)],
            plan.Tabs.Select(t => t.Rect));
        Assert.Equal([false, true, false], plan.Tabs.Select(t => t.ShowsClose));
    }

    [Fact]
    public void Narrow_slot_gives_the_active_tab_its_minimum_and_shares_the_rest()
    {
        var plan = TabBarLayout.Plan(new Rect(0, 0, 400, 300), 5, 0, true, 28, 1.0);

        Assert.Equal(50, plan.IconArea.Width);
        Assert.False(plan.Scrollable);
        Assert.Equal([140, 53, 53, 52, 52], plan.Tabs.Select(t => t.Rect.Width));
        Assert.Equal(400, plan.Tabs[^1].Rect.Right);
    }

    [Fact]
    public void Too_many_tabs_keep_minimums_and_scroll_the_active_tab_into_view()
    {
        var slot = new Rect(100, 50, 400, 300);

        var plan = TabBarLayout.Plan(slot, 12, 11, true, 28, 1.0);

        Assert.True(plan.Scrollable);
        Assert.Equal([.. Enumerable.Repeat(38, 11), 140], plan.Tabs.Select(t => t.Rect.Width));
        Assert.Equal(558, plan.ContentWidth);
        Assert.Equal(new Rect(150, 50, 350, 28), plan.Strip);
        Assert.Equal(558 - 350, plan.ScrollOffset);
        Assert.Equal(plan.Strip.Right, plan.Tabs[11].Rect.Right);
        Assert.True(plan.Tabs[11].ShowsClose);

        var back = TabBarLayout.Plan(slot, 12, 2, true, 28, 1.0, scrollOffset: plan.ScrollOffset);
        Assert.Equal(76, back.ScrollOffset);
        Assert.Equal(plan.Strip.X, back.Tabs[2].Rect.X);

        var stays = TabBarLayout.Plan(slot, 12, 5, true, 28, 1.0, scrollOffset: 100);
        Assert.Equal(100, stays.ScrollOffset);
    }

    [Fact]
    public void Switched_off_plans_no_bar_and_members_use_the_whole_slot()
    {
        var slot = new Rect(10, 20, 400, 300);

        var plan = TabBarLayout.Plan(slot, 12, 3, enabled: false, height: 28, scale: 1.0);

        Assert.False(plan.IsShown);
        Assert.Null(plan.Bar);
        Assert.Equal(slot, plan.MemberRect);
        Assert.Empty(plan.Tabs);
        Assert.Equal(slot, TabBarLayout.MemberRect(slot, false, 28, 1.0));
    }

    [Fact]
    public void High_dpi_scales_height_minimums_and_close_button_threshold()
    {
        var plan = TabBarLayout.Plan(new Rect(0, 0, 1200, 800), 3, 0, true, 28, 1.5);

        Assert.Equal(42, plan.Bar!.Value.Height);
        Assert.Equal(new Rect(0, 42, 1200, 758), plan.MemberRect);
        Assert.Equal(96, plan.IconArea.Width);
        Assert.Equal([368, 368, 368], plan.Tabs.Select(t => t.Rect.Width));

        var cramped = TabBarLayout.Plan(new Rect(0, 0, 200, 800), 1, 0, true, 28, 1.5);
        Assert.Equal(210, cramped.Tabs[0].Rect.Width);
        Assert.True(cramped.Scrollable);
        Assert.Equal(0, cramped.ScrollOffset);
        Assert.True(cramped.Tabs[0].ShowsClose);
    }
}
