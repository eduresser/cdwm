using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Cdwm.Core.Icons;
using Cdwm.Core.Settings;
using Cdwm.Platform.Windows.Windowing;
using H.NotifyIcon;
using H.NotifyIcon.Core;
using CoreRect = Cdwm.Core.Geometry.Rect;

namespace Cdwm.App.Tray;

// UI thread only.
public sealed class TrayIconController : IDisposable
{
    private const int WS_POPUP = unchecked((int)0x80000000);
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WM_DISPLAYCHANGE = 0x007E;
    private const int WM_DPICHANGED = 0x02E0;

    // One click on the icon reports both a mouse up and a select, and Enter reports select twice: one gesture,
    // one toggle, or the panel opens and closes at once.
    private const long SameGestureMs = 300;

    private static readonly Uri MenuSource = new("pack://application:,,,/cdwm;component/Tray/TrayMenu.xaml", UriKind.Absolute);

    private readonly bool _elevated;
    private readonly Action<string>? _log;
    private readonly TaskbarTheme _theme;
    private readonly Dictionary<TrayGlyph, Glyph> _glyphs = [];

    private TaskbarIcon? _icon;
    private HwndSource? _watcher;
    private TrayStatus _status = TrayStatus.Compute(true, TrayDegradations.None);
    private nint _hicon;
    private (TrayGlyph Glyph, int Size, bool Light)? _rendered;
    private bool _disposed;
    private long _lastActivationMs = long.MinValue / 2;

    public TrayIconController(bool elevated, Action<string>? log = null)
    {
        _elevated = elevated;
        _log = log;
        _theme = new TaskbarTheme(log);
        _theme.Changed += _ => Refresh("taskbar theme change");
    }

    public event Action? TogglePanelRequested;

    public event Action? OpenPanelRequested;

    public event Action? QuitRequested;

    public bool IsCreated => _icon is { IsCreated: true };

    // False when the shell is not ready (e.g. Explorer not up yet at logon); the caller retries later.
    public bool TryCreate()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsCreated)
            return true;

        try
        {
            DisposeIcon();
            _icon = CreateTaskbarIcon();
            _icon.ForceCreate(enablesEfficiencyMode: false);

            var tray = _icon.TrayIcon;
            tray.Created += (_, _) => Refresh("tray icon re-added");
            tray.MessageWindow.DpiChanged += (_, _) => Refresh("tray DPI change");
            if (_elevated)
                TrayMessageFilter.AllowTrayMessages(tray.WindowHandle, MessageWindow.CallbackMessageId, _log);

            _watcher ??= CreateWatcher();
            _rendered = null;
            Refresh("tray icon created");
            return _icon.IsCreated;
        }
        catch (Exception ex)
        {
            _log?.Invoke($"tray: creating the icon failed: {ex.GetType().Name}: {ex.Message}");
            DisposeIcon();
            return false;
        }
    }

    public void SetState(bool tilingOn, TrayDegradations degradations)
    {
        var status = TrayStatus.Compute(tilingOn, degradations);
        if (status == _status)
            return;

        _status = status;
        Refresh("tray state change");
    }

    // Physical pixels, for anchoring the panel flyout; false while the icon is in the overflow.
    public bool TryGetIconRect(out CoreRect rect)
    {
        rect = default;
        if (_icon is not { IsCreated: true })
            return false;

        try
        {
            var tray = _icon.TrayIcon;
            return TrayIconGeometry.TryGetIconRect(tray.WindowHandle, 0, tray.Id, out rect);
        }
        catch (Exception ex)
        {
            _log?.Invoke($"tray: reading the icon rect failed: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        DisposeIcon();
        _watcher?.Dispose();
        _watcher = null;
    }

    private TaskbarIcon CreateTaskbarIcon()
    {
        var icon = new TaskbarIcon
        {
            ToolTipText = _status.Tooltip,
            NoLeftClickDelay = true,
            MenuActivation = PopupActivationMode.RightClick,
            ContextMenu = CreateMenu(),
        };
        icon.TrayLeftMouseUp += (_, _) => OnActivated("left click");
        icon.TrayKeyboardSelect += (_, _) => OnActivated("select");
        return icon;
    }

    private ContextMenu CreateMenu()
    {
        var dictionary = new ResourceDictionary { Source = MenuSource };
        var menu = (ContextMenu)dictionary["TrayMenu"];
        foreach (var item in menu.Items.OfType<MenuItem>())
        {
            switch (item.Tag as string)
            {
                case "open":
                    item.Click += (_, _) => Raise(OpenPanelRequested, "menu Open");
                    break;
                case "quit":
                    item.Click += (_, _) => Raise(QuitRequested, "menu Quit");
                    break;
            }
        }

        return menu;
    }

    private HwndSource CreateWatcher()
    {
        var source = new HwndSource(new HwndSourceParameters("CosmicDWM tray watcher")
        {
            Width = 0,
            Height = 0,
            WindowStyle = WS_POPUP,
            ExtendedWindowStyle = WS_EX_TOOLWINDOW,
        });
        source.AddHook(WatcherProc);
        return source;
    }

    private nint WatcherProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        try
        {
            _theme.ProcessMessage((uint)msg, wParam, lParam);
            if (msg is WM_DISPLAYCHANGE or WM_DPICHANGED)
                Refresh("display change");
        }
        catch (Exception ex)
        {
            _log?.Invoke($"tray: watcher message 0x{msg:X} failed: {ex.GetType().Name}: {ex.Message}");
        }

        return 0;
    }

    private void Refresh(string reason)
    {
        try
        {
            if (_icon is not { IsCreated: true } icon)
                return;

            if (!string.Equals(icon.ToolTipText, _status.Tooltip, StringComparison.Ordinal))
                icon.ToolTipText = _status.Tooltip;

            var size = TrayIconGeometry.SmallIconSize(TrayIconGeometry.DpiOf(icon.TrayIcon.WindowHandle));
            var key = (_status.Glyph, size, _theme.IsLight);
            if (_rendered == key && _hicon != 0)
            {
                if (icon.TrayIcon.Icon != _hicon)
                    icon.TrayIcon.UpdateIcon(_hicon);
                return;
            }

            var color = _theme.IsLight ? Colors.Black : Colors.White;
            var hicon = GlyphIconRenderer.RenderIcon(GlyphFor(_status.Glyph), size, color);
            if (hicon == 0)
            {
                _log?.Invoke($"tray: icon bitmap creation failed ({reason}, {size} px)");
                return;
            }

            icon.TrayIcon.UpdateIcon(hicon);
            TrayIconGeometry.DestroyIcon(_hicon);
            _hicon = hicon;
            _rendered = key;
        }
        catch (Exception ex)
        {
            _log?.Invoke($"tray: refresh after {reason} failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private Glyph GlyphFor(TrayGlyph which)
    {
        if (_glyphs.TryGetValue(which, out var cached))
            return cached;

        var name = which == TrayGlyph.TilingOn ? "Cdwm.Icons.TilingOn.svg" : "Cdwm.Icons.TilingOff.svg";
        Glyph glyph;
        try
        {
            using var stream = typeof(TrayIconController).Assembly.GetManifestResourceStream(name)
                ?? throw new FormatException($"SVG glyph: embedded resource {name} is missing");
            glyph = SvgGlyphReader.Read(stream);
        }
        catch (Exception ex)
        {
            _log?.Invoke($"tray: reading {name} failed, using a plain square: {ex.Message}");
            glyph = GlyphIconRenderer.FallbackSquare;
        }

        _glyphs[which] = glyph;
        return glyph;
    }

    private void OnActivated(string what)
    {
        var now = Environment.TickCount64;
        if (now - _lastActivationMs < SameGestureMs)
            return;

        _lastActivationMs = now;
        Raise(TogglePanelRequested, what);
    }

    private void Raise(Action? handler, string what)
    {
        try
        {
            handler?.Invoke();
        }
        catch (Exception ex)
        {
            _log?.Invoke($"tray: {what} handler failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void DisposeIcon()
    {
        try
        {
            _icon?.Dispose();
        }
        catch (Exception ex)
        {
            _log?.Invoke($"tray: removing the icon failed: {ex.GetType().Name}: {ex.Message}");
        }

        _icon = null;
        _rendered = null;
        TrayIconGeometry.DestroyIcon(_hicon);
        _hicon = 0;
    }
}
