using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Cdwm.Core.Settings;
using Wpf.Ui.Controls;

namespace Cdwm.App.Panel;

// Modern colour picker in the style of the Windows Settings "Custom colour" dialog. Colours are 0xFFRRGGBB.
public partial class HintColorDialog : FluentWindow
{
    private Hsv _hsv;

    public HintColorDialog(uint initialArgb)
    {
        InitializeComponent();
        _hsv = HintColorMath.ToHsv(initialArgb);
        Loaded += (_, _) => Render(updateHex: true);
        Spectrum.SizeChanged += (_, _) => Render(updateHex: false);
        Brightness.SizeChanged += (_, _) => Render(updateHex: false);
    }

    public uint Picked => HintColorMath.ToArgb(_hsv);

    private void Render(bool updateHex)
    {
        var picked = Picked;
        Preview.Background = Brush(picked);
        BrightnessTop.Color = ToColor(HintColorMath.ToArgb(_hsv with { Value = 1 }));

        var width = Spectrum.ActualWidth;
        var height = Spectrum.ActualHeight;
        Canvas.SetLeft(SpectrumThumb, (_hsv.Hue / 360 * width) - (SpectrumThumb.Width / 2));
        Canvas.SetTop(SpectrumThumb, ((1 - _hsv.Saturation) * height) - (SpectrumThumb.Height / 2));
        SpectrumThumb.Fill = Brush(HintColorMath.ToArgb(_hsv with { Value = 1 }));

        Canvas.SetLeft(BrightnessThumb, (_hsv.Value * Brightness.ActualWidth) - (BrightnessThumb.Width / 2));
        BrightnessThumb.Fill = Brush(picked);

        if (updateHex)
            Hex.Text = HintColorMath.ToHex(picked);
    }

    private void PickSpectrum(Point at)
    {
        var hue = Math.Clamp(at.X / Math.Max(1, Spectrum.ActualWidth), 0, 1) * 359.999;
        var saturation = 1 - Math.Clamp(at.Y / Math.Max(1, Spectrum.ActualHeight), 0, 1);
        // Picking on a black colour would show nothing; bring the brightness up like Windows does.
        _hsv = new Hsv(hue, saturation, _hsv.Value < 0.05 ? 1 : _hsv.Value);
        Render(updateHex: true);
    }

    private void PickBrightness(Point at)
    {
        _hsv = _hsv with { Value = Math.Clamp(at.X / Math.Max(1, Brightness.ActualWidth), 0, 1) };
        Render(updateHex: true);
    }

    private void OnSpectrumDown(object sender, MouseButtonEventArgs e)
    {
        Spectrum.CaptureMouse();
        PickSpectrum(e.GetPosition(Spectrum));
    }

    private void OnSpectrumMove(object sender, MouseEventArgs e)
    {
        if (Spectrum.IsMouseCaptured)
            PickSpectrum(e.GetPosition(Spectrum));
    }

    private void OnBrightnessDown(object sender, MouseButtonEventArgs e)
    {
        Brightness.CaptureMouse();
        PickBrightness(e.GetPosition(Brightness));
    }

    private void OnBrightnessMove(object sender, MouseEventArgs e)
    {
        if (Brightness.IsMouseCaptured)
            PickBrightness(e.GetPosition(Brightness));
    }

    private void OnDragEnd(object sender, MouseButtonEventArgs e) => ((UIElement)sender).ReleaseMouseCapture();

    private void CommitHex()
    {
        if (HintColorMath.TryParseHex(Hex.Text, out var argb))
            _hsv = HintColorMath.ToHsv(argb);
        Render(updateHex: true);
    }

    private void OnHexKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;

        // Enter in the field applies the text; a second Enter (or Done) closes.
        var before = Picked;
        CommitHex();
        if (Picked != before || !HintColorMath.TryParseHex(Hex.Text, out _))
            e.Handled = true;
    }

    private void OnHexLostFocus(object sender, KeyboardFocusChangedEventArgs e) => CommitHex();

    private void OnDone(object sender, RoutedEventArgs e)
    {
        CommitHex();
        DialogResult = true;
    }

    private static Color ToColor(uint argb) => Color.FromRgb((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    private static SolidColorBrush Brush(uint argb)
    {
        var brush = new SolidColorBrush(ToColor(argb));
        brush.Freeze();
        return brush;
    }
}
