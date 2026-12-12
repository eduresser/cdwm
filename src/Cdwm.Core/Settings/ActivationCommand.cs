namespace Cdwm.Core.Settings;

public sealed record ActivationCommand
{
    public static ActivationCommand Open { get; } = new("open");
    public static ActivationCommand Quit { get; } = new("quit");

    public const string QuitArgument = "--quit";

    private ActivationCommand(string line) => Line = line;

    public string Line { get; }

    public static ActivationCommand FromArgs(IReadOnlyList<string>? args)
    {
        if (args is null)
            return Open;

        foreach (var arg in args)
        {
            if (string.Equals(arg?.Trim(), QuitArgument, StringComparison.OrdinalIgnoreCase))
                return Quit;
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
