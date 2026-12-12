using System.Runtime.InteropServices;
using Cdwm.Platform.Windows.Interop;
using Microsoft.Win32;

namespace Cdwm.Platform.Windows.Windowing;

public sealed class TaskbarTheme
{
    private const string PersonalizeKey = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string LightThemeValue = "SystemUsesLightTheme";
    private const string ColorSetChange = "ImmersiveColorSet";

    private readonly Action<string>? _log;

    public TaskbarTheme(Action<string>? log = null)
    {
        _log = log;
        IsLight = ReadIsLight();
    }

    public bool IsLight { get; private set; }

    public event Action<bool>? Changed;

    // Feed every message of a top-level window: message-only windows do not get the WM_SETTINGCHANGE broadcast.
    public void ProcessMessage(uint message, nint wParam, nint lParam)
    {
        try
        {
            if (message != Native.WM_SETTINGCHANGE || lParam == 0)
                return;
            if (!string.Equals(Marshal.PtrToStringUni(lParam), ColorSetChange, StringComparison.Ordinal))
                return;

            var light = ReadIsLight();
            if (light == IsLight)
                return;

            IsLight = light;
            Changed?.Invoke(light);
        }
        catch (Exception ex)
        {
            _log?.Invoke($"tray: taskbar theme change handling failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private bool ReadIsLight()
    {
        try
        {
            return Registry.GetValue(PersonalizeKey, LightThemeValue, null) is int value && value != 0;
        }
        catch (Exception ex)
        {
            _log?.Invoke($"tray: reading {LightThemeValue} failed, assuming a dark taskbar: {ex.GetType().Name}");
            return false;
        }
    }
}
