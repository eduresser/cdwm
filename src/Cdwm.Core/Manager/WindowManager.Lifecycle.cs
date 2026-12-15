using Cdwm.Core.Geometry;
using Cdwm.Core.Input;
using Cdwm.Core.Settings;
using Cdwm.Core.Tiling;
using Cdwm.Core.Tiling.Navigation;
using Cdwm.Core.Tiling.Sizing;
using Cdwm.Core.Windows;
using Cdwm.Core.Workspaces;
using CoreSettings = Cdwm.Core.Settings.Settings;

namespace Cdwm.Core.Manager;

public sealed partial class WindowManager
{
    private readonly Dictionary<WindowId, Departure> _departures = [];

    // A window sent to a desktop its plan creates, held in its own space until that desktop's id is known.
    private sealed class Departure(SpaceKey holding)
    {
        public SpaceKey Holding { get; } = holding;

        public Guid? Reported { get; set; }
    }

    private void OnStartup(Startup s)
    {
        _monitors = s.Monitors;
        _layout = s.Layout;
        _caps = s.Capabilities;
        _policy.ObserveLayout(s.Layout);
        _started = true;

        // Bottom to top, each window splits the one below it, so the topmost ends most recent.
        foreach (var snapshot in s.BottomToTop)
        {
            Guid? desktop = s.DesktopOf.TryGetValue(snapshot.Id, out var d) ? d : null;
            if (Arrive(snapshot, desktop) is { Unmanaged: false } tracked && !SpaceOf(tracked).IsMinimized(tracked.Id))
                Touch(tracked);
        }

        if (s.Foreground is { } foreground && Registry.Get(foreground) is { Unmanaged: false } focused)
            Touch(focused);
        _foreground = s.Foreground;

        ArmReconcile();
        RelayoutVisible();
    }

    private void OnShown(WindowSnapshot snapshot, Guid? desktop) => Arrive(snapshot, desktop);

    private TrackedWindow? Arrive(WindowSnapshot snapshot, Guid? desktop)
    {
        var id = snapshot.Id;
        if (Registry.Get(id) is { } known)
        {
            known.Snapshot = snapshot;
            if (known.Unmanaged && !known.Denied)
                return Reclassify(known, desktop);
            if (desktop is { } moved)
                OnDesktopOfWindow(id, moved);
            return known;
        }

        if (CloakInterpreter.Interpret(snapshot.Cloak) == CloakMeaning.Hidden)
            return null;

        // Shell-cloaked with no desktop: a suspended Store app, not a window of another desktop. It arrives again
        // when it is shown.
        if (CloakInterpreter.Interpret(snapshot.Cloak) == CloakMeaning.OtherDesktop && desktop is null)
            return null;

        var tracked = Registry.Add(snapshot, _classifier.Classify(snapshot));
        if (tracked.Classification.Disposition == WindowDisposition.Ignore)
            return tracked;

        Manage(tracked, desktop);
        return tracked;
    }

    // An ignored window may become eligible once it has a caption or a title (apps that show early).
    private TrackedWindow Reclassify(TrackedWindow tracked, Guid? desktop)
    {
        tracked.Classification = _classifier.Classify(tracked.Snapshot);
        if (tracked.Classification.Disposition != WindowDisposition.Ignore)
            Manage(tracked, desktop);
        return tracked;
    }

    private void Manage(TrackedWindow tracked, Guid? desktop)
    {
        var snapshot = tracked.Snapshot;
        var id = tracked.Id;
        tracked.Frame = snapshot.VisibleFrame;
        if (snapshot.DeclaredLimits is { } limits)
            _constraints.SetDeclared(id, limits.Min, limits.Max);

        var key = new SpaceKey(ResolveDesktop(desktop), MonitorFor(snapshot.VisibleFrame)?.Id ?? "");
        tracked.Space = key;
        var space = SpaceFor(key);
        var area = AreaOf(key);
        var tiles = tracked.Classification.Disposition == WindowDisposition.Tile && space.TilingEnabled;
        tracked.Fullscreen = WindowClassifier.IsFullscreen(snapshot);

        if (snapshot.IsMinimized || tracked.Fullscreen)
        {
            // Out of the tree until it comes back; a fresh memory makes it tile on return.
            if (tiles)
                space.Restore[id] = RestoreMemory.Fresh(key);
            else
                space.Floating.Add(id);
            if (snapshot.IsMinimized)
                space.Minimize(id);
            else
                space.Maximize(id);
        }
        else if (tiles)
        {
            UnmaximizeOthers(space, id);
            space.Tree.Insert(id, space.Anchor(id), area);
            if (snapshot.IsMaximized)
                _out.RestoreFirst(id);
            Relayout(key);
        }
        else
        {
            space.Floating.Add(id);
            if (snapshot.IsMaximized)
                space.Maximize(id);
            else
                FirstFloat(tracked, space, area);
        }

        var launched = _launchedAt is { } at && _time.GetUtcNow() - at <= LaunchActivationWindow
            && !snapshot.IsOwnProcess && !snapshot.IsMinimized && key.DesktopId == CurrentDesktop;
        if (launched)
            _launchedAt = null;

        var reportedActive = _pendingForeground == id;
        if (reportedActive)
        {
            _pendingForeground = null;
            _foreground = id;
            Touch(tracked);
        }

        // Windows may report a new window active without giving it the keyboard: ask again once it is placed.
        if (launched || reportedActive)
            Emit(new FocusWindowCommand(id));
    }

    private static readonly TimeSpan LaunchActivationWindow = TimeSpan.FromSeconds(5);

    private void FirstFloat(TrackedWindow tracked, Space space, Rect area)
    {
        var frame = tracked.Frame;
        var size = FloatingSize.First(frame.Size, _constraints.Of(tracked.Id), area);
        var rect = frame;
        if (size != frame.Size && !area.IsEmpty)
        {
            var x = Math.Clamp(frame.Center.X - size.Width / 2, area.X, Math.Max(area.X, area.Right - size.Width));
            var y = Math.Clamp(frame.Center.Y - size.Height / 2, area.Y, Math.Max(area.Y, area.Bottom - size.Height));
            rect = new Rect(x, y, size.Width, size.Height);
            Place(tracked.Id, rect);
        }

        space.FloatingRects.Remember(tracked.Id, rect);
    }

    private Guid ResolveDesktop(Guid? desktop) =>
        desktop is { } id && IsKnownDesktop(id) ? id : CurrentDesktop;

    private Space SpaceOf(TrackedWindow tracked) => SpaceFor(tracked.Space!.Value);

    private void Touch(TrackedWindow tracked)
    {
        SpaceOf(tracked).Focus.Touch(tracked.Id);
        tracked.FocusStamp = ++_focusStamp;
        _focused = tracked.Id;
    }

    // Full-screen windows (games, presentations) are left alone: restoring them would not leave full screen.
    private void UnmaximizeOthers(Space space, WindowId except)
    {
        var area = AreaOf(space.Key);
        var changed = false;
        foreach (var other in Registry.In(space.Key).ToList())
        {
            if (other.Id == except || !space.IsMaximized(other.Id) || other.Fullscreen
                || other.Classification.Disposition != WindowDisposition.Tile)
            {
                continue;
            }

            space.Unmaximize(other.Id, area);
            if (space.Tree.LeafOf(other.Id) is not null)
                _out.RestoreFirst(other.Id);
            else
                Emit(new SetMaximized(other.Id, false));
            changed = true;
        }

        if (changed)
            Relayout(space.Key);
    }

    private void Depart(WindowId id)
    {
        if (Registry.Get(id) is not { } tracked)
            return;

        if (_drag?.Window == id)
            CancelDrag();

        if (tracked.Space is { } key && _spaces.TryGetValue(key, out var space))
        {
            space.Remove(id);
            Relayout(key);
        }

        ForgetDeparture(id);
        Registry.Remove(id);
        _constraints.Remove(id);
        _gate.Remove(id);
        _timers.CancelWindow(id);
        ForgetPlacements(id);
        if (_focused == id)
            _focused = null;
        if (_pendingForeground == id)
            _pendingForeground = null;
    }

    private void OnCloakChanged(WindowSnapshot snapshot, Guid? desktop)
    {
        if (CloakInterpreter.Interpret(snapshot.Cloak) == CloakMeaning.Hidden)
        {
            Depart(snapshot.Id);
            return;
        }

        // Every window of a desktop switched away from is shell-cloaked too: only a reported desktop is a move.
        Arrive(snapshot, desktop);
    }

    private void OnTitleChanged(WindowSnapshot snapshot, Guid? desktop)
    {
        if (Registry.Get(snapshot.Id) is { Unmanaged: false } known)
        {
            known.Snapshot = snapshot;
            return;
        }

        // Some apps show their window before it is ready and only then set its title: look at it again.
        Arrive(snapshot, desktop);
    }

    private void OnDesktopOfWindow(WindowId id, Guid desktop)
    {
        if (Registry.Get(id) is not { Space: { } key } tracked)
            return;

        // The desktop a move created is reported before the layout lists it; the layout resolves it when it does.
        if (_departures.TryGetValue(id, out var departure) && !IsKnownDesktop(desktop))
        {
            departure.Reported = desktop;
            return;
        }

        var target = ResolveDesktop(desktop);
        if (_drag is { } drag && drag.Window == id)
        {
            drag.MovedToDesktop = target;
            return;
        }

        if (target == key.DesktopId)
            return;

        Relocate(tracked, key with { DesktopId = target }, null);
    }

    private bool IsKnownDesktop(Guid desktop) => _layout.Desktops.Any(d => d.Id == desktop);

    private void ForgetDeparture(WindowId id)
    {
        if (!_departures.Remove(id, out var departure))
            return;
        _spaces.Remove(departure.Holding);
        _dirty.Remove(departure.Holding);
    }

    private void ResolveDepartures()
    {
        foreach (var (id, departure) in _departures.ToList())
        {
            if (departure.Reported is { } reported && IsKnownDesktop(reported))
                OnDesktopOfWindow(id, reported);
        }
    }

    // The window keeps its state (floating, minimized, maximized) and is inserted fresh into the new space.
    private void Relocate(TrackedWindow tracked, SpaceKey target, Direction? from, bool keepFrame = false)
    {
        var id = tracked.Id;
        var oldKey = tracked.Space!.Value;
        var old = SpaceFor(oldKey);
        var minimized = old.IsMinimized(id);
        var maximized = old.IsMaximized(id);
        var userFloated = old.TilingEnabled && old.Floating.Contains(id);
        var inHistory = old.Focus.IndexOf(id) >= 0;
        var oldArea = AreaOf(oldKey);
        old.Remove(id);
        Relayout(oldKey);
        ForgetDeparture(id);

        tracked.Space = target;
        var space = SpaceFor(target);
        var area = AreaOf(target);
        if (inHistory)
            space.Focus.Touch(id);

        var tiles = tracked.Classification.Disposition == WindowDisposition.Tile && space.TilingEnabled && !userFloated;
        if (minimized || maximized)
        {
            if (tiles)
                space.Restore[id] = RestoreMemory.Fresh(target);
            else
                space.Floating.Add(id);
            if (minimized)
                space.Minimize(id);
            if (maximized)
                space.Maximize(id);
            return;
        }

        if (tiles)
        {
            space.Tree.Insert(id, space.Anchor(id), area, from);
            Relayout(target);
            return;
        }

        space.Floating.Add(id);
        var rect = tracked.Frame;
        if (!keepFrame && target.MonitorId != oldKey.MonitorId && !area.IsEmpty)
        {
            rect = rect.Offset(area.X - oldArea.X, area.Y - oldArea.Y);
            Place(id, rect);
        }

        space.FloatingRects.Remember(id, rect);
    }

    private void OnForeground(WindowSnapshot? snapshot)
    {
        if (snapshot is null)
            return;

        var id = snapshot.Id;
        var tracked = Registry.Get(id);
        if (tracked is null)
        {
            // Windows often activates a new window before reporting it shown, sometimes before it is even visible
            // (Windows 10 consoles), so it cannot be judged yet: it gets the focus if it arrives as a managed window.
            if (!snapshot.IsOwnProcess)
                _pendingForeground = id;
            if (_focusFilter.IsRealFocus(snapshot))
                _foreground = id;

            return;
        }

        // Menus, panels and windows CosmicDWM cannot manage keep the selection, the outline and any mode.
        if (tracked.Unmanaged)
            return;

        _foreground = id;
        _pendingForeground = null;
        var space = SpaceOf(tracked);
        if (space.IsMinimized(id))
            return;

        Touch(tracked);
        Selection.Clear(space);
        if (space.Tree.LeafOf(id) is { Stack: { } stack } leaf)
            space.Tree.SetStackActive(leaf, stack.Windows.IndexOf(id));

        if (tracked.Classification.Disposition == WindowDisposition.Tile && !tracked.Fullscreen)
            UnmaximizeOthers(space, id);
    }

    private void OnMinimizeStarted(WindowId id)
    {
        if (Registry.Get(id) is not { Space: { } key } tracked)
            return;

        SpaceOf(tracked).Minimize(id);
        Relayout(key);
    }

    private void OnMinimizeEnded(WindowSnapshot snapshot, Guid? desktop)
    {
        if (Registry.Get(snapshot.Id) is not { Space: { } key } tracked)
        {
            Arrive(snapshot, desktop);
            return;
        }

        tracked.Snapshot = snapshot;
        var space = SpaceOf(tracked);
        space.Unminimize(tracked.Id, AreaOf(key));
        if (space.Tree.LeafOf(tracked.Id) is not null)
            UnmaximizeOthers(space, tracked.Id);
        Relayout(key);
        if (desktop is { } moved)
            OnDesktopOfWindow(tracked.Id, moved);
    }

    private void OnMaximizeChanged(WindowSnapshot snapshot)
    {
        if (Registry.Get(snapshot.Id) is not { Space: { } key } tracked)
            return;

        // Snap maximizes as the loop ends, sometimes before the end event arrives.
        if (_drag?.Window == tracked.Id)
        {
            FinishDrag();
            if (tracked.Space is not { } settled)
                return;
            key = settled;
        }

        tracked.Snapshot = snapshot;
        if (snapshot.IsMinimized || OverrideSnap(tracked, snapshot.IsMaximized, snapshot.VisibleFrame))
            return;

        var id = tracked.Id;
        var space = SpaceOf(tracked);
        var fullscreen = WindowClassifier.IsFullscreen(snapshot);
        if (snapshot.IsMaximized || fullscreen)
        {
            tracked.Fullscreen = fullscreen;
            if (!space.IsMaximized(id))
            {
                space.Maximize(id);
                Relayout(key);
            }

            return;
        }

        tracked.Fullscreen = false;
        tracked.Frame = snapshot.VisibleFrame;
        if (!space.IsMaximized(id))
            return;

        space.Unmaximize(id, AreaOf(key));
        if (space.Tree.LeafOf(id) is not null)
            UnmaximizeOthers(space, id);
        Relayout(key);
    }

    private void OnPlacementFailed(WindowId id, PlacementError error)
    {
        switch (error)
        {
            case PlacementError.WindowGone:
                Depart(id);
                break;
            case PlacementError.AccessDenied when Registry.Get(id) is { Space: { } key } tracked:
                // UIPI: a higher-integrity window cannot be moved, so it leaves the layout for good.
                _log.Warn(Area, $"Placement denied for {tracked.Snapshot.ProcessName} ({tracked.Snapshot.ClassName}); window unmanaged.");
                if (_drag?.Window == id)
                    CancelDrag();
                SpaceOf(tracked).Remove(id);
                ForgetDeparture(id);
                tracked.Space = null;
                tracked.Denied = true;
                _gate.Remove(id);
                _timers.CancelWindow(id);
                ForgetPlacements(id);
                if (_focused == id)
                    _focused = null;
                Relayout(key);
                break;
            case PlacementError.Other:
                _log.Warn(Area, $"Placement of window {id.Value} failed.");
                break;
        }
    }

    private void OnDesktopsChanged(DesktopLayout layout, DesktopCapabilities caps)
    {
        var previous = CurrentDesktop;
        _layout = layout;
        _caps = caps;
        _policy.ObserveLayout(layout);

        if (layout.Current is not null)
        {
            DropVanishedDesktops(layout);
            PruneSavedFlags(layout);
            ResolveDepartures();
        }

        if (_switchingFrom is { } from && layout.Current is not null && CurrentDesktop != from)
        {
            _switchingFrom = null;
            _timers.Cancel(new TimerKey(TimerKind.DesktopSwitch));
        }

        if (CurrentDesktop == previous)
            return;

        // Windows' own slide is the animation of a switch: the spaces it shows are laid out at once.
        foreach (var key in _dirty.Where(k => k.DesktopId == CurrentDesktop).ToList())
        {
            _shownBySwitch.UnionWith(SpaceFor(key).Tree.Windows);
            Relayout(key);
        }
        Refocus();
        _timers.Arm(new TimerKey(TimerKind.DesktopSettle), _time.GetUtcNow() + _options.DesktopSettle);
    }

    // Their windows move to another desktop in Windows; until that is reported they join the desktop on screen.
    private void DropVanishedDesktops(DesktopLayout layout)
    {
        var alive = layout.Desktops.Select(d => d.Id).ToHashSet();
        var holding = _departures.Values.Select(d => d.Holding).ToHashSet();
        foreach (var key in _spaces.Keys.Where(k => !alive.Contains(k.DesktopId) && !holding.Contains(k)).ToList())
        {
            MoveAllWindows(key, key with { DesktopId = CurrentDesktop });
            _spaces.Remove(key);
            _dirty.Remove(key);
        }
    }

    private void PruneSavedFlags(DesktopLayout layout)
    {
        var pruned = SpacePruning.Prune(_settings.SpaceTiling, layout.Desktops.Select(d => d.Id).ToHashSet());
        if (pruned.Count == _settings.SpaceTiling.Count)
            return;

        _settings = _settings with { SpaceTiling = pruned };
        Emit(new PersistSettings(_settings));
    }

    // Least recently focused first, so the most recent window ends focused in the target space.
    private void MoveAllWindows(SpaceKey from, SpaceKey to)
    {
        foreach (var tracked in Registry.In(from).OrderBy(w => w.FocusStamp).ToList())
            Relocate(tracked, to, null);
    }

    private void Refocus()
    {
        var desktop = CurrentDesktop;
        if (_foreground is { } foreground && Registry.Get(foreground)?.Space?.DesktopId == desktop)
            return;

        TrackedWindow? best = null;
        foreach (var tracked in Registry.All)
        {
            if (tracked.Space is not { } key || key.DesktopId != desktop || !_spaces.TryGetValue(key, out var space)
                || space.Focus.IndexOf(tracked.Id) < 0 || space.IsMinimized(tracked.Id))
            {
                continue;
            }

            if (best is null || tracked.FocusStamp > best.FocusStamp)
                best = tracked;
        }

        if (best is not null)
            Emit(new FocusWindowCommand(best.Id));
    }

    private void OnMonitorsChanged(IReadOnlyList<MonitorInfo> monitors)
    {
        var old = _monitors;
        _monitors = monitors;

        foreach (var before in old)
        {
            var after = monitors.FirstOrDefault(m => m.Id == before.Id);
            if (after is null || (after.WorkArea == before.WorkArea && after.Dpi == before.Dpi))
                continue;

            if (after.Dpi != before.Dpi)
            {
                foreach (var tracked in Registry.All.Where(w => w.Space?.MonitorId == after.Id))
                    _constraints.InvalidateDpi(tracked.Id);
            }

            foreach (var key in _spaces.Keys.Where(k => k.MonitorId == after.Id).ToList())
                Relayout(key);
        }

        if (PrimaryMonitor() is not { } fallback)
            return;

        var gone = old.Where(m => monitors.All(n => n.Id != m.Id)).Select(m => m.Id).ToHashSet();
        foreach (var key in _spaces.Keys.Where(k => gone.Contains(k.MonitorId)).ToList())
        {
            MoveAllWindows(key, key with { MonitorId = fallback.Id });
            _spaces.Remove(key);
            _dirty.Remove(key);
        }
    }

    private void OnSettingsChanged(CoreSettings settings)
    {
        var normalized = SettingsRules.Normalize(settings);
        _settings = normalized;
        Emit(new PersistSettings(normalized));
        RelayoutVisible();
    }

    private void ToggleTiling()
    {
        var key = SpaceOnScreenKey();
        if (Monitor(key.MonitorId) is null)
            return;

        var space = SpaceFor(key);
        var area = AreaOf(key);
        var on = !space.TilingEnabled;
        space.SetTiling(on, area, w => Registry.Get(w)?.Classification.Disposition != WindowDisposition.Tile);
        if (on)
        {
            Relayout(key);
        }
        else
        {
            foreach (var window in space.Floating)
            {
                if (!space.IsMinimized(window) && !space.IsMaximized(window) && space.FloatingRects.TryGet(window, out var rect))
                    Place(window, rect);
            }
        }

        // Only flags that differ from the default are kept, so changing the default later still applies.
        var flags = new Dictionary<string, bool>(_settings.SpaceTiling, StringComparer.Ordinal);
        if (on == _settings.DefaultTiling)
            flags.Remove(key.ToSettingsKey());
        else
            flags[key.ToSettingsKey()] = on;
        _settings = _settings with { SpaceTiling = flags };
        Emit(new PersistSettings(_settings));
    }
}
