using Cdwm.Core.Input;
using Cdwm.Platform.Windows.Interop;

namespace Cdwm.Platform.Windows.Input;

// Probed on every access: launches are rare and installs (Windows Terminal, a new browser) can change at runtime.
public sealed class LaunchEnvironment : ILaunchEnvironment
{
    private readonly Action<string> _log;

    public LaunchEnvironment(Action<string>? log = null)
    {
        _log = log ?? (_ => { });
    }

    public string? WindowsTerminalPath
    {
        get
        {
            try
            {
                var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (localAppData.Length == 0)
                    return null;
                var alias = Path.Combine(localAppData, "Microsoft", "WindowsApps", "wt.exe");
                return File.Exists(alias) ? alias : null;
            }
            catch (Exception ex)
            {
                _log($"launch: probing Windows Terminal failed ({ex.GetType().Name})");
                return null;
            }
        }
    }

    public string? HttpHandlerPath
    {
        get
        {
            try
            {
                return QueryHttpExecutable();
            }
            catch (Exception ex)
            {
                _log($"launch: probing the http handler failed ({ex.GetType().Name})");
                return null;
            }
        }
    }

    public string UserProfilePath => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    private static unsafe string? QueryHttpExecutable()
    {
        Span<char> buffer = stackalloc char[Native.MAX_PATH * 4];
        var length = (uint)buffer.Length;
        int hr;
        fixed (char* p = buffer)
            hr = Native.AssocQueryStringW(Native.ASSOCF_NONE, Native.ASSOCSTR_EXECUTABLE, "http", "open", p, ref length);
        if (hr != Native.S_OK)
            return null;

        ReadOnlySpan<char> text = buffer[..(int)Math.Min(length, (uint)buffer.Length)];
        var nul = text.IndexOf('\0');
        if (nul >= 0)
            text = text[..nul];
        if (text.IsEmpty)
            return null;

        var path = new string(text);
        return File.Exists(path) ? path : null;
    }
}
