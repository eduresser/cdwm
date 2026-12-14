using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cdwm.Core.Geometry;
using Cdwm.Core.Input;
using Cdwm.Core.Workspaces;

namespace Cdwm.Core.Settings;

public sealed class SettingsStore
{
    private static readonly JsonDocumentOptions ReadOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly string _path;
    private readonly IFileSystem _fs;
    private readonly Action<string> _log;
    private JsonObject _document = new();

    public SettingsStore(string path, IFileSystem fs, Action<string>? log = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(fs);
        _path = path;
        _fs = fs;
        _log = log ?? (_ => { });
    }

    public string FilePath => _path;

    public string BackupPath => _path + ".bad";

    private string TempPath => _path + ".tmp";

    public Settings Load()
    {
        _document = new JsonObject();

        byte[]? bytes;
        try
        {
            bytes = _fs.ReadAllBytes(_path);
        }
        catch (Exception ex)
        {
            _log($"settings: cannot read {_path} ({ex.GetType().Name}: {ex.Message}); using defaults");
            return Settings.Defaults;
        }

        if (bytes is null)
            return Settings.Defaults;

        if (!TryParseObject(bytes, out var root, out var error))
        {
            KeepCorruptCopy(error);
            return Settings.Defaults;
        }

        _document = root;
        return SettingsRules.Normalize(Read(root));
    }

    public void Save(Settings settings, IReadOnlyCollection<Guid> existingDesktops)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(existingDesktops);

        try
        {
            var document = (JsonObject)_document.DeepClone();
            Write(document, SettingsRules.Normalize(settings), existingDesktops.ToHashSet());

            var bytes = System.Text.Encoding.UTF8.GetBytes(document.ToJsonString(WriteOptions));
            _fs.WriteAllBytes(TempPath, bytes);
            _fs.Replace(TempPath, _path);
            _document = document;
        }
        catch (Exception ex)
        {
            _log($"settings: cannot save {_path} ({ex.GetType().Name}: {ex.Message}); previous file kept");
        }
    }

    private static bool TryParseObject(byte[] bytes, out JsonObject root, out string error)
    {
        root = new JsonObject();
        ReadOnlySpan<byte> span = bytes;
        if (span.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
            span = span[3..];

        try
        {
            if (JsonNode.Parse(span, documentOptions: ReadOptions) is JsonObject obj)
            {
                root = obj;
                error = "";
                return true;
            }

            error = "root is not an object";
            return false;
        }
        catch (JsonException ex)
        {
            // The exception message quotes file content, so only the position is reported.
            error = $"invalid JSON at line {ex.LineNumber + 1}, byte {ex.BytePositionInLine + 1}";
            return false;
        }
    }

    private void KeepCorruptCopy(string error)
    {
        try
        {
            _fs.Copy(_path, BackupPath);
            _log($"settings: {_path} is corrupt ({error}); kept as {BackupPath}, using defaults");
        }
        catch (Exception ex)
        {
            _log($"settings: {_path} is corrupt ({error}); backup failed ({ex.GetType().Name}: {ex.Message}), using defaults");
        }
    }

    private static Settings Read(JsonObject root)
    {
        var d = Settings.Defaults;
        return new Settings(
            ReadBehavior(root["newWorkspaceBehavior"]),
            ReadBool(root["activeHint"], d.ActiveHint),
            ReadColor(root["hintColor"]),
            ReadInt(root["gapInner"], d.GapInner),
            ReadInt(root["gapOuter"], d.GapOuter),
            ReadBool(root["tabBar"], d.TabBar),
            ReadInt(root["tabBarHeight"], d.TabBarHeight),
            ReadBool(root["dropPreview"], d.DropPreview),
            ReadBool(root["animations"], d.Animations),
            ReadInt(root["animationDuration"], d.AnimationDuration),
            ReadBool(root["taskbarAllWorkspaces"], d.TaskbarAllWorkspaces),
            ReadLaunch(root["launch"]),
            ReadSpaces(root["spaces"]),
            ReadBool(root["disableOpenAnimation"], d.DisableOpenAnimation));
    }

    private static WorkspaceBehavior ReadBehavior(JsonNode? node) =>
        string.Equals(ReadString(node), nameof(WorkspaceBehavior.Floating), StringComparison.OrdinalIgnoreCase)
            ? WorkspaceBehavior.Floating
            : WorkspaceBehavior.Tiled;

    private static bool ReadBool(JsonNode? node, bool fallback) =>
        node is JsonValue value && value.GetValueKind() is JsonValueKind.True or JsonValueKind.False
            ? value.GetValue<bool>()
            : fallback;

    // Out-of-range numbers are clamped later, so huge values are saturated here instead of rejected.
    private static int ReadInt(JsonNode? node, int fallback)
    {
        if (node is not JsonValue value || value.GetValueKind() != JsonValueKind.Number)
            return fallback;

        var number = value.GetValue<double>();
        return (int)Math.Round(Math.Clamp(number, int.MinValue, int.MaxValue), MidpointRounding.AwayFromZero);
    }

    private static string? ReadString(JsonNode? node) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : null;

    private static uint? ReadColor(JsonNode? node) =>
        HintColorMath.TryParseHex(ReadString(node), out var argb) ? argb : null;

    private static LaunchOverrides ReadLaunch(JsonNode? node)
    {
        if (node is not JsonObject launch)
            return LaunchOverrides.None;

        return new LaunchOverrides(
            ReadCommand(launch["terminal"]),
            ReadCommand(launch["browser"]),
            ReadCommand(launch["files"]));
    }

    private static string? ReadCommand(JsonNode? node) =>
        ReadString(node) is { } text && !string.IsNullOrWhiteSpace(text) ? text : null;

    private static Dictionary<string, bool> ReadSpaces(JsonNode? node)
    {
        var spaces = new Dictionary<string, bool>(StringComparer.Ordinal);
        if (node is not JsonObject entries)
            return spaces;

        foreach (var (key, entry) in entries)
        {
            if (!SpaceKey.TryParse(key, out _) || entry is not JsonObject flags)
                continue;
            if (flags["tiling"] is JsonValue value && value.GetValueKind() is JsonValueKind.True or JsonValueKind.False)
                spaces[key] = value.GetValue<bool>();
        }

        return spaces;
    }

    private static void Write(JsonObject root, Settings settings, IReadOnlySet<Guid> existingDesktops)
    {
        root["newWorkspaceBehavior"] = settings.NewWorkspaceBehavior.ToString();
        root["activeHint"] = settings.ActiveHint;
        // The hint is Windows' own window border now; the ring's size left by an older version is dropped.
        root.Remove("hintThickness");
        root.Remove("hintRadius");
        root["hintColor"] = settings.HintColor is { } color ? HintColorMath.ToHex(color) : null;
        root["gapInner"] = settings.GapInner;
        root["gapOuter"] = settings.GapOuter;
        root["tabBar"] = settings.TabBar;
        root["tabBarHeight"] = settings.TabBarHeight;
        root["dropPreview"] = settings.DropPreview;
        root["animations"] = settings.Animations;
        root["animationDuration"] = settings.AnimationDuration;
        root["taskbarAllWorkspaces"] = settings.TaskbarAllWorkspaces;
        root["launch"] = WriteLaunch(root["launch"] as JsonObject, settings.Launch);
        root["spaces"] = WriteSpaces(settings, existingDesktops);
    }

    private static JsonObject WriteLaunch(JsonObject? existing, LaunchOverrides launch)
    {
        var node = existing is null ? new JsonObject() : (JsonObject)existing.DeepClone();
        node["terminal"] = launch.Terminal;
        node["browser"] = launch.Browser;
        node["files"] = launch.Files;
        return node;
    }

    private static JsonObject WriteSpaces(Settings settings, IReadOnlySet<Guid> existingDesktops)
    {
        var node = new JsonObject();
        var differing = settings.SpaceTiling
            .Where(entry => entry.Value != settings.DefaultTiling)
            .ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);

        foreach (var (key, tiling) in SpacePruning.Prune(differing, existingDesktops))
            node[key] = new JsonObject { ["tiling"] = tiling };

        return node;
    }
}
