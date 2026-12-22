using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MouseSar.Core.Session;
using MouseSar.Core.Transfer;
using MouseSar.Platform.Transfer;

namespace MouseSar.App;

/// <summary>互传: sending files and the clipboard to a 手机端, and every file on its way.</summary>
public sealed partial class MainWindow
{
    /// <summary>How many of the last files the card shows.</summary>
    private const int ShownTransfers = 6;

    private IReadOnlyList<ConnectedDevice> _sendTargets = [];
    private int _showingTransfers; // 1 while an update is on its way to the window: files report far more often than it can draw

    private void InitTransfers()
    {
        _transfers.Changed += () =>
        {
            if (Interlocked.Exchange(ref _showingTransfers, 1) == 1) return;
            DispatcherQueue.TryEnqueue(async () =>
            {
                await Task.Delay(100);
                Interlocked.Exchange(ref _showingTransfers, 0);
                ShowTransfers();
            });
        };
        _transfers.Received += file => DispatcherQueue.TryEnqueue(() =>
            _tray.Notify($"收到“{file.Name}”", $"来自“{file.DeviceName}”，点按打开所在文件夹", () => ShowInExplorer(file.Path!)));
        _transfers.TextReceived += (device, _) => DispatcherQueue.TryEnqueue(() => TransferHint.Text = $"“{device.Name}”发来的文字已在剪贴板，直接粘贴就行。");
        ShowTransfers();
    }

    private void ShowSendTargets(IReadOnlyList<ConnectedDevice> devices)
    {
        var before = SendTarget()?.Id;
        _sendTargets = devices;
        SendTo.ItemsSource = devices.Select(d => d.Name).ToList();
        SendTo.SelectedIndex = Math.Max(0, devices.ToList().FindIndex(d => d.Id == before));
        SendTo.Visibility = devices.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        SendFilesButton.IsEnabled = SendClipboardButton.IsEnabled = devices.Count > 0;
        TransferHint.Text = devices.Count == 0
            ? "连上手机后，可以互传文件和剪贴板。"
            : "手机发来的文件在“下载\\Mouse SAR”。在手机的“互传”页能打开剪贴板自动同步。";
    }

    private ConnectedDevice? SendTarget() => SendTo.SelectedIndex is >= 0 and var i && i < _sendTargets.Count ? _sendTargets[i] : _sendTargets.FirstOrDefault();

    private void OnSendFilesClicked(object sender, RoutedEventArgs e)
    {
        if (SendTarget() is not { } target) return;
        foreach (var path in FilePicker.Pick(WinRT.Interop.WindowNative.GetWindowHandle(this), $"发到“{target.Name}”"))
            _transfers.SendFile(target, path);
    }

    private async void OnSendClipboardClicked(object sender, RoutedEventArgs e)
    {
        if (SendTarget() is not { } target) return;
        var sent = await Task.Run(() => _transfers.SendClipboard(target));
        TransferHint.Text = sent ? $"已把剪贴板发给“{target.Name}”。" : "剪贴板里没有能发的内容。";
    }

    private void OnOpenReceivedClicked(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(_transfers.ReceiveFolder);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_transfers.ReceiveFolder}\"") { UseShellExecute = false });
    }

    private static void ShowInExplorer(string path) =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = false });

    private void ShowTransfers()
    {
        TransferList.Children.Clear();
        foreach (var file in _transfers.Transfers.Take(ShownTransfers)) TransferList.Children.Add(TransferRow(file));
    }

    private UIElement TransferRow(Transfer file)
    {
        var over = file.State is TransferState.Done or TransferState.Failed;
        var row = file.State == TransferState.Done && file.Incoming
            ? DeviceRow(file.Name, Describe(file), "打开位置", () => ShowInExplorer(file.Path!))
            : over ? DeviceRow(file.Name, Describe(file), null, null) : DeviceRow(file.Name, Describe(file), "取消", () => _transfers.Cancel(file.Id));
        if (file.State != TransferState.Running) return row;
        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(row);
        panel.Children.Add(new ProgressBar { IsIndeterminate = file.Size <= 0, Maximum = Math.Max(1, file.Size), Value = file.Moved });
        return panel;
    }

    private static string Describe(Transfer file)
    {
        var (way, size) = (file.Incoming ? $"来自“{file.DeviceName}”" : $"发给“{file.DeviceName}”", file.Size >= 0 ? Size(file.Size) : null);
        return file.State switch
        {
            TransferState.Waiting => $"{way} · 等手机来取",
            TransferState.Running => size is null ? $"{way} · {Size(file.Moved)}" : $"{way} · {Size(file.Moved)} / {size}",
            TransferState.Done => $"{way} · {size} · 已完成",
            _ => $"{way} · {file.Problem}",
        };
    }

    private static string Size(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0.#} KB",
        < 1024L * 1024 * 1024 => $"{bytes / 1024.0 / 1024:0.#} MB",
        _ => $"{bytes / 1024.0 / 1024 / 1024:0.##} GB",
    };
}
