using System.Windows;
using Cdwm.App.Hosting;

namespace Cdwm.App;

public partial class App : Application
{
    private Bootstrapper? _bootstrapper;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _bootstrapper = new Bootstrapper(this);
        _bootstrapper.Start(e.Args);
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        _bootstrapper?.Quit("session end");
        base.OnSessionEnding(e);
    }
}
