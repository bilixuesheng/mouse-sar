using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace MouseSar.App;

/// <summary>
/// Asks the user, topmost on the display under the cursor, whether a 手机端 that entered the right PIN may pair.
/// Closing the window, or not answering within a minute, rejects it. <paramref name="decide"/> runs exactly once.
/// </summary>
internal sealed class PairingConfirmWindow : Window
{
    private static readonly TimeSpan AnswerTimeout = TimeSpan.FromMinutes(1);
    private readonly Action<bool> _decide;
    private readonly DispatcherTimer _timeout = new() { Interval = AnswerTimeout };
    private readonly Grid _root;
    private bool _answered;

    public PairingConfirmWindow(string deviceName, Action<bool> decide)
    {
        _decide = decide;
        Title = "配对请求";
        SystemBackdrop = new MicaBackdrop();
        AppIcon.Apply(AppWindow);

        var allow = new Button { Content = "允许", Style = (Style)Application.Current.Resources["AccentButtonStyle"], MinWidth = 120 };
        var reject = new Button { Content = "拒绝", MinWidth = 120 };
        allow.Click += (_, _) => Answer(true);
        reject.Click += (_, _) => Answer(false);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(reject);
        buttons.Children.Add(allow);

        var panel = new StackPanel { Spacing = 12, Padding = new Thickness(28, 24, 28, 24) };
        panel.Children.Add(new TextBlock { Text = "配对请求", Style = (Style)Application.Current.Resources["SubtitleTextBlockStyle"] });
        panel.Children.Add(new TextBlock
        {
            Text = $"“{deviceName}”输入了正确的 PIN，想要配对并控制这台电脑。\n只在你认识这台手机时允许。",
            TextWrapping = TextWrapping.Wrap,
        });
        panel.Children.Add(buttons);
        _root = new Grid { Background = new SolidColorBrush(Colors.Transparent) };
        _root.Children.Add(panel);
        _root.Loaded += (_, _) => OnLoaded();
        Content = _root;

        var presenter = OverlappedPresenter.Create();
        presenter.IsResizable = false;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;
        presenter.IsAlwaysOnTop = true;
        AppWindow.SetPresenter(presenter);

        _timeout.Tick += (_, _) => Answer(false);
        Closed += (_, _) => Answer(false);
    }

    private void OnLoaded()
    {
        GetCursorPos(out var point);
        var work = DisplayArea.GetFromPoint(new PointInt32(point.X, point.Y), DisplayAreaFallback.Primary).WorkArea;
        var scale = _root.XamlRoot.RasterizationScale;
        var width = (int)(440 * scale);
        _root.Measure(new Windows.Foundation.Size(440, double.PositiveInfinity));
        var height = (int)Math.Ceiling((_root.DesiredSize.Height + 40) * scale);
        AppWindow.MoveAndResize(new RectInt32(work.X + (work.Width - width) / 2, work.Y + (work.Height - height) / 2, width, height));
        SetForegroundWindow(Win32Interop.GetWindowFromWindowId(AppWindow.Id));
        _timeout.Start();
    }

    private void Answer(bool allowed)
    {
        if (_answered) return;
        _answered = true;
        _timeout.Stop();
        _decide(allowed);
        Close();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT point);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint hwnd);
}
