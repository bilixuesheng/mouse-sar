using System.Diagnostics;
using Microsoft.UI.Xaml;
using MouseSar.Core.Update;

namespace MouseSar.App;

/// <summary>应用内更新: check when the window opens, then 下载并安装 the Inno Setup installer from the fastest source.</summary>
public sealed partial class MainWindow
{
    /// <summary>The window may be opened often, and Mouse SAR run for weeks.</summary>
    private static readonly TimeSpan CheckAgainAfter = TimeSpan.FromHours(1);

    private AppVersion? _availableUpdate;
    private DateTimeOffset _updateCheckedAt;
    private bool _updateBusy;

    private static AppVersion CurrentVersion => AppVersion.From(typeof(MainWindow).Assembly.GetName().Version!);

    private Updater NewUpdater() => new(new HttpUpdateTransport(), Settings.UpdateMirrors);

    private void InitUpdate()
    {
        MirrorsBox.Text = string.Join("\r", Settings.UpdateMirrors ?? Updater.BuiltInMirrors);
        UpdateText.Text = $"当前版本 {CurrentVersion}";
    }

    private void CheckForUpdateNowAndThen()
    {
        if (DateTimeOffset.Now - _updateCheckedAt > CheckAgainAfter) _ = CheckForUpdateAsync(quiet: true);
    }

    private async void OnUpdateClicked(object sender, RoutedEventArgs e)
    {
        if (_availableUpdate is null) await CheckForUpdateAsync(quiet: false);
        else await DownloadAndInstallAsync(_availableUpdate);
    }

    private async Task CheckForUpdateAsync(bool quiet)
    {
        if (_updateBusy) return;
        _updateBusy = true;
        UpdateButton.IsEnabled = false;
        if (!quiet) UpdateText.Text = "正在检查更新…";
        _updateCheckedAt = DateTimeOffset.Now;
        try
        {
            _availableUpdate = await NewUpdater().CheckForUpdateAsync(CurrentVersion);
            UpdateDot.Visibility = _availableUpdate is null ? Visibility.Collapsed : Visibility.Visible;
            if (_availableUpdate is not null)
            {
                UpdateText.Text = $"发现新版本 {_availableUpdate}（当前 {CurrentVersion}）。";
                UpdateButton.Content = $"下载并安装 {_availableUpdate}";
            }
            else if (!quiet)
            {
                UpdateText.Text = $"已是最新版本（{CurrentVersion}）。";
            }
        }
        catch (Exception ex)
        {
            if (!quiet) UpdateText.Text = $"检查更新失败：{ex.Message}";
        }
        finally
        {
            _updateBusy = false;
            UpdateButton.IsEnabled = true;
        }
    }

    private async Task DownloadAndInstallAsync(AppVersion version)
    {
        _updateBusy = true;
        UpdateButton.IsEnabled = false;
        UpdateText.Text = "正在给 GitHub 和镜像测速并下载…";
        try
        {
            var asset = $"MouseSar-{version}-win-x64-setup.exe";
            var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "MouseSar-update")).FullName;
            var path = Path.Combine(dir, asset);
            var source = await NewUpdater().DownloadAsync(version, asset, path);
            UpdateText.Text = $"下载完成，SHA256 校验通过（来自 {new Uri(source).Host}）。正在启动安装程序…";
            // The installer upgrades the existing install (same AppId) and offers to restart Mouse SAR.
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            _exit();
        }
        catch (Exception ex)
        {
            UpdateText.Text = $"更新失败：{ex.Message}";
            UpdateButton.IsEnabled = true;
        }
        finally
        {
            _updateBusy = false;
        }
    }

    private void OnSaveMirrorsClicked(object sender, RoutedEventArgs e)
    {
        var mirrors = MirrorsBox.Text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
        var invalid = mirrors.FirstOrDefault(m => !Uri.TryCreate(m, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps);
        if (invalid is not null)
        {
            UpdateText.Text = $"镜像地址必须以 https:// 开头：{invalid}";
            return;
        }
        _background.Change(Settings with { UpdateMirrors = mirrors.Count == 0 ? null : mirrors });
        MirrorsBox.Text = string.Join("\r", Settings.UpdateMirrors ?? Updater.BuiltInMirrors);
        UpdateText.Text = mirrors.Count == 0 ? "已恢复内置镜像列表。" : $"已保存 {mirrors.Count} 个镜像。";
    }
}
