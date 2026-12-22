using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using MouseSar.Core.Protocol;
using Windows.Graphics;
using Windows.System;

namespace MouseSar.App;

/// <summary>
/// Shows one 弹窗消息: centered and topmost on the display under the cursor, Mica (Fluent) backdrop,
/// labelled with the sending 手机端. Full screen mode closes on any click or Esc.
/// </summary>
internal sealed class PopupWindow : Window
{
    private const double WindowWidth = 560;
    private readonly PopupMessage _popup;
    private readonly DisplayArea _display;
    private readonly UserControl _root;
    private readonly DispatcherTimer? _autoCloseTimer;
    private TextBlock? _countdownText;
    private int _secondsLeft;

    public PopupWindow(string deviceName, PopupMessage popup)
    {
        _popup = popup;
        Title = popup.Title.Length > 0 ? popup.Title : "弹窗消息";
        SystemBackdrop = new MicaBackdrop();
        AppIcon.Apply(AppWindow);
        _display = DisplayUnderCursor();

        _root = new UserControl
        {
            IsTabStop = true,
            UseSystemFocusVisuals = false,
            Background = new SolidColorBrush(Colors.Transparent),
            Content = popup.FullScreen ? FullScreenContent(deviceName) : WindowedContent(deviceName),
        };
        _root.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Escape) Close();
        };
        if (popup.FullScreen) _root.PointerPressed += (_, _) => Close();
        _root.Loaded += (_, _) => OnLoaded();
        Content = _root;

        if (popup.FullScreen)
        {
            AppWindow.Move(new PointInt32(_display.OuterBounds.X, _display.OuterBounds.Y));
            AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
        }
        else
        {
            var presenter = OverlappedPresenter.Create();
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsAlwaysOnTop = true;
            presenter.SetBorderAndTitleBar(hasBorder: true, hasTitleBar: false);
            AppWindow.SetPresenter(presenter);
        }

        Closed += (_, _) => Memory.GiveBack();
        if (popup.AutoCloseSeconds is { } seconds)
        {
            _secondsLeft = seconds;
            _autoCloseTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _autoCloseTimer.Tick += (_, _) =>
            {
                if (--_secondsLeft <= 0) Close();
                else UpdateCountdown();
            };
            Closed += (_, _) => _autoCloseTimer.Stop();
        }
    }

    private void OnLoaded()
    {
        if (!_popup.FullScreen)
        {
            // Size the window to its content (capped to the work area), then center it.
            var scale = _root.XamlRoot.RasterizationScale;
            var work = _display.WorkArea;
            var width = Math.Min((int)(WindowWidth * scale), work.Width);
            _root.Measure(new Windows.Foundation.Size(width / scale, double.PositiveInfinity));
            var height = Math.Min((int)Math.Ceiling(_root.DesiredSize.Height * scale), work.Height * 9 / 10);
            AppWindow.MoveAndResize(new RectInt32(
                work.X + (work.Width - width) / 2, work.Y + (work.Height - height) / 2, width, height));
        }
        var hwnd = Win32Interop.GetWindowFromWindowId(AppWindow.Id);
        SetWindowPos(hwnd, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize);
        SetForegroundWindow(hwnd);
        _root.Focus(FocusState.Programmatic);
        _autoCloseTimer?.Start();
    }

    private UIElement WindowedContent(string deviceName)
    {
        var dismiss = new Button
        {
            Content = "知道了",
            Style = (Style)Application.Current.Resources["AccentButtonStyle"],
            HorizontalAlignment = HorizontalAlignment.Right,
            MinWidth = 120,
        };
        dismiss.Click += (_, _) => Close();

        var footer = new Grid();
        footer.Children.Add(Countdown(VerticalAlignment.Center));
        footer.Children.Add(dismiss);

        // Rows: from, title, scrollable content (takes what is left when the window is capped), footer.
        var grid = new Grid { Padding = new Thickness(28, 24, 28, 24), RowSpacing = 12 };
        UIElement?[] rows = [From(deviceName), _popup.Title.Length > 0 ? TitleText() : null,
            new ScrollViewer { Content = ContentText() }, footer];
        for (var i = 0; i < rows.Length; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = i == 2 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            if (rows[i] is not { } row) continue;
            Grid.SetRow((FrameworkElement)row, i);
            grid.Children.Add(row);
        }
        return grid;
    }

    private UIElement FullScreenContent(string deviceName)
    {
        var panel = new StackPanel
        {
            Spacing = 16,
            Padding = new Thickness(48),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        panel.Children.Add(From(deviceName));
        if (_popup.Title.Length > 0) panel.Children.Add(TitleText());
        panel.Children.Add(ContentText());

        var hint = new TextBlock
        {
            Text = "点击任意位置或按 Esc 关闭",
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
            Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
        };
        var footer = new StackPanel
        {
            Spacing = 4,
            Margin = new Thickness(24),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
        };
        footer.Children.Add(hint);
        footer.Children.Add(Countdown(VerticalAlignment.Bottom));

        var grid = new Grid();
        grid.Children.Add(new ScrollViewer { Content = panel });
        grid.Children.Add(footer);
        return grid;
    }

    private TextBlock From(string deviceName) => new()
    {
        Text = $"来自 {deviceName}",
        Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
        Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
        HorizontalAlignment = _popup.FullScreen ? HorizontalAlignment.Center : HorizontalAlignment.Left,
    };

    private TextBlock TitleText() => new()
    {
        Text = _popup.Title,
        Style = (Style)Application.Current.Resources["TitleTextBlockStyle"],
        TextWrapping = TextWrapping.Wrap,
        HorizontalAlignment = _popup.FullScreen ? HorizontalAlignment.Center : HorizontalAlignment.Left,
        TextAlignment = _popup.FullScreen ? TextAlignment.Center : TextAlignment.Left,
    };

    private TextBlock ContentText() => new()
    {
        Text = _popup.Content,
        FontSize = _popup.FontSize,
        TextWrapping = TextWrapping.Wrap,
        IsTextSelectionEnabled = !_popup.FullScreen,
        HorizontalAlignment = _popup.FullScreen ? HorizontalAlignment.Center : HorizontalAlignment.Stretch,
        TextAlignment = _popup.FullScreen ? TextAlignment.Center : TextAlignment.Left,
    };

    private TextBlock Countdown(VerticalAlignment alignment)
    {
        _countdownText = new TextBlock
        {
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
            Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
            VerticalAlignment = alignment,
            HorizontalAlignment = _popup.FullScreen ? HorizontalAlignment.Center : HorizontalAlignment.Left,
        };
        _secondsLeft = _popup.AutoCloseSeconds ?? 0;
        UpdateCountdown();
        return _countdownText;
    }

    private void UpdateCountdown()
    {
        if (_countdownText is null) return;
        _countdownText.Text = _popup.AutoCloseSeconds is null ? "" : $"{_secondsLeft} 秒后自动关闭";
    }

    private static DisplayArea DisplayUnderCursor()
    {
        GetCursorPos(out var point);
        return DisplayArea.GetFromPoint(new PointInt32(point.X, point.Y), DisplayAreaFallback.Primary);
    }

    private static readonly nint HwndTopmost = -1;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT point);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint hwnd);
}
