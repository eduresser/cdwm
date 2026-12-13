using System.Runtime.InteropServices;
using Cdwm.Core.Workspaces;
using Cdwm.Platform.Windows.Interop;
using Microsoft.Win32;

namespace Cdwm.Platform.Windows.VirtualDesktops.Win11;

internal sealed class Win11Backend : IVirtualDesktopBackend
{
    private const int E_FAIL = unchecked((int)0x80004005);
    private const int ElementNotFound = unchecked((int)0x8002802B);

    private static readonly Guid ImmersiveShell = new(Win11Ids.CLSID_ImmersiveShell);
    private static readonly Guid ManagerInternalService = new(Win11Ids.CLSID_VirtualDesktopManagerInternal);
    private static readonly Guid PublicManager = new(Win11Ids.CLSID_VirtualDesktopManager);
    private static readonly Guid IidManagerInternal = new(Win11Ids.IID_IVirtualDesktopManagerInternal);
    private static readonly Guid IidViewCollection = new(Win11Ids.IID_IApplicationViewCollection);
    private static readonly Guid IidDesktop = new(Win11Ids.IID_IVirtualDesktop);

    private object? _shell;
    private IVirtualDesktopManagerInternal? _internal;
    private IApplicationViewCollection? _views;
    private IVirtualDesktopManager? _manager;

    public DesktopBackendKind Kind => DesktopBackendKind.Windows11_24H2;

    public bool CanReorder => true;

    public bool AnimatedSwitch => true;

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
                var desktop = DesktopAt(array, i);
                try
                {
                    var id = desktop.GetId();
                    if (id == currentId)
                        currentIndex = i;
                    desktops.Add(new DesktopInfo(id, ReadName(desktop, id)));
                }
                finally
                {
                    ReleaseCom(desktop);
                }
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

    public void MoveDesktop(Guid desktop, int index)
    {
        var target = Find(desktop);
        try
        {
            Internal.MoveDesktop(target, index);
        }
        finally
        {
            ReleaseCom(target);
        }
    }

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

    // Waiting before the switch keeps back-to-back switches from cutting a running slide short; waiting after it lets
    // the ops that follow (moves, focus) act on the desktop that is actually on screen.
    public void SwitchDesktop(Guid desktop, bool animated)
    {
        var target = Find(desktop);
        try
        {
            if (animated)
            {
                Internal.WaitForAnimationToComplete();
                Internal.SwitchDesktopWithAnimation(target);
                Internal.WaitForAnimationToComplete();
            }
            else
            {
                Internal.SwitchDesktop(target);
            }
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

    private static IVirtualDesktop DesktopAt(IObjectArray array, int index)
    {
        var iid = IidDesktop;
        array.GetAt(index, ref iid, out var item);
        return (IVirtualDesktop)item;
    }

    // A named desktop must never be lost to a failed read (it would become removable), so fall back to the registry,
    // where Explorer also keeps the name.
    private static string? ReadName(IVirtualDesktop desktop, Guid id)
    {
        if (Native.Succeeded(desktop.GetName(out var name)))
        {
            var value = HString.TakeString(name);
            return string.IsNullOrEmpty(value) ? null : value;
        }

        try
        {
            var value = Registry.GetValue(Win11Ids.DesktopNamesKey + id.ToString("B"), "Name", null) as string;
            return string.IsNullOrEmpty(value) ? null : value;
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
