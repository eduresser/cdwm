using System.IO;
using System.Text.Json.Nodes;
using Cdwm.Core.Manager;
using Cdwm.Core.Workspaces;
using Microsoft.Win32;

namespace Cdwm.Platform.Windows.VirtualDesktops;

// Turns Windows' "Show all open windows on the taskbar: On all desktops" on while CDWM runs and gives the user's
// value back afterwards. Never throws: callers include shutdown and the crash path.
public sealed class TaskbarFilterSwitch
{
    private const string Area = "taskbar";
    private const string TaskbarFilterKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    private const string TaskbarFilterName = "VirtualDesktopTaskbarFilter";

    private readonly ILog _log;
    private readonly string _rememberedPath;
    private readonly object _gate = new();

    public TaskbarFilterSwitch(ILog log, string? rememberedPath = null)
    {
        ArgumentNullException.ThrowIfNull(log);
        _log = log;
        _rememberedPath = rememberedPath ?? DefaultRememberedPath;
    }

    // Next to settings.json because the remembered value is the user's own choice, not a cache.
    public static string DefaultRememberedPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CosmicDWM", "taskbar-filter.json");

    public void Start(bool wanted) =>
        Run(wanted ? "start" : "start (setting off)", (current, remembered) =>
            TaskbarFilter.OnStart(wanted, current, remembered));

    public void Stop() => Run("stop", TaskbarFilter.OnStop);

    private void Run(string phase, Func<int?, TaskbarFilterValue?, TaskbarFilterPlan> decide)
    {
        var step = "reading the current value";
        try
        {
            lock (_gate)
            {
                var current = ReadCurrent();
                step = "reading the remembered value";
                var remembered = ReadRemembered();
                var plan = decide(current, remembered);
                if (plan == TaskbarFilterPlan.None)
                    return;

                if (plan.Remember is { } remember)
                {
                    step = $"remembering value {Show(remember.Value)}";
                    WriteRemembered(remember);
                }

                if (plan.Set is { } set)
                {
                    step = $"changing value {Show(current)} -> {Show(set.Value)}";
                    WriteCurrent(set.Value);
                    var hr = ImmersiveSettingsInterop.ReloadTaskbarFilter();
                    if (hr == 0)
                        _log.Info(Area, $"{phase}: value {Show(current)} -> {Show(set.Value)}, taskbar reloaded");
                    else
                        _log.Warn(Area, $"{phase}: value {Show(current)} -> {Show(set.Value)}, taskbar reload failed " +
                            $"(0x{hr:X8}); Explorer applies it at its next start");
                }

                if (plan.Forget)
                {
                    step = "forgetting the remembered value";
                    File.Delete(_rememberedPath);
                    if (plan.Set is null)
                        _log.Info(Area, $"{phase}: value {Show(current)} changed by the user, kept; remembered value forgotten");
                }
            }
        }
        catch (Exception ex)
        {
            _log.Error(Area, $"{phase}: {step} failed ({ex.GetType().Name}: 0x{ex.HResult:X8})", ex);
        }
    }

    private static int? ReadCurrent()
    {
        using var key = Registry.CurrentUser.OpenSubKey(TaskbarFilterKey);
        return key?.GetValue(TaskbarFilterName) is int value ? value : null;
    }

    private static void WriteCurrent(int? value)
    {
        using var key = Registry.CurrentUser.OpenSubKey(TaskbarFilterKey, true)
            ?? throw new IOException("Explorer's Advanced settings key is missing.");
        if (value is { } dword)
            key.SetValue(TaskbarFilterName, dword, RegistryValueKind.DWord);
        else
            key.DeleteValue(TaskbarFilterName, throwOnMissingValue: false);
    }

    // A damaged file is treated as nothing remembered: the current value is then the best guess of the user's choice.
    private TaskbarFilterValue? ReadRemembered()
    {
        if (!File.Exists(_rememberedPath))
            return null;

        try
        {
            if (JsonNode.Parse(File.ReadAllText(_rememberedPath)) is JsonObject root && root.TryGetPropertyValue("value", out var node))
                return new TaskbarFilterValue(node is null ? null : node.GetValue<int>());
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or FormatException)
        {
        }

        _log.Warn(Area, $"remembered value in {_rememberedPath} is unreadable; ignoring it");
        return null;
    }

    // Written through a temporary file so a crash mid-write never leaves half a remembered value.
    private void WriteRemembered(TaskbarFilterValue remember)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_rememberedPath)!);
        var json = new JsonObject { ["value"] = remember.Value }.ToJsonString();
        var temporary = _rememberedPath + ".tmp";
        File.WriteAllText(temporary, json);
        File.Move(temporary, _rememberedPath, overwrite: true);
    }

    private static string Show(int? value) => value?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "missing";
}
