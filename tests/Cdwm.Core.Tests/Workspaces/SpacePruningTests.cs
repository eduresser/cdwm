using Cdwm.Core.Geometry;
using Cdwm.Core.Workspaces;

namespace Cdwm.Core.Tests.Workspaces;

public class SpacePruningTests
{
    private static readonly Guid DesktopA = Guid.Parse("a1b2c3d4-0000-4000-8000-000000000001");
    private static readonly Guid DesktopB = Guid.Parse("a1b2c3d4-0000-4000-8000-000000000002");
    private static readonly Guid ClosedDesktop = Guid.Parse("a1b2c3d4-0000-4000-8000-000000000003");
    private const string Monitor = @"\\?\DISPLAY#DEL40F7#5&1a2b3c4d&0&UID4353#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}";

    [Fact]
    public void Flags_of_closed_desktops_are_dropped_and_kept_keys_read_back()
    {
        var keyA = new SpaceKey(DesktopA, Monitor).ToSettingsKey();
        var keyB = new SpaceKey(DesktopB, "DISPLAY2").ToSettingsKey();
        var keyClosed = new SpaceKey(ClosedDesktop, Monitor).ToSettingsKey();
        var saved = new Dictionary<string, bool> { [keyA] = false, [keyB] = true, [keyClosed] = false };

        var pruned = SpacePruning.Prune(saved, new HashSet<Guid> { DesktopA, DesktopB });

        Assert.Equal(new[] { keyA, keyB }, pruned.Keys.Order(StringComparer.Ordinal));
        Assert.False(pruned[keyA]);
        Assert.True(pruned[keyB]);

        Assert.True(SpaceKey.TryParse(keyA, out var readA));
        Assert.Equal(new SpaceKey(DesktopA, Monitor), readA);
        Assert.True(SpaceKey.TryParse(keyB, out var readB));
        Assert.Equal(new SpaceKey(DesktopB, "DISPLAY2"), readB);
    }

    [Fact]
    public void Settings_key_uses_the_hyphenated_guid_then_the_monitor()
    {
        Assert.Equal("a1b2c3d4-0000-4000-8000-000000000002|DISPLAY2", new SpaceKey(DesktopB, "DISPLAY2").ToSettingsKey());
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-guid|DISPLAY1")]
    [InlineData("a1b2c3d4-0000-4000-8000-000000000001")]
    [InlineData("a1b2c3d4-0000-4000-8000-000000000001|")]
    [InlineData("{a1b2c3d4-0000-4000-8000-000000000001}|DISPLAY1")]
    public void Malformed_saved_keys_are_dropped(string key)
    {
        Assert.False(SpaceKey.TryParse(key, out _));

        var pruned = SpacePruning.Prune(new Dictionary<string, int> { [key] = 1 }, new HashSet<Guid> { DesktopA });

        Assert.Empty(pruned);
    }
}
