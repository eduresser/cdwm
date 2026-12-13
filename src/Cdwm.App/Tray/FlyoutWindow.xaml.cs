using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Cdwm.App.Panel;
using Cdwm.Core.Manager;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;
using CoreRect = Cdwm.Core.Geometry.Rect;

namespace Cdwm.App.Tray;

// UI thread only. Created once and hidden/shown; Shutdown() really closes it.
public partial class FlyoutWindow : FluentWindow
{
    private const double GapDip = 12;
    private const double PanelWidthDip = 360;

    // The click on the tray icon that dismissed the panel must not reopen it a moment later.
    private const long ReopenGuardMs = 300;

    private readonly TrayPanelViewModel _viewModel;
    private readonly Func<CoreRect?> _iconRect;
    private readonly Func<IReadOnlyList<MonitorInfo>> _monitors;
    private readonly Action<string>? _log;

    private long _hiddenAtMs = long.MinValue / 2;
    private bool _closing;
    private bool _positioning;
    private int _pins;

    public FlyoutWindow(
        TrayPanelViewModel viewModel,
        Func<CoreRect?> iconRect,
        Func<IReadOnlyList<MonitorInfo>> monitors,
        Action<string>? log = null)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ArgumentNullException.ThrowIfNull(iconRect);
        ArgumentNullException.ThrowIfNull(monitors);
        _viewModel = viewModel;
        _iconRect = iconRect;
        _monitors = monitors;
        _log = log;

        InitializeComponent();
        DataContext = viewModel;
        ApplicationThemeManager.Changed += OnThemeChanged;
        FollowSystemTheme();
    }

    public bool IsOpen => IsVisible;

    // While pinned (a dialog of the panel is open) losing the focus does not hide the panel.
    public IDisposable Pin()
    {
        _pins++;
        return new Unpin(this);
    }

    // Left click / keyboard activation of the tray icon.
    public void Toggle()
    {
        try
        {
            if (IsVisible)
            {
                HidePanel();
                return;
            }

            if (Environment.TickCount64 - _hiddenAtMs < ReopenGuardMs)
                return;

            ShowPanel();
        }
        catch (Exception ex)
        {
            Log("toggling the panel", ex);
        }
    }

    // Menu "Open", the Start menu shortcut and a second launch.
    public void ShowPanel()
    {
        try
        {
            FollowSystemTheme();
            if (!IsVisible)
            {
                new WindowInteropHelper(this).EnsureHandle();
                Reposition(MeasuredHeightDip());
                Show();
            }

            Activate();
            Focus();
        }
        catch (Exception ex)
        {
            Log("showing the panel", ex);
        }
    }

    public void HidePanel()
    {
        if (!IsVisible)
            return;

        try
        {
            // Commits a half-typed number or colour before the panel goes away.
            FocusManager.SetFocusedElement(this, null);
            Keyboard.ClearFocus();
            Hide();
        }
        catch (Exception ex)
        {
            Log("hiding the panel", ex);
        }
        finally
        {
            _hiddenAtMs = Environment.TickCount64;
        }
    }

    public void Shutdown()
    {
        _closing = true;
        ApplicationThemeManager.Changed -= OnThemeChanged;
        try
        {
            // The watcher only knows panels that were shown at least once.
            if (IsLoaded)
                SystemThemeWatcher.UnWatch(this);
            Close();
        }
        catch (Exception ex)
        {
            Log("closing the panel", ex);
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        try
        {
            SystemThemeWatcher.Watch(this, WindowBackdropType.Acrylic, true);
        }
        catch (Exception ex)
        {
            Log("watching the system theme", ex);
        }
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        if (_pins == 0)
            HidePanel();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            HidePanel();
            e.Handled = true;
            return;
        }

        base.OnPreviewKeyDown(e);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_closing)
        {
            e.Cancel = true;
            HidePanel();
            return;
        }

        base.OnClosing(e);
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        if (IsVisible && sizeInfo.HeightChanged && !_positioning)
            Reposition(ActualHeight);
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        if (IsVisible)
            Dispatcher.BeginInvoke(() => Reposition(ActualHeight));
    }

    // App-wide: the tab bars use the same theme resources, so this also runs before the panel is ever shown.
    public void FollowSystemTheme()
    {
        try
        {
            if (!ApplicationThemeManager.IsAppMatchesSystem())
                ApplicationThemeManager.ApplySystemTheme(true);
            _viewModel.SetAccent(ApplicationAccentColorManager.SystemAccent);
        }
        catch (Exception ex)
        {
            Log("following the system theme", ex);
        }
    }

    private void OnThemeChanged(ApplicationTheme theme, Color accent)
    {
        try
        {
            _viewModel.SetAccent(ApplicationAccentColorManager.SystemAccent);
        }
        catch (Exception ex)
        {
            Log("applying the accent colour", ex);
        }
    }

    private double MeasuredHeightDip()
    {
        Scroller.Measure(new Size(PanelWidthDip, double.PositiveInfinity));
        return Scroller.DesiredSize.Height;
    }

    private void Reposition(double heightDip)
    {
        if (_positioning)
            return;

        _positioning = true;
        try
        {
            var monitors = _monitors();
            var icon = _iconRect();
            var monitor = FlyoutPlacement.MonitorFor(icon, monitors);
            if (monitor is null)
            {
                _log?.Invoke("panel: no monitor reported; leaving the panel where it is");
                return;
            }

            var monitorScale = monitor.Dpi / 96.0;
            var maxHeightDip = Math.Max(120, (monitor.WorkArea.Height / monitorScale) - (2 * GapDip));
            MaxHeight = maxHeightDip;

            var widthPx = (int)Math.Round(PanelWidthDip * monitorScale);
            var heightPx = (int)Math.Round(Math.Min(heightDip, maxHeightDip) * monitorScale);
            var gapPx = (int)Math.Round(GapDip * monitorScale);
            var origin = FlyoutPlacement.Place(icon, monitor, widthPx, heightPx, gapPx);

            // Left/Top are DIPs of the DPI the window currently has; OnDpiChanged re-runs this after a monitor change.
            var current = VisualTreeHelper.GetDpi(this);
            Left = origin.X / current.DpiScaleX;
            Top = origin.Y / current.DpiScaleY;
        }
        catch (Exception ex)
        {
            Log("positioning the panel", ex);
        }
        finally
        {
            _positioning = false;
        }
    }

    private void Log(string what, Exception ex) =>
        _log?.Invoke($"panel: {what} failed: {ex.GetType().Name}: {ex.Message}");

    private sealed class Unpin(FlyoutWindow window) : IDisposable
    {
        private bool _done;

        public void Dispose()
        {
            if (_done)
                return;

            _done = true;
            window._pins--;
        }
    }
}

// Physical pixels throughout.
internal static class FlyoutPlacement
{
    private enum TaskbarEdge
    {
        Bottom,
        Top,
        Left,
        Right,
    }

    public static MonitorInfo? MonitorFor(CoreRect? icon, IReadOnlyList<MonitorInfo> monitors)
    {
        if (monitors.Count == 0)
            return null;

        if (icon is { } rect)
        {
            var (cx, cy) = Centre(rect);
            foreach (var monitor in monitors)
            {
                var b = monitor.Bounds;
                if (cx >= b.X && cx < b.Right && cy >= b.Y && cy < b.Bottom)
                    return monitor;
            }
        }

        return monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];
    }

    // Next to the icon on the taskbar's side of the work area, clamped inside it; bottom-right corner without an icon.
    public static (int X, int Y) Place(CoreRect? icon, MonitorInfo monitor, int width, int height, int gap)
    {
        var work = monitor.WorkArea;
        int x, y;
        if (icon is not { } rect)
        {
            x = work.Right - width - gap;
            y = work.Bottom - height - gap;
        }
        else
        {
            var (cx, cy) = Centre(rect);
            switch (EdgeOf(rect, monitor))
            {
                case TaskbarEdge.Top:
                    x = cx - (width / 2);
                    y = work.Y + gap;
                    break;
                case TaskbarEdge.Left:
                    x = work.X + gap;
                    y = cy - (height / 2);
                    break;
                case TaskbarEdge.Right:
                    x = work.Right - width - gap;
                    y = cy - (height / 2);
                    break;
                default:
                    x = cx - (width / 2);
                    y = work.Bottom - height - gap;
                    break;
            }
        }

        return (Clamp(x, work.X + gap, work.Right - width - gap), Clamp(y, work.Y + gap, work.Bottom - height - gap));
    }

    private static TaskbarEdge EdgeOf(CoreRect icon, MonitorInfo monitor)
    {
        var work = monitor.WorkArea;
        var (cx, cy) = Centre(icon);
        if (cy >= work.Bottom)
            return TaskbarEdge.Bottom;
        if (cy < work.Y)
            return TaskbarEdge.Top;
        if (cx < work.X)
            return TaskbarEdge.Left;
        if (cx >= work.Right)
            return TaskbarEdge.Right;

        // Auto-hidden taskbar: the work area covers it, so pick the monitor edge nearest the icon.
        var b = monitor.Bounds;
        var distances = new[] { (b.Bottom - cy, TaskbarEdge.Bottom), (cy - b.Y, TaskbarEdge.Top), (cx - b.X, TaskbarEdge.Left), (b.Right - cx, TaskbarEdge.Right) };
        return distances.MinBy(d => d.Item1).Item2;
    }

    private static (int X, int Y) Centre(CoreRect rect) => (rect.X + (rect.Width / 2), rect.Y + (rect.Height / 2));

    // A panel bigger than the work area keeps its top/left edge visible.
    private static int Clamp(int value, int min, int max) => max < min ? min : Math.Clamp(value, min, max);
}
