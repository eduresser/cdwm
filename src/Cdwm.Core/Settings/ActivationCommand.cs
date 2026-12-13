namespace Cdwm.Core.Settings;

public sealed record ActivationCommand
{
    public static ActivationCommand Open { get; } = new("open");
    public static ActivationCommand Quit { get; } = new("quit");

    // Command line only, never sent to a running instance: it restores the taskbar option and exits.
    public static ActivationCommand RestoreTaskbar { get; } = new("restore-taskbar");

    public const string QuitArgument = "--quit";
    public const string RestoreTaskbarArgument = "--restore-taskbar";

    private ActivationCommand(string line) => Line = line;

    public string Line { get; }

    public static ActivationCommand FromArgs(IReadOnlyList<string>? args)
    {
        if (args is null)
            return Open;

        foreach (var arg in args)
        {
            var text = arg?.Trim();
            if (string.Equals(text, QuitArgument, StringComparison.OrdinalIgnoreCase))
                return Quit;
            if (string.Equals(text, RestoreTaskbarArgument, StringComparison.OrdinalIgnoreCase))
                return RestoreTaskbar;
        }

        return Open;
    }

    public static bool TryParseLine(string? line, out ActivationCommand command)
    {
        var text = line?.Trim();
        if (text == Open.Line)
        {
            command = Open;
            return true;
        }

        if (text == Quit.Line)
        {
            command = Quit;
            return true;
        }

        command = Open;
        return false;
    }

    public override string ToString() => Line;
}
