using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MouseSar.Core.Session;
using MouseSar.Core.Transfer;
using MouseSar.Platform.Transfer;

namespace MouseSar.App;

/// <summary>互传: sending files and the clipboard to a 手机端, every file on its way, and where those from 手机端 go.</summary>
public sealed partial class MainWindow
{
    /// <summary>How many of the last files the card shows.</summary>
    private const int ShownTransfers = 6;

    private IReadOnlyList<ConnectedDevice> _sendTargets = [];
    /// <summary>By the transfer's id. Each stays until its state changes: only so its bar glides on, and 取消 is still the same button when the mouse lets go.</summary>
    private readonly Dictionary<int, TransferRow> _transferRows = [];
    private int _showingTransfers; // 1 while an update is on its way to the window: files report far more often than it can draw

    private void InitTransfers()
    {
        _background.Transfers.Changed += OnTransfersChanged;
        _background.Transfers.TextReceived += OnTextReceived;
        ShowTransfers();
    }

    private void OnTransfersChanged()
    {
        if (Interlocked.Exchange(ref _showingTransfers, 1) == 1) return;
        Later(async () =>
        {
            await Task.Delay(100);
            Interlocked.Exchange(ref _showingTransfers, 0);
            ShowTransfers();
        });
    }

    private void OnTextReceived(ConnectedDevice device, string text) =>
        Later(() => TransferHint.Text = $"“{device.Name}”发来的文字已在剪贴板，直接粘贴就行。");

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
            : $"手机发来的文件在 {_background.Transfers.ReceiveFolder}。在手机的“互传”页能打开剪贴板自动同步。";
    }

    private ConnectedDevice? SendTarget() => SendTo.SelectedIndex is >= 0 and var i && i < _sendTargets.Count ? _sendTargets[i] : _sendTargets.FirstOrDefault();

    private void OnSendFilesClicked(object sender, RoutedEventArgs e)
    {
        if (SendTarget() is not { } target) return;
        foreach (var path in FilePicker.Pick(WinRT.Interop.WindowNative.GetWindowHandle(this), $"发到“{target.Name}”"))
            _background.Transfers.SendFile(target, path);
    }

    private async void OnSendClipboardClicked(object sender, RoutedEventArgs e)
    {
        if (SendTarget() is not { } target) return;
        var sent = await Task.Run(() => _background.Transfers.SendClipboard(target));
        TransferHint.Text = sent ? $"已把剪贴板发给“{target.Name}”。" : "剪贴板里没有能发的内容。";
    }

    private void OnOpenReceivedClicked(object sender, RoutedEventArgs e) => Open(_background.Transfers.ReceiveFolder, why => TransferHint.Text = why);

    private void ShowReceiveFolder()
    {
        var folder = _background.Transfers.ReceiveFolder;
        ReceivePathText.Text = folder;
        ReceiveUsualButton.IsEnabled = Settings.ReceiveFolder is not null;
        ReceiveHint.Text = "手机发来的文件放在这里。" + (Config.IsOnSystemDrive(folder)
            ? "它在系统盘上，装了还原软件时，里面的文件会跟着一起还原掉；可以换到别的盘。"
            : "它不在系统盘上，不会跟着系统盘还原。");
        ShowSendTargets(_sendTargets);
    }

    private void OnReceiveUsualClicked(object sender, RoutedEventArgs e) => ReceiveIn(null);

    private void OnReceivePickClicked(object sender, RoutedEventArgs e)
    {
        if (FolderPicker.Pick(WinRT.Interop.WindowNative.GetWindowHandle(this), "手机发来的文件放到哪个文件夹") is not { } folder) return;
        if (Config.Folder.IsOwn(folder))
        {
            Say("这个文件夹里是 Mouse SAR 自己的文件，请换一个，或者在里面新建一个。");
            return;
        }
        try { File.Create(Path.Combine(folder, $"{Guid.NewGuid():N}.part"), 1, FileOptions.DeleteOnClose).Dispose(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Say($"这个文件夹存不了文件：{ex.Message}");
            return;
        }
        ReceiveIn(folder);
    }

    /// <param name="folder">null for the usual one.</param>
    private void ReceiveIn(string? folder)
    {
        _background.Change(Settings with { ReceiveFolder = folder });
        ShowReceiveFolder();
        Say($"以后手机发来的文件放到 {_background.Transfers.ReceiveFolder}。以前收到的还在原来的地方。");
    }

    private void ShowTransfers()
    {
        var files = _background.Transfers.Transfers.Take(ShownTransfers).ToList();
        foreach (var gone in _transferRows.Keys.Except(files.Select(f => f.Id)).ToList()) _transferRows.Remove(gone);
        foreach (var file in files)
        {
            if (!_transferRows.TryGetValue(file.Id, out var row) || row.State != file.State) _transferRows[file.Id] = row = NewTransferRow(file);
            row.Detail.Text = Describe(file);
            if (row.Bar is not null) row.Bar.Value = file.Moved;
        }
        var (rows, shown) = (files.Select(f => _transferRows[f.Id].Row).ToList(), TransferList.Children);
        foreach (var gone in shown.Except(rows).ToList()) shown.Remove(gone);
        for (var i = 0; i < rows.Count; i++)
            if (i == shown.Count || !shown[i].Equals(rows[i])) shown.Insert(i, rows[i]);
        TransferList.Visibility = rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private TransferRow NewTransferRow(Transfer file)
    {
        var detail = Caption("");
        var row = file.State switch
        {
            TransferState.Done when file.Incoming => DeviceRow(file.Name, detail, "打开位置", () => Background.ShowInExplorer(file.Path!)),
            TransferState.Done or TransferState.Failed => DeviceRow(file.Name, detail, null, null),
            _ => DeviceRow(file.Name, detail, "取消", () => _background.Transfers.Cancel(file.Id)),
        };
        if (file.State != TransferState.Running) return new TransferRow(file.State, row, detail, null);
        var bar = new ProgressBar { IsIndeterminate = file.Size <= 0, Maximum = Math.Max(1, file.Size), Value = file.Moved };
        return new TransferRow(file.State, new StackPanel { Spacing = 6, Children = { row, bar } }, detail, bar);
    }

    private sealed record TransferRow(TransferState State, UIElement Row, TextBlock Detail, ProgressBar? Bar);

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
