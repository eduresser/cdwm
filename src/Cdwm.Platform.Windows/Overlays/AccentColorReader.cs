using Cdwm.Core.Manager;
using Windows.UI.ViewManagement;

namespace Cdwm.Platform.Windows.Overlays;

// Current is 0xFFRRGGBB. Changed is posted to the context captured at construction (the UI thread when built there).
public sealed class AccentColorReader : IDisposable
{
    public const uint FallbackAccent = 0xFF0078D4;

    private const string Area = "overlays";

    private readonly ILog _log;
    private readonly SynchronizationContext? _context;
    private UISettings? _settings;
    private uint _current;

    public AccentColorReader(ILog log)
    {
        ArgumentNullException.ThrowIfNull(log);
        _log = log;
        _context = SynchronizationContext.Current;
        try
        {
            _settings = new UISettings();
            _current = Read(_settings);
            _settings.ColorValuesChanged += OnColorValuesChanged;
        }
        catch (Exception ex)
        {
            _log.Warn(Area, $"accent colour unavailable, using the default blue ({ex.GetType().Name}: 0x{ex.HResult:X8})");
            _settings = null;
            _current = FallbackAccent;
        }
    }

    public uint Current => Volatile.Read(ref _current);

    public event Action<uint>? Changed;

    public void Dispose()
    {
        try
        {
            if (_settings is not null)
                _settings.ColorValuesChanged -= OnColorValuesChanged;
        }
        catch (Exception ex)
        {
            _log.Warn(Area, $"accent colour unsubscribe failed ({ex.GetType().Name})");
        }

        _settings = null;
    }

    private static uint Read(UISettings settings)
    {
        var c = settings.GetColorValue(UIColorType.Accent);
        return 0xFF000000u | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;
    }

    // Raised on a WinRT worker thread, also for theme-only changes.
    private void OnColorValuesChanged(UISettings sender, object args)
    {
        try
        {
            var accent = Read(sender);
            if (Interlocked.Exchange(ref _current, accent) == accent)
                return;

            if (_context is null)
                Raise(accent);
            else
                _context.Post(_ => Raise(accent), null);
        }
        catch (Exception ex)
        {
            _log.Warn(Area, $"accent colour change could not be read ({ex.GetType().Name}: 0x{ex.HResult:X8})");
        }
    }

    private void Raise(uint accent)
    {
        try
        {
            Changed?.Invoke(accent);
        }
        catch (Exception ex)
        {
            _log.Error(Area, "accent colour change handler failed", ex);
        }
    }
}
