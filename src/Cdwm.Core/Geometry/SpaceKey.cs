namespace Cdwm.Core.Geometry;

public readonly record struct SpaceKey(Guid DesktopId, string MonitorId)
{
    private const char Separator = '|';

    public string ToSettingsKey() => $"{DesktopId:D}{Separator}{MonitorId}";

    public static bool TryParse(string? key, out SpaceKey k)
    {
        k = default;
        if (string.IsNullOrEmpty(key))
            return false;

        var split = key.IndexOf(Separator);
        if (split < 0 || split == key.Length - 1)
            return false;

        if (!Guid.TryParseExact(key.AsSpan(0, split), "D", out var desktop))
            return false;

        k = new SpaceKey(desktop, key[(split + 1)..]);
        return true;
    }
}
