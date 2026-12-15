using System.Reflection;
using System.Runtime.InteropServices;
using Cdwm.Core.Input;
using Cdwm.Platform.Windows.Interop;
using Cdwm.Platform.Windows.Windowing;

namespace Cdwm.Platform.Windows.Input;

// Logs name the launch kind and the file name only: command lines and directories can carry user paths.
public sealed class ShellLauncher
{
    private readonly ILaunchEnvironment _environment;
    private readonly bool _elevated;
    private readonly Action<string> _log;

    public ShellLauncher(ILaunchEnvironment environment, bool elevated, Action<string>? log = null)
    {
        ArgumentNullException.ThrowIfNull(environment);
        _environment = environment;
        _elevated = elevated;
        _log = log ?? (_ => { });
    }

    public ShellLauncher(Action<string>? log = null)
        : this(new LaunchEnvironment(log), ElevationProbe.IsCdwmElevated, log)
    {
    }

    // Returns immediately; the shell work runs on its own STA thread so a slow Explorer never stalls the caller.
    public void Launch(LaunchKind kind, LaunchOverrides? overrides)
    {
        try
        {
            if (kind == LaunchKind.TaskView)
            {
                if (!MaskKeyInjector.InjectWinTab())
                    _log("launch TaskView: key injection failed");
                return;
            }

            var command = LaunchResolver.Resolve(kind, overrides ?? LaunchOverrides.None, _environment);
            var fileName = Environment.ExpandEnvironmentVariables(command.FileName);
            var arguments = Environment.ExpandEnvironmentVariables(command.Arguments);
            var directory = _environment.UserProfilePath;

            var thread = new Thread(() => Run(kind, fileName, arguments, directory))
            {
                IsBackground = true,
                Name = "cdwm-launch",
            };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }
        catch (Exception ex)
        {
            _log($"launch {kind}: could not start ({ex.GetType().Name})");
        }
    }

    private void Run(LaunchKind kind, string fileName, string arguments, string directory)
    {
        try
        {
            var failure = _elevated
                ? ExecuteThroughExplorer(fileName, arguments, directory)
                : ExecuteDirect(fileName, arguments, directory);
            if (failure is not null)
                _log($"launch {kind}: {SafeName(fileName)} not launched ({failure})");
        }
        catch (Exception ex)
        {
            _log($"launch {kind}: {SafeName(fileName)} not launched ({ex.GetType().Name}: 0x{ex.HResult:X8})");
        }
    }

    private static unsafe string? ExecuteDirect(string fileName, string arguments, string directory)
    {
        fixed (char* file = fileName)
        fixed (char* args = arguments)
        fixed (char* dir = directory)
        {
            var info = new Native.SHELLEXECUTEINFOW
            {
                cbSize = (uint)sizeof(Native.SHELLEXECUTEINFOW),
                fMask = Native.SEE_MASK_NOASYNC | Native.SEE_MASK_FLAG_NO_UI,
                lpFile = file,
                lpParameters = arguments.Length == 0 ? null : args,
                lpDirectory = directory.Length == 0 ? null : dir,
                nShow = Native.SW_SHOWNORMAL,
            };
            if (Native.ShellExecuteExW(ref info))
                return null;
            return $"ShellExecuteEx error {Marshal.GetLastPInvokeError()}";
        }
    }

    // Explorer runs the command, so the child gets Explorer's unelevated token. There is deliberately no elevated
    // fallback: when this route fails the launch is skipped.
    private static string? ExecuteThroughExplorer(string fileName, string arguments, string directory)
    {
        var shellWindowsType = Type.GetTypeFromCLSID(Native.CLSID_ShellWindows, throwOnError: false);
        if (shellWindowsType is null)
            return "shell windows unavailable";

        object? shellWindows = null;
        object? desktop = null;
        object? browser = null;
        IShellView? view = null;
        object? folderView = null;
        object? application = null;
        try
        {
            shellWindows = Activator.CreateInstance(shellWindowsType);
            if (shellWindows is not IShellWindows windows)
                return "shell windows unavailable";

            object location = Native.CSIDL_DESKTOP;
            object? root = null;
            desktop = windows.FindWindowSW(ref location, ref root, Native.SWC_DESKTOP, out var desktopHwnd,
                Native.SWFO_NEEDDISPATCH);
            if (desktop is not IComServiceProvider services)
                return "explorer desktop not found";

            // With UAC disabled Explorer itself is elevated, so routing through it would not de-elevate.
            Native.GetWindowThreadProcessId(desktopHwnd, out var explorerPid);
            if (ElevationProbe.IsProcessElevated(explorerPid) != false)
                return "explorer is elevated or unknown";

            var sid = Native.SID_STopLevelBrowser;
            var iidBrowser = Native.IID_IShellBrowser;
            browser = services.QueryService(ref sid, ref iidBrowser);
            if (browser is not IShellBrowser shellBrowser)
                return "explorer browser unavailable";

            view = shellBrowser.QueryActiveShellView();
            var iidDispatch = Native.IID_IDispatch;
            folderView = view.GetItemObject(Native.SVGIO_BACKGROUND, ref iidDispatch);

            application = folderView.GetType().InvokeMember(
                "Application", BindingFlags.GetProperty, null, folderView, null);
            if (application is null)
                return "shell dispatch unavailable";

            // IShellDispatch2::ShellExecute(file, args, dir, operation, show) — not Win32 ShellExecute's order.
            application.GetType().InvokeMember(
                "ShellExecute", BindingFlags.InvokeMethod, null, application,
                [fileName, arguments, directory, "", Native.SW_SHOWNORMAL]);
            return null;
        }
        finally
        {
            Release(application);
            Release(folderView);
            Release(view);
            Release(browser);
            Release(desktop);
            Release(shellWindows);
        }
    }

    private static void Release(object? com)
    {
        if (com is not null && Marshal.IsComObject(com))
            Marshal.ReleaseComObject(com);
    }

    private static string SafeName(string fileName)
    {
        try
        {
            var name = Path.GetFileName(fileName);
            return name.Length == 0 ? "(unnamed)" : name;
        }
        catch (ArgumentException)
        {
            return "(invalid name)";
        }
    }
}
