namespace Cdwm.Core.Input;

public enum LaunchKind
{
    Terminal,
    Browser,
    Files,
    TaskView,
}

public sealed record LaunchOverrides(string? Terminal, string? Browser, string? Files)
{
    public static LaunchOverrides None { get; } = new(null, null, null);

    public string? For(LaunchKind kind) => kind switch
    {
        LaunchKind.Terminal => Terminal,
        LaunchKind.Browser => Browser,
        LaunchKind.Files => Files,
        _ => null,
    };
}

public readonly record struct LaunchCommand(string FileName, string Arguments);

public interface ILaunchEnvironment
{
    string? WindowsTerminalPath { get; }
    string? HttpHandlerPath { get; }
    string UserProfilePath { get; }
}

public static class LaunchResolver
{
    public const string PowerShell = "powershell.exe";
    public const string Explorer = "explorer.exe";
    public const string BrowserFallbackUrl = "https://";
    public const string TaskViewArguments = "shell:::{3080F90E-D7AD-11D9-BD98-0000947B0257}";

    public static LaunchCommand Resolve(LaunchKind kind, LaunchOverrides overrides, ILaunchEnvironment env)
    {
        ArgumentNullException.ThrowIfNull(overrides);
        ArgumentNullException.ThrowIfNull(env);

        var custom = overrides.For(kind);
        if (!string.IsNullOrWhiteSpace(custom) && TryParse(custom, out var parsed))
            return parsed;

        return kind switch
        {
            LaunchKind.Terminal => new LaunchCommand(NonBlankOr(env.WindowsTerminalPath, PowerShell), ""),
            LaunchKind.Browser => new LaunchCommand(NonBlankOr(env.HttpHandlerPath, BrowserFallbackUrl), ""),
            LaunchKind.Files => new LaunchCommand(Explorer, $"\"{env.UserProfilePath}\""),
            LaunchKind.TaskView => new LaunchCommand(Explorer, TaskViewArguments),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown launch kind."),
        };
    }

    public static bool TryParse(string command, out LaunchCommand result)
    {
        var text = command.Trim();
        result = default;
        if (text.Length == 0)
            return false;

        string fileName;
        string rest;
        if (text[0] == '"')
        {
            var close = text.IndexOf('"', 1);
            if (close < 0)
            {
                fileName = text[1..].Trim();
                rest = "";
            }
            else
            {
                fileName = text[1..close].Trim();
                rest = text[(close + 1)..];
            }
        }
        else
        {
            var space = text.IndexOfAny([' ', '\t']);
            fileName = space < 0 ? text : text[..space];
            rest = space < 0 ? "" : text[space..];
        }

        if (fileName.Length == 0)
            return false;

        result = new LaunchCommand(fileName, rest.Trim());
        return true;
    }

    private static string NonBlankOr(string? value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value;
}
