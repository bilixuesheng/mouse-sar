using Microsoft.UI.Xaml;
using MouseSar.Core.Settings;
using MouseSar.Core.Update;

namespace MouseSar.App;

public partial class App : Application
{
    private Background? _background;
    private MainWindow? _window; // from the first time it is opened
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
            // 开机自启 starts quietly in the tray; a manual launch shows the window, unless the user does not want that either.
            var arguments = Environment.GetCommandLineArgs();
            var updated = arguments.Contains(Updater.LaunchArgument); // then it was open a moment ago
            if (updated || !arguments.Contains(Autostart.LaunchArgument) && !_background.Settings.StartInTray) ShowMainWindow();
            if (updated) _window!.ShowUpdated();
        }
        catch (Exception e)
        {
            CrashReport.Fatal(e);
            Exit();
        }
    }

    private void ShowMainWindow() => (_window ??= new MainWindow(_background!, ExitApp)).Open();

    private void ExitApp()
    {
        _window?.AppWindow.Hide();
        _background!.Dispose();
        _window?.CloseForGood();
        Exit();
    }
}
