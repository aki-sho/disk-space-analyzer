using System.Windows;

namespace DiskSpaceAnalyzer.App;

public partial class App : System.Windows.Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var window = new MainWindow(SettingsStore.Current(), e.Args.Length == 1 ? e.Args[0] : null);
        MainWindow = window;
        window.Show();
    }
}
