using System.Text;
using System.Text.Json.Nodes;
using Cdwm.Core.Geometry;
using Cdwm.Core.Input;
using Cdwm.Core.Settings;
using CoreSettings = Cdwm.Core.Settings.Settings;

namespace Cdwm.Core.Tests.Settings;

public sealed class SettingsStoreTests : IDisposable
{
    private static readonly Guid DesktopA = Guid.Parse("5f1c2a9e-0000-4000-8000-00000000000a");
    private static readonly Guid DesktopB = Guid.Parse("5f1c2a9e-0000-4000-8000-00000000000b");
    private const string Monitor = @"\\?\DISPLAY#DEL40F7#5&1a2b3c4d&0&UID4353";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "cdwm-settings-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> _log = [];

    private string SettingsPath => Path.Combine(_dir, "CosmicDWM", "settings.json");

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    private SettingsStore NewStore() => new(SettingsPath, PhysicalFileSystem.Instance, _log.Add);

    private void WriteFile(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, content);
    }

    private JsonObject ReadFile() => (JsonObject)JsonNode.Parse(File.ReadAllText(SettingsPath))!;

    [Fact]
    public void Missing_file_loads_defaults()
    {
        var settings = NewStore().Load();

        Assert.Equal(WorkspaceBehavior.Tiled, settings.NewWorkspaceBehavior);
        Assert.True(settings.ActiveHint);
        Assert.Null(settings.HintColor);
        Assert.Equal(8, settings.GapInner);
        Assert.Equal(0, settings.GapOuter);
        Assert.True(settings.TabBar);
        Assert.Equal(28, settings.TabBarHeight);
        Assert.True(settings.DropPreview);
        Assert.Equal(LaunchOverrides.None, settings.Launch);
        Assert.Empty(settings.SpaceTiling);
        Assert.False(File.Exists(SettingsPath));
    }

    [Fact]
    public void Corrupt_file_is_kept_aside_byte_for_byte_and_the_next_save_writes_valid_json()
    {
        var garbage = new byte[] { 0x7B, 0x22, 0x67, 0x61, 0x70, 0xFF, 0x00, 0x2C, 0x0A, 0x7D, 0x7D };
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllBytes(SettingsPath, garbage);
        File.WriteAllText(SettingsPath + ".bad", "older backup");
        var store = NewStore();

        var settings = store.Load();

        Assert.Equal(8, settings.GapInner);
        Assert.Equal(garbage, File.ReadAllBytes(SettingsPath + ".bad"));
        Assert.Equal(garbage, File.ReadAllBytes(SettingsPath));
        Assert.Single(_log);

        store.Save(SettingsRules.WithGapOuter(settings, 10), []);

        var saved = ReadFile();
        Assert.Equal(10, (int)saved["gapOuter"]!);
        Assert.Equal("Tiled", (string)saved["newWorkspaceBehavior"]!);
        Assert.Equal(garbage, File.ReadAllBytes(SettingsPath + ".bad"));
        Assert.False(File.Exists(SettingsPath + ".tmp"));
    }

    [Fact]
    public void Json_array_root_counts_as_corrupt()
    {
        WriteFile("[1, 2]");

        var settings = NewStore().Load();

        Assert.Equal(CoreSettings.Defaults.GapInner, settings.GapInner);
        Assert.Equal("[1, 2]", File.ReadAllText(SettingsPath + ".bad"));
    }

    [Fact]
    public void Out_of_range_values_are_clamped_on_load()
    {
        WriteFile("""
            {
              "newWorkspaceBehavior": "Sideways",
              "gapInner": 600,
              "gapOuter": -3,
              "hintColor": "blue",
              "tabBarHeight": 3
            }
            """);

        var settings = NewStore().Load();

        Assert.Equal(500, settings.GapInner);
        Assert.Equal(0, settings.GapOuter);
        Assert.Null(settings.HintColor);
        Assert.Equal(WorkspaceBehavior.Tiled, settings.NewWorkspaceBehavior);
        Assert.Equal(20, settings.TabBarHeight);
    }

    [Fact]
    public void Wrong_types_fall_back_per_key_and_valid_values_are_read()
    {
        WriteFile("""
            {
              "newWorkspaceBehavior": "floating",
              "activeHint": "no",
              "hintColor": "#1a2B3c",
              "gapInner": 3,
              "tabBar": false,
              "launch": { "terminal": "  ", "browser": 7, "files": "\"C:\\Tools\\fm.exe\" --home" },
              "spaces": "none"
            }
            """);

        var settings = NewStore().Load();

        Assert.Equal(WorkspaceBehavior.Floating, settings.NewWorkspaceBehavior);
        Assert.True(settings.ActiveHint);
        Assert.Equal(0xFF1A2B3Cu, settings.HintColor);
        Assert.Equal(3, settings.GapInner);
        Assert.False(settings.TabBar);
        Assert.Equal(new LaunchOverrides(null, null, "\"C:\\Tools\\fm.exe\" --home"), settings.Launch);
        Assert.Empty(settings.SpaceTiling);
    }

    [Fact]
    public void Unknown_keys_survive_a_save_but_the_retired_ring_size_is_dropped()
    {
        WriteFile("""
            {
              "futureOption": 5,
              "hintRadius": 12,
              "hintThickness": 4,
              "gapInner": 8,
              "launch": { "terminal": "wt.exe", "shell": "pwsh" }
            }
            """);
        var store = NewStore();
        var settings = store.Load();

        store.Save(SettingsRules.WithGapInner(settings, 12), []);

        var saved = ReadFile();
        Assert.Equal(5, (int)saved["futureOption"]!);
        Assert.False(saved.ContainsKey("hintRadius"));
        Assert.False(saved.ContainsKey("hintThickness"));
        Assert.Equal(12, (int)saved["gapInner"]!);
        Assert.Equal("pwsh", (string)saved["launch"]!["shell"]!);
        Assert.Equal("wt.exe", (string)saved["launch"]!["terminal"]!);

        var reloaded = NewStore().Load();
        Assert.Equal(12, reloaded.GapInner);
        Assert.Equal("wt.exe", reloaded.Launch.Terminal);
    }

    [Fact]
    public void The_open_animation_experiment_is_off_by_default_read_from_the_file_and_never_written()
    {
        var store = NewStore();
        store.Save(store.Load(), []);
        Assert.False(ReadFile().ContainsKey("disableOpenAnimation"));
        Assert.False(NewStore().Load().DisableOpenAnimation);

        WriteFile("""{ "disableOpenAnimation": true }""");
        var opted = NewStore();
        var settings = opted.Load();
        Assert.True(settings.DisableOpenAnimation);

        opted.Save(SettingsRules.WithGapInner(settings, 12), []);
        Assert.True((bool)ReadFile()["disableOpenAnimation"]!);
        Assert.True(NewStore().Load().DisableOpenAnimation);
    }

    [Fact]
    public void Save_drops_default_flags_and_flags_of_closed_desktops()
    {
        var keyA = new SpaceKey(DesktopA, Monitor);
        var keyAOther = new SpaceKey(DesktopA, "DISPLAY2");
        var keyB = new SpaceKey(DesktopB, Monitor);
        var settings = CoreSettings.Defaults;
        settings = SettingsRules.WithSpaceTiling(settings, keyA, true);
        settings = SettingsRules.WithSpaceTiling(settings, keyB, false);
        settings = SettingsRules.WithSpaceTiling(settings, keyAOther, false);
        var store = NewStore();
        store.Load();

        store.Save(settings, [DesktopA]);

        var spaces = (JsonObject)ReadFile()["spaces"]!;
        Assert.Equal([keyAOther.ToSettingsKey()], spaces.Select(e => e.Key));
        Assert.False((bool)spaces[keyAOther.ToSettingsKey()]!["tiling"]!);

        var reloaded = NewStore().Load();
        Assert.False(reloaded.TilingFor(keyAOther));
        Assert.True(reloaded.TilingFor(keyA));
        Assert.True(reloaded.TilingFor(keyB));
    }

    [Fact]
    public void Failed_save_keeps_the_previous_file_and_does_not_throw()
    {
        WriteFile("""{ "gapInner": 20 }""");
        Directory.CreateDirectory(SettingsPath + ".tmp");
        var store = NewStore();
        var settings = store.Load();

        store.Save(SettingsRules.WithGapInner(settings, 40), []);

        Assert.Equal("""{ "gapInner": 20 }""", File.ReadAllText(SettingsPath));
        Assert.Contains(_log, line => line.Contains("cannot save", StringComparison.Ordinal));
    }

    [Fact]
    public void Saved_file_is_indented_utf8_without_bom_and_keeps_monitor_ids_readable()
    {
        var store = NewStore();
        var settings = SettingsRules.WithSpaceTiling(store.Load(), new SpaceKey(DesktopA, Monitor), false);

        store.Save(settings, [DesktopA]);

        var bytes = File.ReadAllBytes(SettingsPath);
        Assert.NotEqual(0xEF, bytes[0]);
        var text = Encoding.UTF8.GetString(bytes);
        Assert.Contains("\n  \"hintColor\": null,", text.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.Contains("DEL40F7#5&1a2b3c4d&0&UID4353", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_animation_keys_load_as_on_with_350_ms()
    {
        WriteFile("""{ "gapInner": 8 }""");

        var settings = NewStore().Load();

        Assert.True(settings.Animations);
        Assert.Equal(350, settings.AnimationDuration);
        Assert.True(settings.AnimationsOn);
    }

    [Fact]
    public void Animations_false_turns_animations_off()
    {
        WriteFile("""{ "animations": false, "animationDuration": 200 }""");

        var settings = NewStore().Load();

        Assert.False(settings.Animations);
        Assert.Equal(200, settings.AnimationDuration);
        Assert.False(settings.AnimationsOn);
    }

    [Theory]
    [InlineData(5000, 1000, true)]
    [InlineData(-3, 0, false)]
    [InlineData(0, 0, false)]
    public void Animation_duration_is_clamped_and_zero_means_off(int written, int expected, bool on)
    {
        WriteFile($$"""{ "animationDuration": {{written}} }""");

        var settings = NewStore().Load();

        Assert.Equal(expected, settings.AnimationDuration);
        Assert.Equal(on, settings.AnimationsOn);
    }

    [Fact]
    public void Animation_keys_are_written_back_on_save()
    {
        var store = NewStore();
        var settings = store.Load() with { Animations = false, AnimationDuration = 120 };

        store.Save(settings, []);

        var saved = ReadFile();
        Assert.False((bool)saved["animations"]!);
        Assert.Equal(120, (int)saved["animationDuration"]!);

        var reloaded = NewStore().Load();
        Assert.False(reloaded.Animations);
        Assert.Equal(120, reloaded.AnimationDuration);
    }

    [Fact]
    public void Taskbar_all_workspaces_defaults_on_reads_false_and_is_written_back()
    {
        WriteFile("""{ "gapInner": 8 }""");
        Assert.True(NewStore().Load().TaskbarAllWorkspaces);

        WriteFile("""{ "taskbarAllWorkspaces": false }""");
        var store = NewStore();
        var settings = store.Load();
        Assert.False(settings.TaskbarAllWorkspaces);

        store.Save(settings with { GapInner = 4 }, []);

        Assert.False((bool)ReadFile()["taskbarAllWorkspaces"]!);
    }
}
