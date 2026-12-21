using Microsoft.UI.Xaml;
using MouseSar.Core.Settings;

namespace MouseSar.App;

public partial class App : Application
{
    private Window? _window;
    private Mutex? _singleInstance;

    public App() => InitializeComponent();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _singleInstance = new Mutex(true, @"Local\MouseSar.Pc", out var isFirstInstance);
        if (!isFirstInstance)
        {
            // Already running (e.g. in the tray): show that one instead of fighting over the port.
            TrayIcon.RequestRunningInstanceToShow();
            Exit();
            return;
        }

        _window = new MainWindow();
        // 开机自启 starts quietly in the tray; a manual launch shows the window.
        if (!Environment.GetCommandLineArgs().Contains(Autostart.LaunchArgument))
            _window.Activate();
    }
}
