using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Cdwm.App.Tray;
using Cdwm.Core.Geometry;
using Cdwm.Core.Icons;
using Cdwm.Core.Manager;
using Cdwm.Core.Overlays;
using Cdwm.Platform.Windows.Overlays;
using Cdwm.Platform.Windows.Windowing;
using CorePoint = Cdwm.Core.Geometry.Point;
using CoreRect = Cdwm.Core.Geometry.Rect;

namespace Cdwm.App.TabBar;

public sealed record TabBarMember(WindowId Window, string Title);

// Slot = the stack's gapped slot, bar included; Scale = DPI / 96 of the stack's monitor.
public sealed record TabBarStack(CoreRect Slot, IReadOnlyList<TabBarMember> Members, int ActiveIndex, double Scale, Guid DesktopId)
{
    public WindowId ActiveWindow => Members[ActiveIndex].Window;
}

// One bar per stack the window manager lists: it passes only stacks on the current desktop that are not minimized,
// maximized or being dragged. Interactions are reported, never acted on here. UI thread only.
public sealed class TabBarPresenter : IDisposable
{
    private const string Area = "tab bar";
    private const string GlyphResource = "Cdwm.Icons.WindowStack.svg";
    private const double GlyphSizeDip = 16;
    private const int SpareBars = 2;

    private readonly ILog _log;
    private readonly WindowIconReader _iconReader;
    private readonly Geometry _glyph;
    private readonly List<Bar> _bars = [];
    private readonly Dictionary<WindowId, TabView> _views = [];
    private Color _highlight;
    private bool _disposed;

    public TabBarPresenter(ILog log)
    {
        ArgumentNullException.ThrowIfNull(log);
        _log = log;
        _iconReader = new WindowIconReader(log);
        _glyph = LoadGlyph(log);
    }

    public event Action<WindowId>? ActivateRequested;

    public event Action<WindowId>? CloseRequested;

    // Cursor in screen pixels; the window manager tears the window out and starts a normal drag of it.
    public event Action<WindowId, CorePoint>? TearOffRequested;

    // Carries the stack's active window; the window manager drags the whole stack.
    public event Action<WindowId, CorePoint>? StackDragRequested;

    public IReadOnlyList<WindowId> Handles =>
        [.. _bars.Where(b => b.Window.IsShown).Select(b => new WindowId(b.Window.Hwnd))];

    // Highlight is the window outline's colour, drawn under the active tab.
    public void Apply(IReadOnlyList<TabBarStack> stacks, bool enabled, int height, Color highlight)
    {
        ArgumentNullException.ThrowIfNull(stacks);
        ObjectDisposedException.ThrowIf(_disposed, this);

        try
        {
            _highlight = highlight;
            if (!enabled || stacks.Count == 0)
            {
                HideAll();
                PruneViews(stacks);
                return;
            }

            var assigned = Assign(stacks);
            for (var i = 0; i < stacks.Count; i++)
                Update(assigned[i], stacks[i], height);

            foreach (var bar in _bars.Where(b => !assigned.Contains(b)))
                bar.Window.Hide();

            DisposeSpares(assigned);
            PruneViews(stacks);
        }
        catch (Exception ex)
        {
            _log.Error(Area, $"updating {stacks.Count} tab bars failed; hidden", ex);
            HideAll();
        }
    }

    public void HideAll()
    {
        foreach (var bar in _bars)
            bar.Window.Hide();
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        foreach (var bar in _bars)
            bar.Window.Dispose();
        _bars.Clear();
        _views.Clear();
    }

    // A stack keeps its bar (and scroll position) across updates: same active window first, then any shared member.
    private Bar[] Assign(IReadOnlyList<TabBarStack> stacks)
    {
        var assigned = new Bar?[stacks.Count];
        var free = new List<Bar>(_bars);

        Match((bar, stack) => bar.Stack?.ActiveWindow == stack.ActiveWindow);
        Match((bar, stack) => bar.Stack is { } previous
            && previous.Members.Any(m => stack.Members.Any(n => n.Window == m.Window)));

        for (var i = 0; i < stacks.Count; i++)
        {
            if (assigned[i] is not null)
                continue;

            if (free.Count > 0)
            {
                assigned[i] = free[0];
                free.RemoveAt(0);
                assigned[i]!.Stack = null;
            }
            else
            {
                assigned[i] = CreateBar();
            }
        }

        return assigned!;

        void Match(Func<Bar, TabBarStack, bool> same)
        {
            for (var i = 0; i < stacks.Count; i++)
            {
                if (assigned[i] is not null || !IsValid(stacks[i]))
                    continue;

                var bar = free.FirstOrDefault(b => same(b, stacks[i]));
                if (bar is null)
                    continue;

                assigned[i] = bar;
                free.Remove(bar);
            }
        }
    }

    private void Update(Bar bar, TabBarStack stack, int height)
    {
        try
        {
            var keepScroll = bar.Stack is not null;
            var plan = TabBarLayout.Plan(
                stack.Slot, stack.Members.Count, stack.ActiveIndex, true, height, stack.Scale,
                keepScroll ? bar.Window.ViewOffset : 0);
            bar.Stack = stack;

            if (plan.Bar is not { IsEmpty: false } rect)
            {
                bar.Window.Hide();
                return;
            }

            bar.Window.SetHighlight(_highlight);

            var views = stack.Members.Select(ViewOf).ToArray();
            if (!SamePlan(bar.Plan, plan) || bar.Views is null || !bar.Views.SequenceEqual(views))
            {
                bar.Window.Render(plan, views);
                bar.Plan = plan;
                bar.Views = views;
            }

            if (!bar.Window.Show(rect, stack.ActiveWindow))
                return;

            if (stack.DesktopId != Guid.Empty && stack.DesktopId != bar.Desktop
                && LayeredOverlayWindow.MoveToCurrentDesktop(bar.Window.Hwnd, stack.DesktopId, _log))
                bar.Desktop = stack.DesktopId;
        }
        catch (ArgumentException ex)
        {
            _log.Warn(Area, $"stack of {stack.Members.Count} (active {stack.ActiveIndex}) has no valid bar: {ex.Message}");
            bar.Window.Hide();
        }
        catch (Exception ex)
        {
            _log.Error(Area, $"showing the bar of a {stack.Members.Count}-window stack failed; hidden", ex);
            bar.Window.Hide();
        }
    }

    private Bar CreateBar()
    {
        var bar = new Bar(new TabBarWindow(_glyph, _log));
        bar.Window.TabPressed += index => Report(bar, index, ActivateRequested);
        bar.Window.TabCloseClicked += index => Report(bar, index, CloseRequested);
        bar.Window.TabTornOut += (index, cursor) =>
        {
            if (MemberAt(bar, index) is { } window)
                TearOffRequested?.Invoke(window, cursor);
        };
        bar.Window.StackDragged += cursor =>
        {
            if (bar.Stack is { } stack && IsValid(stack))
                StackDragRequested?.Invoke(stack.ActiveWindow, cursor);
        };
        _bars.Add(bar);
        return bar;
    }

    private static void Report(Bar bar, int index, Action<WindowId>? handler)
    {
        if (MemberAt(bar, index) is { } window)
            handler?.Invoke(window);
    }

    private static WindowId? MemberAt(Bar bar, int index) =>
        bar.Stack is { } stack && index >= 0 && index < stack.Members.Count ? stack.Members[index].Window : null;

    private static bool IsValid(TabBarStack stack) =>
        stack.ActiveIndex >= 0 && stack.ActiveIndex < stack.Members.Count;

    private TabView ViewOf(TabBarMember member)
    {
        var title = member.Title ?? "";
        if (_views.TryGetValue(member.Window, out var known) && known.Title == title)
            return known;

        // Apps often swap their icon together with the title, so a title change re-reads it.
        var view = new TabView(title, ReadIcon(member.Window) ?? known?.Icon);
        _views[member.Window] = view;
        return view;
    }

    private ImageSource? ReadIcon(WindowId window)
    {
        var hicon = _iconReader.SmallIcon(window);
        if (hicon == 0)
            return null;

        try
        {
            var image = Imaging.CreateBitmapSourceFromHIcon(hicon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            return image;
        }
        catch (Exception ex)
        {
            _log.Warn(Area, $"converting the icon of window {window} failed ({ex.GetType().Name})");
            return null;
        }
    }

    private void PruneViews(IReadOnlyList<TabBarStack> stacks)
    {
        var alive = stacks.SelectMany(s => s.Members).Select(m => m.Window).ToHashSet();
        foreach (var window in _views.Keys.Where(w => !alive.Contains(w)).ToList())
            _views.Remove(window);
    }

    private void DisposeSpares(Bar[] assigned)
    {
        var spares = _bars.Where(b => !assigned.Contains(b)).Skip(SpareBars).ToList();
        foreach (var bar in spares)
        {
            bar.Window.Dispose();
            _bars.Remove(bar);
        }
    }

    private static bool SamePlan(TabBarPlan? a, TabBarPlan b) =>
        a is not null && a.Bar == b.Bar && a.IconArea == b.IconArea && a.Strip == b.Strip && a.Scrollable == b.Scrollable
        && a.ScrollOffset == b.ScrollOffset && a.ContentWidth == b.ContentWidth && a.Tabs.SequenceEqual(b.Tabs);

    private static Geometry LoadGlyph(ILog log)
    {
        Glyph glyph;
        try
        {
            using var stream = typeof(TabBarPresenter).Assembly.GetManifestResourceStream(GlyphResource)
                ?? throw new FormatException($"SVG glyph: embedded resource {GlyphResource} is missing");
            glyph = SvgGlyphReader.Read(stream);
        }
        catch (Exception ex)
        {
            log.Warn(Area, $"reading the stack glyph failed, using a plain square: {ex.Message}");
            glyph = GlyphIconRenderer.FallbackSquare;
        }

        return GlyphIconRenderer.Fit(GlyphIconRenderer.ToGeometry(glyph), glyph, GlyphSizeDip);
    }

    private sealed class Bar(TabBarWindow window)
    {
        public TabBarWindow Window { get; } = window;

        public TabBarStack? Stack { get; set; }

        public TabBarPlan? Plan { get; set; }

        public TabView[]? Views { get; set; }

        public Guid Desktop { get; set; }
    }
}
