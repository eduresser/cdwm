using System.Diagnostics;
using System.Runtime.InteropServices;
using Cdwm.Core.Geometry;
using Cdwm.Core.Manager;
using Cdwm.Core.Settings;
using Cdwm.Core.Workspaces;
using Cdwm.Platform.Windows.Input;
using Cdwm.Platform.Windows.Interop;
using Cdwm.Platform.Windows.VirtualDesktops;
using Cdwm.Platform.Windows.Windowing;
using CoreSettings = Cdwm.Core.Settings.Settings;

namespace Cdwm.Platform.Windows.Hosting;

// Implemented by the app; the host calls it on the UI thread through the dispatcher it was given.
public interface IManagerUi
{
    void ApplyOverlays(OverlayScene scene);

    void HideOverlays();

    void SetTrayState(bool tilingOn, TrayDegradations degradations);

    void PersistSettings(CoreSettings settings);
}

// Runs on the manager's thread. Placement failures come back as events; UI work is posted to the dispatcher.
internal sealed class CommandExecutor
{
    private const string Area = "commands";
    private const int SlowCommandMs = 100;

    private readonly WindowPlacer _placer;
    private readonly WindowAnimator _animator;
    private readonly MinimumProbeWorker _minimumWorker;
    private readonly Focuser _focuser;
    private readonly VirtualDesktopService _desktops;
    private readonly ShellLauncher _launcher;
    private readonly SwitchFollowUp _switchFollowUp;
    private readonly IManagerUi _ui;
    private readonly Action<Action> _postToUi;
    private readonly Func<WindowId, string> _describe;
    private readonly ILog _log;

    public CommandExecutor(
        WindowPlacer placer,
        WindowAnimator animator,
        MinimumProbeWorker minimumWorker,
        Focuser focuser,
        VirtualDesktopService desktops,
        ShellLauncher launcher,
        SwitchFollowUp switchFollowUp,
        IManagerUi ui,
        Action<Action> postToUi,
        Func<WindowId, string> describe,
        ILog log)
    {
        _placer = placer;
        _animator = animator;
        _minimumWorker = minimumWorker;
        _focuser = focuser;
        _desktops = desktops;
        _launcher = launcher;
        _switchFollowUp = switchFollowUp;
        _ui = ui;
        _postToUi = postToUi;
        _describe = describe;
        _log = log;
    }

    // True when a reconcile snapshot must be collected: asked for by the manager, or a command failed.
    public bool Execute(IReadOnlyList<Command> commands, List<CoreEvent> followUps)
    {
        var reconcile = false;
        foreach (var command in commands)
        {
            var started = Stopwatch.GetTimestamp();
            try
            {
                reconcile |= ExecuteOne(command, followUps);
            }
            catch (Exception ex)
            {
                _log.Error(Area, $"{command.GetType().Name}{Target(command)} failed; requesting a reconcile", ex);
                reconcile = true;
            }

            // Every command should return at once; one that waits on an app holds every window back.
            var elapsedMs = (int)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            if (elapsedMs >= SlowCommandMs)
                _log.Warn("slow", $"{command.GetType().Name}{Target(command)} took {elapsedMs} ms");
        }

        return reconcile;
    }

    public void Activate(WindowId window) => _focuser.Focus(window);

    public void Close(WindowId window) => _placer.Close(window);

    public void HideOverlays() => PostToUi("hiding overlays", _ui.HideOverlays);

    private bool ExecuteOne(Command command, List<CoreEvent> followUps)
    {
        switch (command)
        {
            case PlaceWindow place:
                Place(place, followUps);
                break;
            case FocusWindowCommand focus:
                _focuser.Focus(focus.Window);
                _switchFollowUp.NoteFocusRequested(focus.Window);
                break;
            case RaiseWindow raise:
                _focuser.Raise(raise.Window);
                break;
            case CloseWindow close:
                _placer.Close(close.Window);
                break;
            case SetMaximized maximize:
                Report(maximize.Window, _placer.SetMaximized(maximize.Window, maximize.Maximized), followUps);
                break;
            case RunDesktopPlan plan:
                RunPlan(plan);
                break;
            case UpdateOverlays { Model: OverlayScene scene }:
                PostToUi("updating overlays", () => _ui.ApplyOverlays(scene));
                break;
            case UpdateOverlays overlays:
                _log.Warn(Area, $"overlay model {overlays.Model.GetType().Name} is not supported");
                break;
            case LaunchApp launch:
                _launcher.Launch(launch.Kind, launch.Overrides);
                break;
            case SetTrayState tray:
                PostToUi("updating the tray", () => _ui.SetTrayState(tray.TilingOn, tray.Degradations));
                break;
            case PersistSettings persist:
                _desktops.AnimationsOn = persist.Settings.AnimationsOn;
                PostToUi("saving settings", () => _ui.PersistSettings(persist.Settings));
                break;
            case ProbeMinimum probe:
                _minimumWorker.Enqueue(probe.Window, probe.VisibleFrame);
                break;
            case CollectReconcileSnapshot:
                return true;
            default:
                _log.Warn(Area, $"unknown command {command.GetType().Name}");
                break;
        }

        return false;
    }

    private void Place(PlaceWindow place, List<CoreEvent> followUps)
    {
        if (place is { Animate: true, RestoreFirst: false, DurationMs: > 0 } && WindowAnimator.EffectsOn() &&
            _animator.Animate(place.Window, place.VisibleFrame, place.DurationMs))
            return;

        _animator.Cancel(place.Window);
        Report(place.Window, _placer.Place(place.Window, place.VisibleFrame, place.RestoreFirst), followUps);
    }

    // Other failures are already logged by the placer; the reconcile corrects whatever they left.
    private static void Report(WindowId window, PlacementError? error, List<CoreEvent> followUps)
    {
        if (error is PlacementError.AccessDenied or PlacementError.WindowGone)
            followUps.Add(new PlacementFailed(window, error.Value));
    }

    // The desktop thread runs plans in order; the poller re-reads the layout when the service says it may have changed.
    private void RunPlan(RunDesktopPlan command)
    {
        _desktops.ExecuteAsync(command.Plan, window => _focuser.Focus(window), PlaceInPlan).ContinueWith(
            task =>
            {
                if (task.IsFaulted)
                    _log.Error(Area, $"desktop plan of {command.Plan.Ops.Count} steps failed", task.Exception);
                else if (!task.Result)
                    _log.Warn(Area, $"desktop plan of {command.Plan.Ops.Count} steps did not complete");

                if (command.ThenLaunch is { } kind)
                    _launcher.Launch(kind, Cdwm.Core.Input.LaunchOverrides.None);
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    // Runs on the desktop thread, between moving the window and switching to its desktop: no slide, it is off screen.
    private void PlaceInPlan(PlaceWindowOp place)
    {
        try
        {
            _animator.Cancel(place.Window);
            _placer.Place(place.Window, place.VisibleFrame, place.RestoreFirst);
        }
        catch (Exception ex)
        {
            _log.Error(Area, $"placing moved window {place.Window} inside the desktop plan failed", ex);
        }
    }

    private void PostToUi(string what, Action work)
    {
        _postToUi(() =>
        {
            try
            {
                work();
            }
            catch (Exception ex)
            {
                _log.Error(Area, $"{what} failed", ex);
            }
        });
    }

    private string Target(Command command) => command switch
    {
        PlaceWindow c => " for " + _describe(c.Window),
        FocusWindowCommand c => " for " + _describe(c.Window),
        RaiseWindow c => " for " + _describe(c.Window),
        CloseWindow c => " for " + _describe(c.Window),
        SetMaximized c => " for " + _describe(c.Window),
        _ => string.Empty,
    };
}
