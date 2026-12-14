using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Cdwm.App.Panel;
using Cdwm.App.TabBar;
using Cdwm.App.Tray;
using Cdwm.Core.Geometry;
using Cdwm.Core.Manager;
using Cdwm.Core.Overlays;
using Cdwm.Core.Settings;
using Cdwm.Core.Windows;
using Cdwm.Platform.Windows.Hosting;
using Cdwm.Platform.Windows.Overlays;
using Cdwm.Platform.Windows.VirtualDesktops;
using Cdwm.Platform.Windows.Windowing;
using CoreSettings = Cdwm.Core.Settings.Settings;
using CoreRect = Cdwm.Core.Geometry.Rect;
using MediaColor = System.Windows.Media.Color;

namespace Cdwm.App.Hosting;

// Composition root. Everything here runs on the UI thread; the window manager has its own thread inside the host.
public sealed class Bootstrapper : IManagerUi
{
    public const int ExitOk = 0;
    public const int ExitNoAnswer = 1;
    public const int ExitCrash = 2;

    private const string Area = "app";
    private const int PreviewRadiusDip = 8;
    private const int Windows11FirstBuild = 22000;

    private static readonly TimeSpan SaveDelay = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan TrayRetry = TimeSpan.FromSeconds(5);

    // Tab titles are not part of the manager's scene, so shown bars re-read them now and then.
    private static readonly TimeSpan TitleRefresh = TimeSpan.FromSeconds(1);

    // Windows Terminal resets its border colour several times in the first second after it is activated, so the
    // border is repainted every frame for a while after a change, then now and then.
    private static readonly TimeSpan BorderBurstInterval = TimeSpan.FromMilliseconds(16);
    private static readonly TimeSpan BorderBurstLength = TimeSpan.FromMilliseconds(1500);
    private static readonly TimeSpan BorderRefresh = TimeSpan.FromSeconds(1);

    private readonly Application _app;
    private readonly FileLog _log;
    // The overlays only care whether Windows rounds window corners: Windows 11 on a basic display driver does not.
    private readonly OsFamily _os =
        Environment.OSVersion.Version.Build >= Windows11FirstBuild && CornerRounding.SystemRoundsWindows()
            ? OsFamily.Windows11
            : OsFamily.Windows10;

    // Windows 11 can colour a window's own border; Windows 10 cannot, so it shows no hint.
    private readonly bool _nativeBorder = Environment.OSVersion.Version.Build >= Windows11FirstBuild;

    private SingleInstance? _instance;
    private SettingsStore? _store;
    private WindowManager? _manager;
    private ManagerHost? _host;
    private AccentColorReader? _accent;
    private NativeBorderPresenter? _border;
    private DropPreviewPresenter? _preview;
    private TabBarPresenter? _tabBars;
    private TrayPanelViewModel? _panel;
    private TrayIconController? _tray;
    private FlyoutWindow? _flyout;
    private ActivationPipe? _pipe;
    private DispatcherTimer? _saveTimer;
    private DispatcherTimer? _trayTimer;
    private DispatcherTimer? _titleTimer;
    private DispatcherTimer? _borderTimer;
    private long _borderChangedAt;
    private OverlayScene? _scene;
    private CoreSettings? _pendingSave;
    private TaskbarFilterSwitch? _taskbar;
    private bool? _taskbarWanted;
    private bool _quitting;
    private bool _exited;

    public Bootstrapper(Application app)
    {
        ArgumentNullException.ThrowIfNull(app);
        _app = app;
        _log = new FileLog(FileLog.DefaultDirectory);
    }

    private static string SettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CosmicDWM", "settings.json");

    public void Start(IReadOnlyList<string> args)
    {
        try
        {
            var command = ActivationCommand.FromArgs(args);

            // Run by the uninstaller; a running instance restores the option itself when it quits.
            if (command == ActivationCommand.RestoreTaskbar)
            {
                new TaskbarFilterSwitch(_log).Stop();
                Exit(ExitOk);
                return;
            }

            _instance = SingleInstance.TryAcquire();
            if (_instance is null)
            {
                ForwardToRunningInstance(command);
                return;
            }

            if (command == ActivationCommand.Quit)
            {
                _log.Info(Area, "quit requested but no instance is running");
                Exit(ExitOk);
                return;
            }

            _log.Info(Area, $"starting CosmicDWM {typeof(Bootstrapper).Assembly.GetName().Version}");
            ObserveUnhandledExceptions();

            var elevated = ElevationProbe.IsCdwmElevated;
            if (ElevatedRelaunch.TryHandOver(elevated, ReleaseInstance, _log))
            {
                Exit(ExitOk);
                return;
            }

            if (_instance is null && !Reacquire())
                return;

            ElevatedRelaunch.Arrived(elevated, _log);
            _ = StartAsync(elevated);
        }
        catch (Exception ex)
        {
            Crash(ex);
        }
    }

    // Menu "Quit", the "quit" command and session end. Windows stay exactly where they are.
    public void Quit(string reason)
    {
        if (_quitting)
            return;

        _quitting = true;
        _log.Info(Area, $"quitting ({reason})");
        StopAll();
        Exit(ExitOk);
    }

    public void ApplyOverlays(OverlayScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (_quitting)
            return;

        _scene = scene;
        ShowOutline(scene);
        ShowTabBars(scene);
        ShowPreview(scene);
    }

    public void HideOverlays()
    {
        _scene = null;
        _titleTimer?.Stop();
        _borderTimer?.Stop();
        Guard("hiding the outline", () => _border?.Hide());
        Guard("hiding the tab bars", () => _tabBars?.HideAll());
        Guard("hiding the drop preview", () => _preview?.Hide());
    }

    public void SetTrayState(bool tilingOn, TrayDegradations degradations)
    {
        if (_quitting)
            return;

        _tray?.SetState(tilingOn, degradations);
        _panel?.SetTilingOn(tilingOn);
    }

    public void PersistSettings(CoreSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _pendingSave = settings;
        KeepPanelFlagsInStep(settings);
        if (!_quitting)
            ApplyTaskbar(settings.TaskbarAllWorkspaces);
        if (_saveTimer is null)
            return;

        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private async Task StartAsync(bool elevated)
    {
        try
        {
            _store = new SettingsStore(SettingsPath, PhysicalFileSystem.Instance, _log.WarnTo("settings"));
            var settings = _store.Load();
            _taskbar = new TaskbarFilterSwitch(_log);
            ApplyTaskbar(settings.TaskbarAllWorkspaces);

            var classifier = new WindowClassifier([], elevated);
            _manager = new WindowManager(ManagerOptions.Default, classifier, TimeProvider.System, _log, settings, elevated);

            // Built here so its change notifications arrive on this thread.
            _accent = new AccentColorReader(_log);
            _accent.Changed += OnAccentChanged;
            if (_nativeBorder)
                _border = new NativeBorderPresenter(_log);
            _preview = new DropPreviewPresenter(_log);
            _tabBars = new TabBarPresenter(_log);
            _saveTimer = Timer(SaveDelay, SaveNow);
            _titleTimer = Timer(TitleRefresh, RefreshTitles);
            // Background ticks wait behind the tab bars and animations; a late repaint shows as a blink.
            _borderTimer = Timer(BorderBurstInterval, RefreshBorder, DispatcherPriority.Render);

            var dispatcher = _app.Dispatcher;
            _host = new ManagerHost(_manager, this, work => dispatcher.BeginInvoke(work), _log);
            var host = _host;
            _tabBars.ActivateRequested += host.ActivateWindow;
            _tabBars.CloseRequested += host.CloseWindow;
            _tabBars.TearOffRequested += host.TearOffTab;
            _tabBars.StackDragRequested += host.StartDrag;

            _panel = new TrayPanelViewModel(
                settings, settings.DefaultTiling, ToColor(_accent.Current), _log.WarnTo("panel"),
                hintAvailable: _nativeBorder);
            _panel.SettingsChanged += changed => host.Post(new SettingsChanged(changed));
            _panel.ToggleTilingRequested += () => host.Post(new TilingToggleRequested());

            _tray = new TrayIconController(elevated, _log.WarnTo("tray"));
            _flyout = new FlyoutWindow(_panel, IconRect, host.Monitors.Read, _log.WarnTo("panel"));
            _tray.TogglePanelRequested += _flyout.Toggle;
            _tray.OpenPanelRequested += _flyout.ShowPanel;
            _tray.QuitRequested += () => Quit("tray menu");

            var hooked = await host.StartAsync();
            if (_quitting)
                return;

            _pipe = ActivationPipe.Listen(command => dispatcher.BeginInvoke(() => OnActivation(command)), _log);
            CreateTrayIcon();
            _log.Info(Area, $"started (elevated: {elevated}, window events: {hooked}, keyboard: {host.KeyboardActive})");
        }
        catch (Exception ex)
        {
            Crash(ex);
        }
    }

    private void ApplyTaskbar(bool wanted)
    {
        if (_taskbar is null || _taskbarWanted == wanted)
            return;

        _taskbarWanted = wanted;
        if (wanted)
            _taskbar.Start(true);
        else
            _taskbar.Stop();
    }

    private void ForwardToRunningInstance(ActivationCommand command)
    {
        // The panel of the running instance may only take focus if this launch lends it the foreground right.
        if (command == ActivationCommand.Open && !Focuser.LendForegroundToAnyProcess())
            _log.Info(Area, "foreground right not available to lend; the panel may open without focus");

        Exit(ActivationPipe.TrySend(command, _log) ? ExitOk : ExitNoAnswer);
    }

    private void ReleaseInstance()
    {
        _instance?.Dispose();
        _instance = null;
    }

    // The logon task was refused, so this process carries on; another start may have won the mutex meanwhile.
    private bool Reacquire()
    {
        _instance = SingleInstance.TryAcquire();
        if (_instance is not null)
            return true;

        _log.Info(Area, "another instance started meanwhile; leaving it running");
        Exit(ExitOk);
        return false;
    }

    private void OnActivation(ActivationCommand command)
    {
        if (_quitting)
            return;

        if (command == ActivationCommand.Quit)
            Quit("quit command");
        else
            _flyout?.ShowPanel();
    }

    private void CreateTrayIcon()
    {
        if (_tray is null || _tray.TryCreate())
            return;

        _log.Warn(Area, $"tray icon not created yet (shell not ready?); retrying every {TrayRetry.TotalSeconds:0} s");
        _trayTimer = Timer(TrayRetry, () =>
        {
            if (_tray is null || _quitting || _tray.TryCreate())
            {
                _trayTimer?.Stop();
                _log.Info(Area, "tray icon created");
            }
        });
        _trayTimer.Start();
    }

    private CoreRect? IconRect() => _tray is not null && _tray.TryGetIconRect(out var rect) ? rect : null;

    private void ShowOutline(OverlayScene scene) => Guard("updating the outline", () =>
    {
        var input = new OutlineInput(
            scene.Outline, _accent?.Current ?? AccentColorReader.FallbackAccent, scene.Selection, scene.SwapOrigin);
        if (_border is null)
            return;

        if (_border.Apply(BorderRules.Plan(in input)))
            RestartBorderRefresh();
        else if (!_border.IsShowing)
            _borderTimer?.Stop();
    });

    private void RestartBorderRefresh()
    {
        if (_borderTimer is null)
            return;

        _borderTimer.Stop();
        if (_border?.IsShowing != true)
            return;

        _borderChangedAt = Stopwatch.GetTimestamp();
        _borderTimer.Interval = BorderBurstInterval;
        _borderTimer.Start();
    }

    private void RefreshBorder()
    {
        if (_border?.IsShowing != true || _borderTimer is null)
        {
            _borderTimer?.Stop();
            return;
        }

        _border.Refresh();
        if (Stopwatch.GetElapsedTime(_borderChangedAt) >= BorderBurstLength)
            _borderTimer.Interval = BorderRefresh;
    }

    private void ShowTabBars(OverlayScene scene) => Guard("updating the tab bars", () =>
    {
        if (_tabBars is null)
            return;

        var stacks = scene.Stacks.Select(ToTabBarStack).ToList();
        _tabBars.Apply(stacks, scene.TabBarEnabled, scene.TabBarHeight, ToColor(OutlineColor(scene)));
        if (scene.TabBarEnabled && stacks.Count > 0)
            _titleTimer?.Start();
        else
            _titleTimer?.Stop();
    });

    private static TabBarStack ToTabBarStack(StackBar stack) => new(
        stack.Slot,
        stack.Members.Select(w => new TabBarMember(w, WindowSnapshotReader.TitleOf(w))).ToList(),
        stack.ActiveIndex,
        stack.Scale,
        stack.DesktopId);

    // The dragged window is the focused one; the preview sits just below it.
    private void ShowPreview(OverlayScene scene) => Guard("updating the drop preview", () =>
    {
        if (_preview is null)
            return;

        if (scene.DropPreview is not { } rect)
        {
            _preview.Hide();
            return;
        }

        var radius = _os == OsFamily.Windows10
            ? 0
            : (int)Math.Round(PreviewRadiusDip * scene.Scale, MidpointRounding.AwayFromZero);
        _preview.Show(rect, scene.Selection?.Anchor ?? default, radius, scene.Scale, OutlineColor(scene));
    });

    private uint OutlineColor(OverlayScene scene) =>
        scene.Outline.Color ?? _accent?.Current ?? AccentColorReader.FallbackAccent;

    private void RefreshTitles()
    {
        if (_scene is { } scene && !_quitting)
            ShowTabBars(scene);
        else
            _titleTimer?.Stop();
    }

    // A new Windows theme or accent replaces a chosen hint colour: the line follows the accent again.
    private void OnAccentChanged(uint argb)
    {
        _flyout?.FollowSystemTheme();
        _panel?.SetAccent(ToColor(argb));
        _panel?.FollowAccent();
        if (_scene is { } scene && !_quitting)
        {
            ShowOutline(scene);
            ShowTabBars(scene);
            ShowPreview(scene);
        }
    }

    // Panel edits carry the whole settings record, so per-workspace flags changed by Super+Y must reach it first.
    private void KeepPanelFlagsInStep(CoreSettings settings)
    {
        if (_panel is null || SameFlags(_panel.Settings.SpaceTiling, settings.SpaceTiling))
            return;

        _panel.SetSettings(_panel.Settings with { SpaceTiling = settings.SpaceTiling });
    }

    private static bool SameFlags(IReadOnlyDictionary<string, bool> a, IReadOnlyDictionary<string, bool> b) =>
        a.Count == b.Count && a.All(pair => b.TryGetValue(pair.Key, out var value) && value == pair.Value);

    private void SaveNow()
    {
        _saveTimer?.Stop();
        if (_pendingSave is not { } settings || _store is null)
            return;

        _pendingSave = null;
        Save(settings);
    }

    // The manager already dropped flags of desktops that are gone, and only it knows the live desktop list.
    private void Save(CoreSettings settings)
    {
        var desktops = settings.SpaceTiling.Keys
            .Select(key => SpaceKey.TryParse(key, out var space) ? space.DesktopId : Guid.Empty)
            .Where(id => id != Guid.Empty)
            .ToHashSet();
        _store?.Save(settings, desktops);
    }

    private void StopAll()
    {
        _saveTimer?.Stop();
        _trayTimer?.Stop();
        _titleTimer?.Stop();
        _borderTimer?.Stop();
        Guard("stopping the activation pipe", () => _pipe?.Dispose());
        Guard("stopping the window manager", () => _host?.Dispose());
        HideOverlays();
        Guard("closing the overlays", () =>
        {
            _border?.Dispose();
            _preview?.Dispose();
            _tabBars?.Dispose();
        });
        _border = null;
        _preview = null;
        _tabBars = null;

        // The manager thread has stopped, so its settings are final; queued saves may never run otherwise.
        Guard("saving settings", () =>
        {
            var final = _manager?.View.Settings ?? _pendingSave;
            _pendingSave = null;
            if (final is not null)
                Save(final);
        });
        _taskbar?.Stop();
        Guard("removing the tray icon", () => _tray?.Dispose());
        Guard("closing the panel", () => _flyout?.Shutdown());
        Guard("stopping accent colour updates", () => _accent?.Dispose());
    }

    private void Crash(Exception ex)
    {
        _log.Error(Area, "startup failed; exiting", ex);
        if (!_quitting)
        {
            _quitting = true;
            StopAll();
        }

        Exit(ExitCrash);
    }

    private void Exit(int code)
    {
        if (_exited)
            return;

        _exited = true;
        ReleaseInstance();
        _log.Info(Area, $"exit {code}");
        _log.Dispose();
        // The generated Main ignores Application.Run's result.
        Environment.ExitCode = code;
        _app.Shutdown(code);
    }

    private void ObserveUnhandledExceptions()
    {
        // The failing operation is skipped and CDWM keeps running.
        _app.DispatcherUnhandledException += (_, e) =>
        {
            _log.Error(Area, "unhandled exception on the UI thread; operation skipped", e.Exception);
            e.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            _log.Error(Area, "unhandled exception; CDWM is going down", e.ExceptionObject as Exception);
            _taskbar?.Stop();
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            _log.Warn(Area, $"unobserved task exception ({e.Exception.InnerException?.GetType().Name})");
            e.SetObserved();
        };
    }

    private DispatcherTimer Timer(TimeSpan interval, Action tick, DispatcherPriority priority = DispatcherPriority.Background)
    {
        var timer = new DispatcherTimer(priority, _app.Dispatcher) { Interval = interval };
        timer.Tick += (_, _) => Guard("timer", tick);
        return timer;
    }

    private void Guard(string what, Action work)
    {
        try
        {
            work();
        }
        catch (Exception ex)
        {
            _log.Error(Area, $"{what} failed", ex);
        }
    }

    private static MediaColor ToColor(uint argb) =>
        MediaColor.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
}
