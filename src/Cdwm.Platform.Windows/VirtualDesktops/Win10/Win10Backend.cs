using System.Runtime.InteropServices;
using Cdwm.Core.Workspaces;
using Cdwm.Platform.Windows.Interop;
using Microsoft.Win32;

namespace Cdwm.Platform.Windows.VirtualDesktops.Win10;

internal sealed class Win10Backend : IVirtualDesktopBackend
{
    private const int E_FAIL = unchecked((int)0x80004005);
    private const int ElementNotFound = unchecked((int)0x8002802B);

    private static readonly Guid ImmersiveShell = new(Win10Ids.CLSID_ImmersiveShell);
    private static readonly Guid ManagerInternalService = new(Win10Ids.CLSID_VirtualDesktopManagerInternal);
    private static readonly Guid PublicManager = new(Win10Ids.CLSID_VirtualDesktopManager);
    private static readonly Guid IidManagerInternal = new(Win10Ids.IID_IVirtualDesktopManagerInternal);
    private static readonly Guid IidViewCollection = new(Win10Ids.IID_IApplicationViewCollection);
    private static readonly Guid IidDesktop = new(Win10Ids.IID_IVirtualDesktop);

    private object? _shell;
    private IVirtualDesktopManagerInternal? _internal;
    private IApplicationViewCollection? _views;
    private IVirtualDesktopManager? _manager;

    public DesktopBackendKind Kind => DesktopBackendKind.Windows10;

    public bool CanReorder => false;

    // Windows 10 switches instantly when asked programmatically; there is no animated member.
    public bool AnimatedSwitch => false;

    public void Connect()
    {
        Release();

        var shellType = Type.GetTypeFromCLSID(ImmersiveShell, throwOnError: true)!;
        _shell = Activator.CreateInstance(shellType);
        var provider = (IComServiceProvider)_shell!;

        var service = ManagerInternalService;
        var iid = IidManagerInternal;
        _internal = (IVirtualDesktopManagerInternal)provider.QueryService(ref service, ref iid);

        var viewService = IidViewCollection;
        var viewIid = IidViewCollection;
        _views = (IApplicationViewCollection)provider.QueryService(ref viewService, ref viewIid);

        var managerType = Type.GetTypeFromCLSID(PublicManager, throwOnError: true)!;
        _manager = (IVirtualDesktopManager)Activator.CreateInstance(managerType)!;
    }

    public DesktopLayout ReadLayout()
    {
        var manager = Internal;
        var current = manager.GetCurrentDesktop();
        Guid currentId;
        try
        {
            currentId = current.GetId();
        }
        finally
        {
            ReleaseCom(current);
        }

        manager.GetDesktops(out var array);
        try
        {
            array.GetCount(out var count);
            var desktops = new List<DesktopInfo>(count);
            var currentIndex = -1;
            for (var i = 0; i < count; i++)
            {
                var id = DesktopIdAt(array, i);
                if (id == currentId)
                    currentIndex = i;
                desktops.Add(new DesktopInfo(id, ReadName(id)));
            }

            return new DesktopLayout(desktops, currentIndex);
        }
        finally
        {
            ReleaseCom(array);
        }
    }

    public Guid CreateDesktop()
    {
        var desktop = Internal.CreateDesktop();
        try
        {
            return desktop.GetId();
        }
        finally
        {
            ReleaseCom(desktop);
        }
    }

    public void MoveDesktop(Guid desktop, int index) =>
        throw new NotSupportedException("Windows 10 cannot reorder virtual desktops.");

    public void RemoveDesktop(Guid desktop, Guid fallback)
    {
        var target = Find(desktop);
        try
        {
            var fallbackDesktop = Find(fallback);
            try
            {
                Internal.RemoveDesktop(target, fallbackDesktop);
            }
            finally
            {
                ReleaseCom(fallbackDesktop);
            }
        }
        finally
        {
            ReleaseCom(target);
        }
    }

    public void SwitchDesktop(Guid desktop, bool animated)
    {
        var target = Find(desktop);
        try
        {
            Internal.SwitchDesktop(target);
        }
        finally
        {
            ReleaseCom(target);
        }
    }

    // The public API refuses other processes' windows (access denied), so those go through their application view.
    public void MoveWindowToDesktop(nint hwnd, Guid desktop, bool ownWindow)
    {
        if (ownWindow)
        {
            try
            {
                Manager.MoveWindowToDesktop(hwnd, ref desktop);
                return;
            }
            catch (COMException)
            {
            }
        }

        var hr = Views.GetViewForHwnd(hwnd, out var view);
        if (Native.Failed(hr) || view == 0)
            throw new COMException("No application view for the window.", Native.Failed(hr) ? hr : E_FAIL);

        try
        {
            var target = Find(desktop);
            try
            {
                Internal.MoveViewToDesktop(view, target);
            }
            finally
            {
                ReleaseCom(target);
            }
        }
        finally
        {
            Marshal.Release(view);
        }
    }

    // Windows that were never shown (helpers, tool windows) belong to no desktop and fail with "element not found".
    public Guid? GetWindowDesktopId(nint hwnd)
    {
        try
        {
            var id = Manager.GetWindowDesktopId(hwnd);
            return id == Guid.Empty ? null : id;
        }
        catch (COMException ex) when (ex.HResult == ElementNotFound)
        {
            return null;
        }
    }

    public void Dispose() => Release();

    private IVirtualDesktopManagerInternal Internal =>
        _internal ?? throw new InvalidOperationException("Virtual desktop backend is not connected.");

    private IApplicationViewCollection Views =>
        _views ?? throw new InvalidOperationException("Virtual desktop backend is not connected.");

    private IVirtualDesktopManager Manager =>
        _manager ?? throw new InvalidOperationException("Virtual desktop backend is not connected.");

    private IVirtualDesktop Find(Guid desktop) => Internal.FindDesktop(ref desktop);

    private static Guid DesktopIdAt(IObjectArray array, int index)
    {
        var iid = IidDesktop;
        array.GetAt(index, ref iid, out var item);
        try
        {
            return ((IVirtualDesktop)item).GetId();
        }
        finally
        {
            ReleaseCom(item);
        }
    }

    // Windows 10 keeps desktop names in the registry; the name interface exists only on some builds.
    private static string? ReadName(Guid desktop)
    {
        try
        {
            return Registry.GetValue(Win10Ids.DesktopNamesKey + desktop.ToString("B"), "Name", null) as string;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void Release()
    {
        ReleaseCom(_manager);
        ReleaseCom(_views);
        ReleaseCom(_internal);
        ReleaseCom(_shell);
        _manager = null;
        _views = null;
        _internal = null;
        _shell = null;
    }

    private static void ReleaseCom(object? com)
    {
        if (com is null || !Marshal.IsComObject(com))
            return;
        try
        {
            Marshal.ReleaseComObject(com);
        }
        catch (InvalidComObjectException)
        {
        }
    }
}
