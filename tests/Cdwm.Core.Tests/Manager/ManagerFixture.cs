using Cdwm.Core.Geometry;
using Cdwm.Core.Manager;
using Cdwm.Core.Tiling;
using Cdwm.Core.Windows;
using Cdwm.Core.Workspaces;
using CoreSettings = Cdwm.Core.Settings.Settings;

namespace Cdwm.Core.Tests.Manager;

public sealed class FakeTime : TimeProvider
{
    public DateTimeOffset Now { get; set; } = new(2026, 12, 12, 9, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => Now;

    public void Advance(TimeSpan by) => Now += by;
}

public sealed class RecordingLog : ILog
{
    public List<string> Errors { get; } = [];

    public void Info(string area, string message)
    {
    }

    public void Warn(string area, string message)
    {
    }

    public void Error(string area, string message, Exception? exception = null) =>
        Errors.Add($"{area}: {message} {exception}");
}

// A fake Windows: snapshots, desktops, monitors and a clock around one WindowManager.
public sealed class ManagerFixture
{
    public static readonly Guid Desktop1 = new("11111111-1111-1111-1111-111111111111");
    public static readonly Guid Desktop2 = new("22222222-2222-2222-2222-222222222222");
    public static readonly Guid Desktop3 = new("33333333-3333-3333-3333-333333333333");

    public static readonly MonitorInfo Primary =
        new("MON-1", new Rect(0, 0, 1920, 1080), new Rect(0, 0, 1920, 1040), 96, true);

    public static readonly MonitorInfo Secondary =
        new("MON-2", new Rect(1920, 0, 1920, 1080), new Rect(1920, 0, 1920, 1040), 96, false);

    public const WindowStyles AppStyle =
        WindowStyles.Visible | WindowStyles.Caption | WindowStyles.ThickFrame | WindowStyles.SysMenu | WindowStyles.MaximizeBox;

    public ManagerFixture(CoreSettings? settings = null)
    {
        Manager = new WindowManager(
            ManagerOptions.Default, new WindowClassifier([], cdwmElevated: true), Time, Log, settings);
    }

    public FakeTime Time { get; } = new();

    public RecordingLog Log { get; } = new();

    public WindowManager Manager { get; }

    public static SpaceKey Key(Guid desktop, MonitorInfo? monitor = null) => new(desktop, (monitor ?? Primary).Id);

    public static DesktopLayout Layout(int current) =>
        new([new DesktopInfo(Desktop1, null), new DesktopInfo(Desktop2, null), new DesktopInfo(Desktop3, null)], current);

    public static readonly DesktopCapabilities Caps = new(true, true, true, null);

    public static WindowSnapshot Window(
        long id,
        Rect? frame = null,
        string process = "notepad.exe",
        string cls = "Notepad",
        bool maximized = false,
        bool minimized = false,
        CloakState cloak = CloakState.None,
        WindowStyles style = AppStyle,
        WindowExStyles exStyle = WindowExStyles.WindowEdge | WindowExStyles.AppWindow,
        WindowId? owner = null,
        bool own = false)
    {
        var rect = frame ?? new Rect(200, 150, 800, 600);
        var monitor = Secondary.Bounds.Contains(rect.Center) ? Secondary.Bounds : Primary.Bounds;
        return new WindowSnapshot(
            new WindowId(id), cls, process, null, "Untitled", style, exStyle, owner, true, cloak, minimized, maximized,
            rect, monitor, null, false, own);
    }

    public IReadOnlyList<Command> Start(params WindowSnapshot[] bottomToTop) =>
        Start(bottomToTop, foreground: null);

    public IReadOnlyList<Command> Start(
        IReadOnlyList<WindowSnapshot> bottomToTop,
        WindowId? foreground,
        IReadOnlyDictionary<WindowId, Guid>? desktopOf = null,
        IReadOnlyList<MonitorInfo>? monitors = null) =>
        Handle(new Startup(
            bottomToTop,
            foreground,
            desktopOf ?? bottomToTop.ToDictionary(w => w.Id, _ => Desktop1),
            monitors ?? [Primary],
            Layout(0),
            Caps));

    public IReadOnlyList<Command> Handle(CoreEvent e)
    {
        var commands = Manager.Handle(e);
        Assert.Empty(Log.Errors);
        return commands;
    }

    public IReadOnlyList<Command> Focus(WindowSnapshot window) => Handle(new ForegroundChanged(window));

    public Space SpaceOf(WindowSnapshot window) =>
        Manager.View.SpaceOf(window.Id) ?? throw new InvalidOperationException($"Window {window.Id.Value} has no space.");

    public Space Space(Guid desktop, MonitorInfo? monitor = null) =>
        Manager.View.Space(Key(desktop, monitor)) ?? throw new InvalidOperationException("No such space.");

    public static IReadOnlyDictionary<WindowId, PlaceWindow> Places(IEnumerable<Command> commands)
    {
        var places = commands.OfType<PlaceWindow>().ToList();
        Assert.Equal(places.Count, places.Select(p => p.Window).Distinct().Count());
        return places.ToDictionary(p => p.Window);
    }

    public static IReadOnlyList<WindowId> Ids(params WindowSnapshot[] windows) => windows.Select(w => w.Id).ToList();
}
