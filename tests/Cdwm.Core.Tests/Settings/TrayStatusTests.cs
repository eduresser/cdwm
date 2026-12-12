using Cdwm.Core.Settings;

namespace Cdwm.Core.Tests.Settings;

public class TrayStatusTests
{
    [Fact]
    public void Tiling_off_with_both_degradations_lists_each_on_its_own_line()
    {
        var status = TrayStatus.Compute(
            tilingOn: false,
            TrayDegradations.WorkspacesUnavailable | TrayDegradations.NotElevated);

        Assert.Equal(TrayGlyph.TilingOff, status.Glyph);
        Assert.Equal(
            "CosmicDWM — tiling off\n"
            + "Not elevated: administrator windows are not managed\n"
            + "Workspaces unavailable on this Windows build",
            status.Tooltip);
    }

    [Fact]
    public void Tiling_on_without_degradation_is_the_bare_title()
    {
        var status = TrayStatus.Compute(tilingOn: true, TrayDegradations.None);

        Assert.Equal(TrayGlyph.TilingOn, status.Glyph);
        Assert.Equal("CosmicDWM — tiling on", status.Tooltip);
    }

    [Fact]
    public void Longest_tooltip_fits_the_shell_tooltip_buffer()
    {
        var status = TrayStatus.Compute(
            tilingOn: false,
            TrayDegradations.WorkspacesUnavailable | TrayDegradations.NotElevated);

        Assert.True(status.Tooltip.Length < 128, $"length {status.Tooltip.Length}");
    }
}
