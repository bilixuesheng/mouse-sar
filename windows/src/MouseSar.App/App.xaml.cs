using Microsoft.UI.Xaml;
using MouseSar.Core.Settings;

namespace MouseSar.App;

public partial class App : Application
{
    private Background? _background;
    private MainWindow? _window; // only while it is open
    private Mutex? _singleInstance;

    public App()
    {
        CrashReport.Install();
        UnhandledException += (_, e) =>
        {
            e.Handled = true;
            CrashReport.Fatal(e.Exception);
            Exit();
        };
        InitializeComponent();
    }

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

        // It lives in the tray, with or without a window.
        DispatcherShutdownMode = DispatcherShutdownMode.OnExplicitShutdown;
        try
        {
            _background = new Background(ShowMainWindow, ExitApp);
            // 开机自启 starts quietly in the tray; a manual launch shows the window.
            if (!Environment.GetCommandLineArgs().Contains(Autostart.LaunchArgument)) ShowMainWindow();
        }
        catch (Exception e)
        {
            CrashReport.Fatal(e);
            Exit();
        }
    }

    private void ShowMainWindow()
    {
        if (_window is null)
        {
            _window = new MainWindow(_background!, ExitApp);
            _window.Closed += (_, _) =>
            {
                _window = null;
                Memory.GiveBack();
            };
        }
        _window.AppWindow.Show();
        _window.Activate();
    }

    private void ExitApp()
    {
        _window?.Close();
        _background!.Dispose();
        Exit();
    }
}
