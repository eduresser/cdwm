using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Cdwm.Core.Geometry;
using Cdwm.Core.Manager;
using Cdwm.Core.Overlays;
using Cdwm.Platform.Windows.Overlays;
using CorePoint = Cdwm.Core.Geometry.Point;
using CoreRect = Cdwm.Core.Geometry.Rect;

namespace Cdwm.App.TabBar;

public sealed record TabView(string Title, ImageSource? Icon);

// A never-activated tool popup that is not in Alt+Tab or the taskbar. Plans are physical pixels; they are drawn in
// this window's own DIPs. UI thread only.
public sealed partial class TabBarWindow : UserControl, IDisposable
{
    private const string Area = "tab bar";
    private const int WS_POPUP = unchecked((int)0x80000000);
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WM_MOUSEACTIVATE = 0x0021;
    private const int MA_NOACTIVATE = 3;
    private const double ScrollStepDip = 48;
    private const double ArrowWidthDip = 24;
    private const double IconDip = 16;
    private const double UnderlineDip = 2;
    private const double SeparatorHeightDip = 16;

    // Physical pixels: the window below has a system border line inside its frame. The bar stays inside the side lines,
    // so its edges line up with the window's inner area.
    private const int NativeBorder = 1;

    // The bar reaches this far down behind the window, so the window's rounded top corners show the bar, not the
    // desktop. Windows 11 rounds them by 8 DIPs.
    private const double UnderlapDip = 8;

    // Windows' desktop-switch overlay can swallow the first paint of a window shown while it closes.
    private static readonly TimeSpan LateRepaint = TimeSpan.FromMilliseconds(400);

    private readonly ILog _log;
    private readonly HwndSource _source;
    private readonly DispatcherTimer _repaint;
    private TabBarPlan? _plan;
    private Brush? _highlight;
    private IReadOnlyList<TabView> _tabs = [];
    private int _viewOffset;
    private CoreRect _bar;
    private WindowId _anchor;
    private Press? _press;
    private bool _disposed;

    public TabBarWindow(Geometry stackGlyph, ILog log)
    {
        ArgumentNullException.ThrowIfNull(stackGlyph);
        ArgumentNullException.ThrowIfNull(log);
        _log = log;

        InitializeComponent();
        StackGlyph.Data = stackGlyph;
        StackHandle.MouseLeftButtonDown += OnHandleDown;
        Strip.MouseWheel += OnWheel;
        ScrollLeft.Click += (_, _) => ScrollBy(-ScrollStep());
        ScrollRight.Click += (_, _) => ScrollBy(ScrollStep());

        _source = new HwndSource(new HwndSourceParameters("CosmicDWM tab bar")
        {
            WindowStyle = WS_POPUP,
            ExtendedWindowStyle = WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE,
            Width = 1,
            Height = 1,
            RestoreFocusMode = RestoreFocusMode.None,
        });
        _source.AddHook(WndProc);
        _source.DpiChanged += OnDpiChanged;
        _source.RootVisual = this;

        _repaint = new DispatcherTimer { Interval = LateRepaint };
        _repaint.Tick += (_, _) =>
        {
            _repaint.Stop();
            if (IsShown && !_disposed)
                LayeredOverlayWindow.Repaint(Hwnd, _log);
        };
    }

    public event Action<int>? TabPressed;

    public event Action<int>? TabCloseClicked;

    public event Action<int, CorePoint>? TabTornOut;

    public event Action<CorePoint>? StackDragged;

    public nint Hwnd => _disposed ? 0 : _source.Handle;

    public bool IsShown { get; private set; }

    // The strip offset the user scrolled to; the next plan starts from it.
    public int ViewOffset => _viewOffset;

    public void Render(TabBarPlan plan, IReadOnlyList<TabView> tabs)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(tabs);
        if (tabs.Count != plan.Tabs.Count)
            throw new ArgumentException($"Expected {plan.Tabs.Count} tab views, got {tabs.Count}.", nameof(tabs));

        _plan = plan;
        _tabs = tabs;
        _viewOffset = plan.ScrollOffset;
        Redraw();
    }

    // The active tab's underline takes the window outline's colour; until set it follows the Windows accent.
    public void SetHighlight(Color color)
    {
        if (_highlight is SolidColorBrush current && current.Color == color)
            return;

        var brush = new SolidColorBrush(color);
        brush.Freeze();
        _highlight = brush;
        Redraw();
    }

    public bool Show(CoreRect bar, WindowId anchor)
    {
        if (_disposed)
            return false;

        _bar = bar;
        _anchor = anchor;
        // Inside the window's side border lines and directly below the window, which covers the part that reaches
        // under it; its top border line, which carries the active hint colour, stays visible.
        var underlap = (int)Math.Round(UnderlapDip * Scale(), MidpointRounding.AwayFromZero);
        var covering = new CoreRect(
            bar.X + NativeBorder, bar.Y, Math.Max(1, bar.Width - 2 * NativeBorder), bar.Height + underlap);
        var wasShown = IsShown;
        IsShown = LayeredOverlayWindow.PlaceBelow(Hwnd, anchor, covering, _log);
        if (IsShown && !wasShown)
        {
            LayeredOverlayWindow.Repaint(Hwnd, _log);
            _repaint.Stop();
            _repaint.Start();
        }

        return IsShown;
    }

    public void Hide()
    {
        EndPress();
        if (_disposed || !IsShown)
            return;

        IsShown = false;
        _repaint.Stop();
        LayeredOverlayWindow.HideWindow(Hwnd, _log);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        try
        {
            EndPress();
            _repaint.Stop();
            _source.DpiChanged -= OnDpiChanged;
            _source.RemoveHook(WndProc);
            _source.Dispose();
        }
        catch (Exception ex)
        {
            _log.Error(Area, "disposing a tab bar window failed", ex);
        }
        finally
        {
            _disposed = true;
            IsShown = false;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_press is not { } press || !IsMouseCaptured)
            return;

        try
        {
            var screen = ToScreen(e);
            var (dx, dy) = DragThreshold();
            if (press.TabIndex is { } index)
            {
                if (screen.X >= _bar.X - dx && screen.X < _bar.Right + dx &&
                    screen.Y >= _bar.Y - dy && screen.Y < _bar.Bottom + dy)
                    return;

                EndPress();
                Raise(() => TabTornOut?.Invoke(index, screen), "tab tear-off");
            }
            else if (Math.Abs(screen.X - press.Start.X) > dx || Math.Abs(screen.Y - press.Start.Y) > dy)
            {
                EndPress();
                Raise(() => StackDragged?.Invoke(screen), "stack drag");
            }
        }
        catch (Exception ex)
        {
            EndPress();
            _log.Error(Area, "tracking a tab bar drag failed", ex);
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        EndPress();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _press = null;
    }

    private void Redraw()
    {
        if (_plan is not { Bar: { } bar } plan)
            return;

        var scale = Scale();
        // The window starts one border line right of the bar's planned rect; the drawing keeps the plan's coordinates.
        Surface.Margin = new Thickness(-NativeBorder / scale, 0, 0, 0);
        Position(StackHandle, plan.IconArea.X - bar.X, plan.IconArea.Width, bar.Height, scale);
        Position(Strip, plan.Strip.X - bar.X, plan.Strip.Width, bar.Height, scale);

        Strip.Children.Clear();
        var shift = plan.ScrollOffset - _viewOffset - plan.Strip.X;
        for (var i = 0; i < plan.Tabs.Count; i++)
        {
            var slot = plan.Tabs[i];
            var nextIsActive = i + 1 < plan.Tabs.Count && plan.Tabs[i + 1].IsActive;
            var last = i + 1 == plan.Tabs.Count;
            var tab = BuildTab(slot, _tabs[i], showSeparator: !slot.IsActive && !nextIsActive && !last, scale);
            Position(tab, slot.Rect.X + shift, slot.Rect.Width, bar.Height, scale);
            Strip.Children.Add(tab);
        }

        var maxOffset = Math.Max(0, plan.ContentWidth - plan.Strip.Width);
        var arrowWidth = Math.Min(ArrowWidthDip, plan.Strip.Width / scale / 2);
        PlaceArrow(ScrollLeft, plan.Scrollable && _viewOffset > 0,
            (plan.Strip.X - bar.X) / scale, arrowWidth, bar.Height / scale);
        PlaceArrow(ScrollRight, plan.Scrollable && _viewOffset < maxOffset,
            (plan.Strip.Right - bar.X) / scale - arrowWidth, arrowWidth, bar.Height / scale);
    }

    private FrameworkElement BuildTab(TabSlot slot, TabView view, bool showSeparator, double scale)
    {
        var chrome = new Border
        {
            Style = (Style)Resources["TabChrome"],
            Tag = slot.Index,
            ToolTip = view.Title.Length > 0 ? view.Title : null,
        };
        AutomationProperties.SetName(chrome, view.Title);
        if (slot.IsActive)
            chrome.SetResourceReference(Border.BackgroundProperty, "SolidBackgroundFillColorTertiaryBrush");
        chrome.MouseLeftButtonDown += OnTabDown;
        chrome.MouseUp += OnTabUp;

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var icon = new Image
        {
            Source = view.Icon,
            Width = IconDip,
            Height = IconDip,
            Margin = new Thickness(8, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
        grid.Children.Add(icon);

        var title = new TextBlock
        {
            Text = view.Title,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
        };
        title.SetResourceReference(TextBlock.ForegroundProperty,
            slot.IsActive ? "TextFillColorPrimaryBrush" : "TextFillColorSecondaryBrush");
        Grid.SetColumn(title, 1);
        grid.Children.Add(title);

        if (slot.ShowsClose)
        {
            var close = new Button
            {
                Style = (Style)Resources["BarButton"],
                Content = "",
                Width = 24,
                Height = 20,
                Margin = new Thickness(0, 0, 4, 0),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Close",
            };
            AutomationProperties.SetName(close, "Close");
            var index = slot.Index;
            close.Click += (_, _) => Raise(() => TabCloseClicked?.Invoke(index), "tab close");
            Grid.SetColumn(close, 2);
            grid.Children.Add(close);
        }

        if (slot.IsActive)
        {
            var underline = new Border
            {
                Height = UnderlineDip,
                CornerRadius = new CornerRadius(UnderlineDip / 2),
                Margin = new Thickness(8, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Bottom,
            };
            if (_highlight is not null)
                underline.Background = _highlight;
            else
                underline.SetResourceReference(Border.BackgroundProperty, "AccentFillColorDefaultBrush");
            Grid.SetColumnSpan(underline, 3);
            grid.Children.Add(underline);
        }
        else if (showSeparator)
        {
            var separator = new Rectangle
            {
                Width = 1 / scale,
                Height = SeparatorHeightDip,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
            };
            separator.SetResourceReference(Shape.FillProperty, "DividerStrokeColorDefaultBrush");
            Grid.SetColumnSpan(separator, 3);
            grid.Children.Add(separator);
        }

        chrome.Child = grid;
        return chrome;
    }

    private void OnTabDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: int index })
            return;

        e.Handled = true;
        BeginPress(new Press(index, ToScreen(e)));
        Raise(() => TabPressed?.Invoke(index), "tab press");
    }

    private void OnTabUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle || sender is not FrameworkElement { Tag: int index })
            return;

        e.Handled = true;
        Raise(() => TabCloseClicked?.Invoke(index), "tab middle click");
    }

    private void OnHandleDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        BeginPress(new Press(null, ToScreen(e)));
    }

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (_plan is not { Scrollable: true })
            return;

        e.Handled = true;
        ScrollBy((int)Math.Round(-e.Delta / 120.0 * ScrollStep(), MidpointRounding.AwayFromZero));
    }

    private void ScrollBy(int pixels)
    {
        try
        {
            if (_plan is not { Scrollable: true } plan)
                return;

            var offset = Math.Clamp(_viewOffset + pixels, 0, Math.Max(0, plan.ContentWidth - plan.Strip.Width));
            if (offset == _viewOffset)
                return;

            _viewOffset = offset;
            Redraw();
        }
        catch (Exception ex)
        {
            _log.Error(Area, "scrolling the tab strip failed", ex);
        }
    }

    private void BeginPress(Press press)
    {
        _press = CaptureMouse() ? press : null;
    }

    private void EndPress()
    {
        _press = null;
        if (IsMouseCaptured)
            ReleaseMouseCapture();
    }

    private void OnDpiChanged(object? sender, HwndDpiChangedEventArgs e)
    {
        // WPF applies the suggested rect first; put the bar back on its slot afterwards.
        Dispatcher.InvokeAsync(() =>
        {
            try
            {
                Redraw();
                if (IsShown)
                    Show(_bar, _anchor);
            }
            catch (Exception ex)
            {
                _log.Error(Area, "re-placing the tab bar after a DPI change failed", ex);
            }
        });
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg != WM_MOUSEACTIVATE)
            return 0;

        handled = true;
        return MA_NOACTIVATE;
    }

    private void Raise(Action raise, string what)
    {
        try
        {
            raise();
        }
        catch (Exception ex)
        {
            _log.Error(Area, $"{what} handler failed", ex);
        }
    }

    private CorePoint ToScreen(MouseEventArgs e)
    {
        var point = PointToScreen(e.GetPosition(this));
        return new CorePoint((int)Math.Round(point.X), (int)Math.Round(point.Y));
    }

    private (int X, int Y) DragThreshold()
    {
        var scale = Scale();
        return ((int)Math.Ceiling(SystemParameters.MinimumHorizontalDragDistance * scale),
            (int)Math.Ceiling(SystemParameters.MinimumVerticalDragDistance * scale));
    }

    private int ScrollStep() => (int)Math.Round(ScrollStepDip * Scale(), MidpointRounding.AwayFromZero);

    private double Scale()
    {
        var scale = _source.CompositionTarget?.TransformToDevice.M11 ?? 1;
        return scale > 0 ? scale : 1;
    }

    private static void Position(FrameworkElement element, int x, int width, int height, double scale)
    {
        Canvas.SetLeft(element, x / scale);
        Canvas.SetTop(element, 0);
        element.Width = Math.Max(0, width) / scale;
        element.Height = Math.Max(0, height) / scale;
    }

    private static void PlaceArrow(FrameworkElement arrow, bool visible, double left, double width, double height)
    {
        arrow.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        Canvas.SetLeft(arrow, left);
        Canvas.SetTop(arrow, 0);
        arrow.Width = width;
        arrow.Height = height;
    }

    private sealed record Press(int? TabIndex, CorePoint Start);
}
