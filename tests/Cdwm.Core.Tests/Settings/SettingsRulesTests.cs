using Cdwm.Core.Settings;
using CoreSettings = Cdwm.Core.Settings.Settings;

namespace Cdwm.Core.Tests.Settings;

public class SettingsRulesTests
{
    [Fact]
    public void Raising_the_thickness_widens_the_gap_only_while_the_hint_is_on()
    {
        var hintOn = CoreSettings.Defaults with { ActiveHint = true, GapInner = 8 };
        var hintOff = CoreSettings.Defaults with { ActiveHint = false, GapInner = 8 };

        var thicker = SettingsRules.WithThickness(hintOn, 12);
        Assert.Equal(12, thicker.HintThickness);
        Assert.Equal(12, thicker.GapInner);

        var thickerWithoutHint = SettingsRules.WithThickness(hintOff, 12);
        Assert.Equal(12, thickerWithoutHint.HintThickness);
        Assert.Equal(8, thickerWithoutHint.GapInner);
    }

    [Fact]
    public void Gap_never_drops_below_the_thickness_while_the_hint_is_on()
    {
        var thick = SettingsRules.WithThickness(CoreSettings.Defaults, 12);

        var thinner = SettingsRules.WithThickness(thick, 4);
        Assert.Equal(4, thinner.HintThickness);
        Assert.Equal(12, thinner.GapInner);

        Assert.Equal(4, SettingsRules.WithGapInner(thinner, 1).GapInner);

        var hintOff = SettingsRules.WithActiveHint(thinner, false);
        Assert.Equal(1, SettingsRules.WithGapInner(hintOff, 1).GapInner);

        var hintBackOn = SettingsRules.WithActiveHint(SettingsRules.WithGapInner(hintOff, 1), true);
        Assert.Equal(4, hintBackOn.GapInner);
    }
}
