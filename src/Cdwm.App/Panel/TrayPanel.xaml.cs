using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Cdwm.App.Panel;

public partial class TrayPanel : UserControl
{
    public TrayPanel()
    {
        InitializeComponent();
    }

    private void OnColorKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || sender is not TextBox box)
            return;

        box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        box.SelectAll();
        e.Handled = true;
    }
}
