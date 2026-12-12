namespace Cdwm.Core.Settings;

public enum TrayGlyph
{
    TilingOn,
    TilingOff,
}

[Flags]
public enum TrayDegradations
{
    None = 0,
    NotElevated = 1,
    WorkspacesUnavailable = 2,
}

public readonly record struct TrayStatus(TrayGlyph Glyph, string Tooltip)
{
    public const string TilingOnText = "CosmicDWM — tiling on";
    public const string TilingOffText = "CosmicDWM — tiling off";
    public const string NotElevatedText = "Not elevated: administrator windows are not managed";
    public const string WorkspacesUnavailableText = "Workspaces unavailable on this Windows build";

    public static TrayStatus Compute(bool tilingOn, TrayDegradations flags)
    {
        var lines = new List<string>(3) { tilingOn ? TilingOnText : TilingOffText };
        if (flags.HasFlag(TrayDegradations.NotElevated))
            lines.Add(NotElevatedText);
        if (flags.HasFlag(TrayDegradations.WorkspacesUnavailable))
            lines.Add(WorkspacesUnavailableText);

        return new TrayStatus(tilingOn ? TrayGlyph.TilingOn : TrayGlyph.TilingOff, string.Join('\n', lines));
    }
}
