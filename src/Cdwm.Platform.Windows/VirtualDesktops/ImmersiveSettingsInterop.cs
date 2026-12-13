using System.Runtime.InteropServices;
using Cdwm.Platform.Windows.Interop;

namespace Cdwm.Platform.Windows.VirtualDesktops;

// What the Settings app does after changing "Show all open windows on the taskbar" (read from
// SettingsHandlers_nt.dll); a WM_SETTINGCHANGE broadcast does not make the taskbar re-read the value.
internal static class ImmersiveSettingsInterop
{
    internal const string CLSID_ImmersiveShell = "C2F03A33-21F5-47FA-B4BB-156362A2F239";
    internal const string SID_ImmersiveSettingsCache = "53660488-8855-460B-A9AB-5CFC6B5012CA";
    internal const string IID_IImmersiveSettingsCache = "4214F6FA-EB36-4E2F-9CA2-23FDC1832DF7";

    // The setting's number in that cache: 6 in Windows 10's SettingsHandlers_nt.dll, 8 in Windows 11's.
    private const int Windows10TaskbarFilterSetting = 6;
    private const int Windows11TaskbarFilterSetting = 8;
    private const int Windows11FirstBuild = 22000;
    private const int HResultTimeout = unchecked((int)0x800705B4);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);

    // A short-lived STA thread of its own instead of the desktop service's: the reload must also work for
    // --restore-taskbar and on the crash path, where that thread was never started or may already be gone.
    public static int ReloadTaskbarFilter()
    {
        var result = HResultTimeout;
        var thread = new Thread(() => result = ReloadOnThisThread())
        {
            IsBackground = true,
            Name = "cdwm-taskbar-reload",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return thread.Join(Timeout) ? result : HResultTimeout;
    }

    private static int ReloadOnThisThread()
    {
        object? shell = null;
        object? cache = null;
        try
        {
            var shellType = Type.GetTypeFromCLSID(new Guid(CLSID_ImmersiveShell), throwOnError: true)!;
            shell = Activator.CreateInstance(shellType);
            var provider = (IComServiceProvider)shell!;
            var service = new Guid(SID_ImmersiveSettingsCache);
            var iid = new Guid(IID_IImmersiveSettingsCache);
            cache = provider.QueryService(ref service, ref iid);
            return ((IImmersiveSettingsCache)cache).Reload(TaskbarFilterSetting(Environment.OSVersion.Version.Build));
        }
        catch (Exception ex)
        {
            return ex.HResult;
        }
        finally
        {
            Release(cache);
            Release(shell);
        }
    }

    private static int TaskbarFilterSetting(int build) =>
        build >= Windows11FirstBuild ? Windows11TaskbarFilterSetting : Windows10TaskbarFilterSetting;

    private static void Release(object? com)
    {
        if (com is not null && Marshal.IsComObject(com))
            Marshal.ReleaseComObject(com);
    }
}

[ComImport]
[Guid(ImmersiveSettingsInterop.IID_IImmersiveSettingsCache)]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IImmersiveSettingsCache
{
    [PreserveSig]
    int Reload(int setting);
}
