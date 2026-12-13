using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Cdwm.App.Panel;

// A whole number with − and + buttons (KOSMIC applet spin boxes). Typed text is committed on Enter or focus loss and
// clamped; text that is not a number snaps back.
public partial class Stepper : UserControl
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(int), typeof(Stepper),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((Stepper)d).Show()));

    public static readonly DependencyProperty MinimumProperty = DependencyProperty.Register(
        nameof(Minimum), typeof(int), typeof(Stepper), new PropertyMetadata(0, (d, _) => ((Stepper)d).Show()));

    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum), typeof(int), typeof(Stepper), new PropertyMetadata(100, (d, _) => ((Stepper)d).Show()));

    public Stepper()
    {
        InitializeComponent();
        Show();
    }

    public int Value
    {
        get => (int)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public int Minimum
    {
        get => (int)GetValue(MinimumProperty);
        set => SetValue(MinimumProperty, value);
    }

    public int Maximum
    {
        get => (int)GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    private void Set(int value)
    {
        Value = Math.Clamp(value, Minimum, Math.Max(Minimum, Maximum));
        Show();
    }

    private void Show()
    {
        if (Box is null)
            return;

        Box.Text = Value.ToString(CultureInfo.CurrentCulture);
        Down.IsEnabled = Value > Minimum;
        Up.IsEnabled = Value < Maximum;
    }

    private void Commit()
    {
        if (int.TryParse(Box.Text.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out var typed))
            Set(typed);
        else
            Show();
    }

    private void OnDown(object sender, RoutedEventArgs e) => Set(Value - 1);

    private void OnUp(object sender, RoutedEventArgs e) => Set(Value + 1);

    private void OnBoxLostFocus(object sender, KeyboardFocusChangedEventArgs e) => Commit();

    private void OnBoxKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                Commit();
                Box.SelectAll();
                break;
            case Key.Up:
                Set(Value + 1);
                break;
            case Key.Down:
                Set(Value - 1);
                break;
            default:
                return;
        }

        e.Handled = true;
    }
}
