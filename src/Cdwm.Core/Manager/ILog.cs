namespace Cdwm.Core.Manager;

public interface ILog
{
    void Info(string area, string message);
    void Warn(string area, string message);
    void Error(string area, string message, Exception? exception = null);
}

public static class LogExtensions
{
    // Earlier units take a plain Action<string>; this adapts the shared log to them.
    public static Action<string> WarnTo(this ILog log, string area)
    {
        ArgumentNullException.ThrowIfNull(log);
        return message => log.Warn(area, message);
    }
}

public sealed class NullLog : ILog
{
    public static NullLog Instance { get; } = new();

    private NullLog()
    {
    }

    public void Info(string area, string message)
    {
    }

    public void Warn(string area, string message)
    {
    }

    public void Error(string area, string message, Exception? exception = null)
    {
    }
}
