namespace FuckAcerSetup;

public partial class App : System.Windows.Application
{
    protected override void OnStartup(System.Windows.StartupEventArgs e)
    {
        FuckAcer.L.Load(); // the app's saved language, else Windows' own
        base.OnStartup(e);
    }
}
