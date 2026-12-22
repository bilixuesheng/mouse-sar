using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MouseSar.Core.Settings;
using MouseSar.Platform.Transfer;

namespace MouseSar.App;

/// <summary>配置目录: where it is, and moving it to where software that puts the system drive back at every start leaves it alone.</summary>
public sealed partial class MainWindow
{
    private void ShowConfigFolder()
    {
        var folder = Config.Folder;
        ConfigPathText.Text = folder.Path;
        ConfigBesideButton.IsEnabled = folder.Path != folder.Beside || folder.Missing is not null;
        ConfigUsualButton.IsEnabled = folder.Path != folder.Usual || folder.Missing is not null;
        ConfigHint.Text = "设置、配对过的手机和这台电脑的身份都在这里。" + (Config.IsOnSystemDrive(folder.Path), Config.IsOnSystemDrive(folder.Beside)) switch
        {
            (true, true) => "它在系统盘上，装了还原软件时会跟着一起还原。这个软件也在系统盘，要把配置放到别的盘，请点“选文件夹”。",
            (true, false) => "它在系统盘上，装了还原软件时会跟着一起还原；点“放到软件目录”就不会了。",
            (false, true) => "它不在系统盘上，不会跟着还原。但这个软件在系统盘，还原后会忘记这个位置：到时再选一次这个文件夹，选“用那里的”就能找回来。",
            (false, false) => "它不在系统盘上，不会跟着系统盘还原。",
        };
    }

    private void OnConfigBesideClicked(object sender, RoutedEventArgs e) => MoveConfig(Config.Folder.Beside);

    private void OnConfigUsualClicked(object sender, RoutedEventArgs e) => MoveConfig(Config.Folder.Usual);

    private void OnConfigPickClicked(object sender, RoutedEventArgs e)
    {
        if (FolderPicker.Pick(WinRT.Interop.WindowNative.GetWindowHandle(this), "把配置放到哪个文件夹") is { } place) MoveConfig(Config.Folder.In(place));
    }

    private void OnConfigOpenClicked(object sender, RoutedEventArgs e) => Open(Config.Folder.Path, SettingsHint);

    /// <summary>Shows a folder in Explorer, or in <paramref name="hint"/> why that is not possible (its drive is gone, say).</summary>
    private static void Open(string folder, TextBlock hint)
    {
        try { Directory.CreateDirectory(folder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            hint.Text = $"打不开 {folder}：{e.Message}";
            return;
        }
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = false });
    }

    private async void MoveConfig(string to)
    {
        try
        {
            if (to != Config.Folder.Path && ConfigFolder.HasConfiguration(to))
            {
                var dialog = new ContentDialog
                {
                    XamlRoot = Content.XamlRoot,
                    Title = "那里已经有一份配置",
                    Content = $"{to}\n\n用那里的：重启 Mouse SAR 后换成那份设置和配对过的手机。\n用现在的：把现在这份搬过去，覆盖那里的。",
                    PrimaryButtonText = "用那里的",
                    SecondaryButtonText = "用现在的",
                    CloseButtonText = "取消",
                    DefaultButton = ContentDialogButton.Primary,
                };
                switch (await dialog.ShowAsync())
                {
                    case ContentDialogResult.None: return;
                    case ContentDialogResult.Primary:
                        Config.Folder.UseNextTime(to);
                        SettingsHint.Text = $"重启 Mouse SAR 后改用 {to} 里的配置。";
                        return;
                }
            }
            Config.Folder.MoveTo(to);
            SettingsHint.Text = $"配置已搬到 {to}。";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            SettingsHint.Text = $"配置没搬成，还在原来的地方：{e.Message}";
        }
        ShowConfigFolder();
    }
}
