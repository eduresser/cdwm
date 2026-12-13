using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Cdwm.App.Tray;
using Cdwm.Platform.Windows.Windowing;

namespace Cdwm.App.Panel;

public partial class TrayPanel : UserControl
{
    public TrayPanel()
    {
        InitializeComponent();
    }

    private TrayPanelViewModel? ViewModel => DataContext as TrayPanelViewModel;

    private void OnPickColor(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not { } model || Window.GetWindow(this) is not { } window)
            return;

        // The dialog takes the focus; the panel must stay open behind it.
        var flyout = window as FlyoutWindow;
        uint? picked;
        using (flyout?.Pin())
            picked = ColorDialog.Pick(new WindowInteropHelper(window).Handle, model.EffectiveColor);

        window.Activate();
        if (picked is { } argb)
            model.PickColor(argb);
    }

    private void OnFollowAccent(object sender, RoutedEventArgs e) => ViewModel?.FollowAccent();
}
