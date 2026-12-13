using System.ComponentModel;
using System.Windows.Media;
using Cdwm.Core.Settings;
using CoreSettings = Cdwm.Core.Settings.Settings;

namespace Cdwm.App.Panel;

// UI thread only. Every edit goes through SettingsRules so clamping and the thickness/gap coupling stay in Core.
public sealed class TrayPanelViewModel : INotifyPropertyChanged
{
    private readonly Action<string>? _log;
    private CoreSettings _settings;
    private bool _tilingOn;
    private Color _accent;

    // roundedCorners: Windows 11 rounds window corners, so the radius setting means something there only.
    public TrayPanelViewModel(CoreSettings settings, bool tilingOn, Color accent, bool roundedCorners, Action<string>? log = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = SettingsRules.Normalize(settings);
        _tilingOn = tilingOn;
        _accent = accent;
        ShowRadius = roundedCorners;
        _log = log;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    // The edited settings, already normalized; the host forwards them to the window manager.
    public event Action<CoreSettings>? SettingsChanged;

    public event Action? ToggleTilingRequested;

    public CoreSettings Settings => _settings;

    public bool ShowRadius { get; }

    public bool TileCurrentWorkspace
    {
        get => _tilingOn;
        set
        {
            if (value == _tilingOn)
                return;

            // Optimistic; the manager's tray state confirms or corrects it through SetTilingOn.
            _tilingOn = value;
            OnPropertyChanged(nameof(TileCurrentWorkspace));
            Raise(ToggleTilingRequested, "tiling toggle");
        }
    }

    public bool NewWorkspacesTiled
    {
        get => _settings.NewWorkspaceBehavior == WorkspaceBehavior.Tiled;
        set
        {
            if (value)
                Apply(SettingsRules.WithNewWorkspaceBehavior(_settings, WorkspaceBehavior.Tiled), "new workspace behavior");
        }
    }

    public bool NewWorkspacesFloating
    {
        get => _settings.NewWorkspaceBehavior == WorkspaceBehavior.Floating;
        set
        {
            if (value)
                Apply(SettingsRules.WithNewWorkspaceBehavior(_settings, WorkspaceBehavior.Floating), "new workspace behavior");
        }
    }

    public bool ActiveHint
    {
        get => _settings.ActiveHint;
        set => Apply(SettingsRules.WithActiveHint(_settings, value), "active hint");
    }

    public double? Thickness
    {
        get => _settings.HintThickness;
        set => ApplyNumber(value, v => SettingsRules.WithThickness(_settings, v), nameof(Thickness));
    }

    public double? Radius
    {
        get => _settings.HintRadius;
        set => ApplyNumber(value, v => SettingsRules.WithRadius(_settings, v), nameof(Radius));
    }

    public double? GapInner
    {
        get => _settings.GapInner;
        set => ApplyNumber(value, v => SettingsRules.WithGapInner(_settings, v), nameof(GapInner));
    }

    public double? GapOuter
    {
        get => _settings.GapOuter;
        set => ApplyNumber(value, v => SettingsRules.WithGapOuter(_settings, v), nameof(GapOuter));
    }

    public double MinThickness => SettingsRules.MinThickness;

    public double MaxThickness => SettingsRules.MaxThickness;

    public double MinRadius => SettingsRules.MinRadius;

    public double MaxRadius => SettingsRules.MaxRadius;

    public double MinGapInner => _settings.ActiveHint ? _settings.HintThickness : SettingsRules.MinGap;

    public double MinGap => SettingsRules.MinGap;

    public double MaxGap => SettingsRules.MaxGap;

    // Unset colour means the Windows accent (cosmic-comp: theme accent), shown as what is drawn.
    public bool HasCustomColor => _settings.HintColor is not null;

    public Brush ColorBrush => Freeze(new SolidColorBrush(FromArgb(EffectiveColor)));

    public string ColorTooltip => HasCustomColor ? Hex(EffectiveColor) : "Windows accent colour";

    public uint EffectiveColor => _settings.HintColor ?? ToArgb(_accent);

    public void PickColor(uint argb) => Apply(SettingsRules.WithHintColor(_settings, 0xFF000000u | argb), "colour");

    public void FollowAccent() => Apply(SettingsRules.WithHintColor(_settings, null), "accent follow");

    // External changes (Super+Y, workspace switch, settings reloaded by the manager) never echo back as edits.
    public void SetTilingOn(bool tilingOn)
    {
        if (tilingOn == _tilingOn)
            return;

        _tilingOn = tilingOn;
        OnPropertyChanged(nameof(TileCurrentWorkspace));
    }

    public void SetSettings(CoreSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var normalized = SettingsRules.Normalize(settings);
        if (normalized == _settings)
            return;

        _settings = normalized;
        Refresh();
    }

    public void SetAccent(Color accent)
    {
        if (accent == _accent)
            return;

        _accent = accent;
        Refresh();
    }

    private void ApplyNumber(double? value, Func<int, CoreSettings> edit, string property)
    {
        if (value is not { } number || double.IsNaN(number) || double.IsInfinity(number))
        {
            // Cleared or unparseable box: show the current value again.
            OnPropertyChanged(property);
            return;
        }

        var rounded = (int)Math.Clamp(Math.Round(number, MidpointRounding.AwayFromZero), int.MinValue, int.MaxValue);
        Apply(edit(rounded), property);
        OnPropertyChanged(property);
    }

    private void Apply(CoreSettings next, string what)
    {
        if (next == _settings)
            return;

        _settings = next;
        Refresh();
        try
        {
            SettingsChanged?.Invoke(next);
        }
        catch (Exception ex)
        {
            _log?.Invoke($"panel: applying the {what} change failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void Refresh() => OnPropertyChanged(string.Empty);

    private void Raise(Action? handler, string what)
    {
        try
        {
            handler?.Invoke();
        }
        catch (Exception ex)
        {
            _log?.Invoke($"panel: {what} handler failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private static string Hex(uint argb) => $"#{argb & 0xFFFFFF:X6}";

    private static uint ToArgb(Color color) => 0xFF000000u | ((uint)color.R << 16) | ((uint)color.G << 8) | color.B;

    private static Color FromArgb(uint argb) => Color.FromRgb((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    private static SolidColorBrush Freeze(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }
}
