using System.Windows;
using System.Windows.Controls;
using Cdwm.App.Tray;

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
        var dialog = new HintColorDialog(model.EffectiveColor) { Owner = window };
        bool? done;
        using ((window as FlyoutWindow)?.Pin())
            done = dialog.ShowDialog();

        window.Activate();
        if (done == true)
            model.PickColor(dialog.Picked);
    }

    private void OnFollowAccent(object sender, RoutedEventArgs e) => ViewModel?.FollowAccent();
}
